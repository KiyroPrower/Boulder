using System.Runtime.CompilerServices;
using Boulder.Core.Commands;
using Boulder.Core.Diagnostics;
using Boulder.Core.Configuration;
using Boulder.Core.Console;
using Boulder.Core.Events;
using Boulder.Core.Firewall;
using Boulder.Core.Migration;
using Boulder.Core.Plugins;
using Boulder.Core.Profiler;
using Boulder.Core.Regions;
using Boulder.Core.Scheduling;
using Boulder.Core.Security;
using Boulder.Core.Services;
using Boulder.Core.Ssc;
using Boulder.Engine.Otapi;
using Boulder.Engine.Otapi.Commands;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Boulder.Sdk.Services;
using Boulder.Storage;
using Boulder.Storage.Repositories;
using Boulder.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Boulder.Server;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        ServerAssemblyResolver.Register();
        int exitCode = await RunMainAsync(args).ConfigureAwait(false);
        if (ShouldWaitForEnter(args))
        {
            ConsoleBanner.WaitForEnter();
        }

        return exitCode;
    }

    private static bool ShouldWaitForEnter(string[] args)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            return false;
        }

        return !args.Any(a =>
            a.Equals("--self-check", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("doctor", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("config", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("plugins", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("migrate", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("version", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("help", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-h", StringComparison.OrdinalIgnoreCase));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> RunMainAsync(string[] args)
    {
        ConsoleBanner.ConfigureDefaults();

        string configPath = GetArgValue(args, "--config") ?? Path.Combine(AppContext.BaseDirectory, "boulder.json");

        // Handle administrative CLI subcommands (doctor, config validate, plugins list, migrate --dry-run, version, help)
        int? cliExit = await BoulderCli.TryHandleAsync(args, AppContext.BaseDirectory, configPath).ConfigureAwait(false);
        if (cliExit.HasValue)
        {
            return cliExit.Value;
        }

        if (args.Length > 0 && args[0].Equals("start", StringComparison.OrdinalIgnoreCase))
        {
            args = args.Skip(1).ToArray();
        }

        bool headless = args.Any(a => a.Equals("--headless", StringComparison.OrdinalIgnoreCase));
        bool selfCheck = args.Any(a => a.Equals("--self-check", StringComparison.OrdinalIgnoreCase));
        bool forceMigrate = args.Any(a => a.Equals("--migrate-tshock", StringComparison.OrdinalIgnoreCase));

        BoulderConfig config;
        try
        {
            config = BoulderConfig.LoadOrCreate(configPath);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[FATAL] Failed to load configuration '{configPath}': {ex.Message}");
            Console.Error.WriteLine("        Fix the JSON syntax error or run 'Boulder.exe config validate' for diagnostics.");
            return 2;
        }

        var consoleHub = new LiveConsoleHub();

        using ILoggerFactory loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddProvider(new LiveConsoleLoggerProvider(consoleHub));
        });

        ILogger logger = loggerFactory.CreateLogger("Boulder.Bootstrap");

        // Mirror Terraria stdout lines directly into Boulder's Live WebSocket Console
        TextWriter originalOut = Console.Out;
        Console.SetOut(new ConsoleTapWriter(originalOut, consoleHub));

        // 1. Initialize async SQLite WAL database & repositories
        string dbPath = Path.IsPathRooted(config.Server.DatabasePath)
            ? config.Server.DatabasePath
            : Path.Combine(AppContext.BaseDirectory, config.Server.DatabasePath);
        await using var db = new BoulderDatabase(dbPath);
        try
        {
            await db.InitializeSchemaAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Database initialization failed for '{DbPath}'. Verify disk permissions and SQLite file integrity.", dbPath);
            return 3;
        }

        var accountsRepo = new AccountRepository(db);
        var groupsRepo = new GroupRepository(db);
        var bansRepo = new BanRepository(db);
        var regionsRepo = new RegionRepository(db);

        // 1b. Auto-migrate original TShock config & SQLite database on first boot (non-destructive!)
        await TShockMigrator.MigrateIfPresentAsync(
            AppContext.BaseDirectory,
            config,
            configPath,
            groupsRepo,
            accountsRepo,
            regionsRepo,
            bansRepo,
            logger,
            force: forceMigrate).ConfigureAwait(false);

        var sscRepo = new SscRepository(db, config.Ssc.MaxHistoryBackups);
        var pluginStorageRepo = new PluginStorageRepository(db);
        var sharedServices = new PluginServiceRegistry();

        PrintBanner(logger, config, headless || selfCheck);

        // 2. Core subsystems (RBAC, O(1) Spatial Regions, Profiler, PacketPipeline, Firewall, EventBus, SSC)
        var permissions = new PermissionService(groupsRepo);
        await permissions.ReloadAsync().ConfigureAwait(false);

        using var regionIndex = new SpatialRegionIndex(regionsRepo);
        await regionIndex.LoadForWorldAsync().ConfigureAwait(false);

        var profiler = new TickProfiler();
        var packets = new PacketPipeline();
        packets.SetTimingSink(profiler.RecordSubsystem);
        ILogger packetLogger = loggerFactory.CreateLogger("Boulder.PacketPipeline");
        packets.SetErrorSink((owner, ex) =>
            packetLogger.LogError(ex, "Isolated exception in packet middleware owned by '{OwnerId}'.", owner));
        packets.SetSlowHandlerSink((owner, ms) =>
            packetLogger.LogWarning("Slow packet middleware '{OwnerId}' took {ElapsedMs:0.00}ms (budget: {BudgetMs:0.0}ms).",
                owner, ms, config.Server.SlowHandlerWarningMs),
            config.Server.SlowHandlerWarningMs);

        var eventBus = new EventBus(profiler, loggerFactory.CreateLogger<EventBus>(), config.Server.SlowHandlerWarningMs);
        var sscService = new SscService(sscRepo, () => config.Ssc, loggerFactory.CreateLogger<SscService>());

        OtapiServerEngine? engine = null;
        var firewall = new PacketFirewallMiddleware(
            () => config.Firewall,
            (clientId, reason) => engine?.GetPlayer(clientId)?.Kick(reason));
        packets.Register(firewall);

        // 3. Build host DI container
        var services = new ServiceCollection();
        services.AddSingleton(config);
        services.AddSingleton(consoleHub);
        services.AddSingleton(loggerFactory);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddSingleton(db);
        services.AddSingleton(accountsRepo);
        services.AddSingleton(groupsRepo);
        services.AddSingleton(bansRepo);
        services.AddSingleton(regionsRepo);
        services.AddSingleton(sscRepo);
        services.AddSingleton(permissions);
        services.AddSingleton<IPermissionService>(permissions);
        services.AddSingleton(regionIndex);
        services.AddSingleton<IRegionService>(regionIndex);
        services.AddSingleton(profiler);
        services.AddSingleton(packets);
        services.AddSingleton(firewall);
        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton(sscService);

        CommandRegistry? commandRegistry = null;
        services.AddSingleton<ICommandRegistry>(_ => commandRegistry!);
        services.AddSingleton<IBoulderServer>(_ => engine!);

        await using ServiceProvider rootProvider = services.BuildServiceProvider();
        commandRegistry = new CommandRegistry(rootProvider, loggerFactory.CreateLogger<CommandRegistry>());

        engine = new OtapiServerEngine(
            config,
            configPath,
            packets,
            firewall,
            profiler,
            eventBus,
            commandRegistry,
            permissions,
            regionIndex,
            bansRepo,
            sscService,
            consoleHub,
            loggerFactory.CreateLogger<OtapiServerEngine>());

        string pluginsDir = Path.IsPathRooted(config.Server.PluginsDirectory)
            ? config.Server.PluginsDirectory
            : Path.Combine(AppContext.BaseDirectory, config.Server.PluginsDirectory);

        await using var pluginManager = new PluginManager(
            pluginsDir,
            engine,
            eventBus,
            commandRegistry,
            packets,
            permissions,
            regionIndex,
            loggerFactory,
            sharedServices,
            pluginStorageRepo);

        // 3b. Boulder API 2.0 services (assigned before any plugin loads; cleaned per plugin on unload)
        var hookManager = new Boulder.Hooking.HookManager(loggerFactory.CreateLogger<Boulder.Hooking.HookManager>());
        var rulesEngine = new Boulder.Core.Gameplay.GameplayRulesEngine(loggerFactory.CreateLogger<Boulder.Core.Gameplay.GameplayRulesEngine>());
        var extensibility = new Boulder.Core.Extensibility.ExtensibilityRegistry(eventBus);
        var packetService = new Boulder.Core.Networking.PacketService(engine, loggerFactory.CreateLogger<Boulder.Core.Networking.PacketService>());
        var reflection = new Boulder.Hooking.ReflectionService(loggerFactory.CreateLogger<Boulder.Hooking.ReflectionService>());
        commandRegistry.Extensibility = extensibility;
        var dispatcher = new Boulder.Core.Threading.GameThreadDispatcher(engine.RunOnMainThread, pluginManager.Scheduler);
        var capabilities = new Boulder.Engine.Api.EngineVersionAdapter(
            engine.Version, config.Engine.TileStorage.Provider);
        engine.LoadedPluginsProvider = () => GetLoadedPluginMetadata(pluginManager);
        engine.Dispatcher = dispatcher;
        engine.GameplayRules = rulesEngine;
        engine.Extensibility = extensibility;
        engine.Capabilities = capabilities;
        engine.HookDiagnostics = hookManager;
        engine.PacketPlugins = packetService;
        pluginManager.Capabilities = capabilities;
        pluginManager.AddHostService<Boulder.Hooking.IHookManager>(hookManager);
        pluginManager.AddHostService<Boulder.Hooking.IReflectionService>(reflection);
        var engineAccess = new Boulder.Engine.Api.BoulderEngineAccess(
            dispatcher, () => engine.ActiveTileStorageProvider, capabilities, hookManager, reflection);
        pluginManager.AddHostService<Boulder.Engine.Api.IBoulderEngineAccess>(engineAccess);
        pluginManager.RegisterCleaner(packetService);
        pluginManager.RegisterCleaner(hookManager);
        pluginManager.RegisterCleaner(rulesEngine);
        pluginManager.RegisterCleaner(extensibility);
        pluginManager.RegisterCleaner(dispatcher);

        var builtInCommands = new BuiltInCommands(
            engine,
            config,
            commandRegistry,
            accountsRepo,
            groupsRepo,
            bansRepo,
            permissions,
            regionIndex,
            pluginManager,
            profiler,
            sscService);
        commandRegistry.RegisterModule("boulder.core", builtInCommands);

        var bapiCommands = new BapiCommands(engine, eventBus, pluginManager, packetService, extensibility, profiler, () => engine.ActiveEngineDetours);
        commandRegistry.RegisterModule("boulder.core", bapiCommands);

        var tshockCoreCommands = new TShockCoreCommands(
            engine,
            config,
            accountsRepo,
            permissions,
            regionIndex,
            eventBus,
            pluginStorageRepo.CreateScoped("boulder.warps"));
        commandRegistry.RegisterModule("boulder.core", tshockCoreCommands);

        var helpCommands = new HelpCommands(
            engine,
            commandRegistry,
            config,
            configPath,
            loggerFactory.CreateLogger<HelpCommands>());
        commandRegistry.RegisterModule("boulder.core", helpCommands);

        var otapiAdminCommands = new OtapiAdminCommands(engine);
        commandRegistry.RegisterModule("boulder.otapi", otapiAdminCommands);

        // Ensure OTAPI SavePath & embedded-resource resolver are ready BEFORE built-in OTAPI services & plugins run
        if (!headless && !selfCheck)
        {
            engine.PrepareEnvironment(StripBoulderArgs(args));
        }

        await using var essentialsService = new Boulder.Engine.Otapi.Essentials.BoulderEssentialsService(
            engine,
            engineAccess,
            commandRegistry,
            eventBus,
            pluginStorageRepo.CreateScoped("boulder.essentials"),
            dispatcher,
            packetService,
            config,
            configPath,
            loggerFactory.CreateLogger<Boulder.Engine.Otapi.Essentials.BoulderEssentialsService>());
        await essentialsService.StartAsync().ConfigureAwait(false);
        pluginManager.AddHostService<Boulder.Engine.Otapi.Essentials.Storage.IEssentialsTpAllowService>(essentialsService.TpAllowService);

        using var qolService = new Boulder.Engine.Otapi.QoL.BoulderQoLService(
            engine,
            engineAccess,
            hookManager,
            eventBus,
            regionIndex,
            commandRegistry,
            dispatcher,
            config,
            configPath,
            loggerFactory.CreateLogger<Boulder.Engine.Otapi.QoL.BoulderQoLService>());
        qolService.Start();

        // 4. Load all hot-reloadable plugins from plugins/
        int pluginCount = await pluginManager.LoadAllFromDirectoryAsync().ConfigureAwait(false);
        logger.LogInformation("Plugin host ready ({Count} plugin(s) loaded from '{Dir}').", pluginCount, pluginManager.PluginsDirectory);
        // Published after plugin load: before it, no plugin could be subscribed.
        eventBus.Publish(new ServerInitializingEvent(engine.Version, capabilities.VersionInfo.TerrariaVersion));
        eventBus.Publish(new ServerInitializedEvent(pluginCount, config.Engine.TileStorage.Provider));

        // 5. Start non-blocking Kestrel Web Admin Dashboard + REST/WS API
        await using var webAdmin = new WebAdminHost(
            config.WebAdmin,
            engine,
            pluginManager,
            regionIndex,
            bansRepo,
            consoleHub,
            loggerFactory.CreateLogger<WebAdminHost>());

        if (config.WebAdmin.Enabled)
        {
            await webAdmin.StartAsync().ConfigureAwait(false);
            logger.LogInformation("Web Admin Token (also saved in {ConfigPath}): {Token}", configPath, config.WebAdmin.ApiToken);
        }

        if (selfCheck)
        {
            engine.MarkHeadlessRunning();
            var sender = new ConsoleCommandSender("SelfCheck", consoleHub);
            await commandRegistry.DispatchAsync(sender, "/status").ConfigureAwait(false);
            logger.LogInformation("Boulder self-check completed successfully with 0 errors.");
            return 0;
        }

        if (headless)
        {
            engine.MarkHeadlessRunning();
            logger.LogInformation("Running in --headless control-plane mode. Type Boulder commands below or /stop to exit.");
            var consoleSender = new ConsoleCommandSender("Console", consoleHub);

            while (engine.IsRunning)
            {
                string? line = Console.ReadLine();
                if (line is null)
                {
                    break;
                }

                if (!string.IsNullOrWhiteSpace(line))
                {
                    await commandRegistry.DispatchAsync(consoleSender, line).ConfigureAwait(false);
                }
            }

            return 0;
        }

        // 6. Launch real Terraria 1.4.6.1 dedicated server directly through OTAPI
        string[] otapiArgs = StripBoulderArgs(args);

        engine.LaunchTerrariaDedicatedServer(otapiArgs);
        return 0;
    }

    private static string[] StripBoulderArgs(string[] args)
    {
        var result = new List<string>(args.Length);
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a.Equals("--headless", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("--self-check", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("--migrate-tshock", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (a.Equals("--config", StringComparison.OrdinalIgnoreCase))
            {
                i++; // skip value too
                continue;
            }

            result.Add(a);
        }

        return result.ToArray();
    }

    private static string? GetArgValue(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static void PrintBanner(ILogger logger, BoulderConfig config, bool headless) =>
        ConsoleBanner.Print(logger, config, headless, typeof(Program).Assembly);

    private static IReadOnlyList<PluginMetadata> GetLoadedPluginMetadata(PluginManager pluginManager) =>
        pluginManager.GetLoadedPlugins()
            .Select(p => new PluginMetadata(
                p.Id,
                p.Name,
                Version.TryParse(p.Version, out Version? v) ? v : new Version(1, 0, 0),
                p.Author,
                p.Description))
            .ToArray();
}
