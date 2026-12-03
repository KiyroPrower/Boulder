using System.Collections.Concurrent;
using System.Reflection;
using Boulder.Engine.Api;
using Boulder.Hooking;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.RandomFishingLoot;

public sealed class RandomFishingLootPlugin : BoulderPluginBase
{
    private delegate void OrigFishingCheckRoll(Projectile self, ref FishingAttempt fisher);
    private delegate void DetourFishingCheckRoll(OrigFishingCheckRoll orig, Projectile self, ref FishingAttempt fisher);
    private delegate void OrigFishingGiveItem(Projectile self, Player thePlayer, int itemType);
    private delegate void DetourFishingGiveItem(OrigFishingGiveItem orig, Projectile self, Player thePlayer, int itemType);

    private readonly ConcurrentDictionary<int, PendingLootChoice> _pendingChoices = new();
    private readonly FishingNetworkHandler _network = new();
    private readonly List<IMethodHookHandle> _hookHandles = new();

    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private string _configPath = string.Empty;
    private volatile LoadedFishingState _state = new(
        FishingLootConfig.CreateDefault(),
        NpcPool.Empty,
        "Not loaded",
        Array.Empty<string>());

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.randomfishingloot",
        "RandomFishingLoot",
        new Version(2, 5, 0, 1),
        "Yuchun (愚蠢)",
        "Replaces caught fishing loot based on boss progression stages or random NPC rolls.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();
        _configPath = Path.Combine(context.DataDirectory, FishingConfigStore.ConfigFileName);

        LoadOrFallbackConfig(engineReady: IsEngineGameReady());
        InstallFishingHooks(context);

        context.Subscribe<PacketReceivedEvent>(OnPacketReceived);
        context.Subscribe<ProjectileKillEvent>(OnProjectileKill);
        context.Subscribe<PlayerLeftEvent>(OnPlayerLeft);
        context.Subscribe<ServerStartedEvent>(OnServerStarted);
        context.RegisterCommands(this);

        context.Logger.LogInformation("[RandomFishingLoot] {Summary}", _state.LoadSummary);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        foreach (IMethodHookHandle handle in _hookHandles)
        {
            handle.Dispose();
        }

        _hookHandles.Clear();
        _pendingChoices.Clear();
        _network.Clear();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "fishrand",
        Permission = "",
        Description = "Manage RandomFishingLoot. Usage: /fishrand [reload|r|sample|preview [count]|stages|stage <stageId>]",
        Usage = "/fishrand [reload|r|sample|preview [count]|stages|stage <stageId>]")]
    public ValueTask FishRandCommandAsync(CommandContext ctx) =>
        FishingCommandHandler.ExecuteAsync(ctx, () => _state, _configPath, ReloadOnMainThreadAsync);

    private void OnServerStarted(ServerStartedEvent _) =>
        LoadOrFallbackConfig(engineReady: _engine is not null);

    private void OnPacketReceived(PacketReceivedEvent evt)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        _network.OnPacketReceived(evt, context, _state, _engine is not null);
    }

    private void OnProjectileKill(ProjectileKillEvent evt)
    {
        _pendingChoices.TryRemove(evt.ProjectileIndex, out _);
        _network.OnProjectileKilled(evt.ProjectileIndex, _engine is not null);
    }

    private void OnPlayerLeft(PlayerLeftEvent evt) =>
        _network.OnPlayerLeft(evt.PlayerIndex);

    private void InstallFishingHooks(IPluginContext context)
    {
        IHookManager? hooks = context.Services.GetService<IHookManager>() ?? _engine?.Hooks;
        if (hooks is null)
        {
            context.Logger.LogWarning("[RandomFishingLoot] IHookManager is unavailable; server-side fishing hooks are disabled.");
            return;
        }

        RegisterProjectileHook(
            hooks,
            nameof(Projectile.FishingCheck_RollItemDrop),
            [typeof(FishingAttempt).MakeByRefType()],
            new DetourFishingCheckRoll(OnFishingRollItemDrop),
            "Replace rolled fishing loot with progression stage loot or preserve crates/quest fish");

        RegisterProjectileHook(
            hooks,
            nameof(Projectile.FishingCheck_RollEnemySpawns),
            [typeof(FishingAttempt).MakeByRefType()],
            new DetourFishingCheckRoll(OnFishingRollEnemySpawns),
            "Replace rolled fishing enemy spawns in random_npcs mode");

        RegisterProjectileHook(
            hooks,
            nameof(Projectile.AI_061_FishingBobber_GiveItemToPlayer),
            [typeof(Player), typeof(int)],
            new DetourFishingGiveItem(OnFishingGiveItem),
            "Deliver rolled progression loot stacks or spawn random fishing NPCs");
    }

    private void RegisterProjectileHook(
        IHookManager hooks,
        string methodName,
        Type[] parameterTypes,
        Delegate detour,
        string description)
    {
        MethodInfo? target = typeof(Projectile).GetMethod(
            methodName,
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            parameterTypes,
            modifiers: null);

        if (target is null)
        {
            _context?.Logger.LogWarning("[RandomFishingLoot] Terraria.Projectile.{Method} was not found on this Terraria build.", methodName);
            return;
        }

        IMethodHookHandle handle = hooks.AddOnHook(
            Metadata.Id,
            target,
            detour,
            new HookOptions { Description = description });
        _hookHandles.Add(handle);
    }

    private void OnFishingRollItemDrop(OrigFishingCheckRoll orig, Projectile self, ref FishingAttempt fisher)
    {
        FishingLootConfig config = _state.Config;
        if (!config.Enabled || !config.IsProgressionItemMode())
        {
            orig(self, ref fisher);
            return;
        }

        // Preserve vanilla crates when the crate roll triggers.
        if (config.AllowCrates && fisher.crate)
        {
            orig(self, ref fisher);
            return;
        }

        // Preserve Angler quest fish when the vanilla uncommon roll triggers.
        if (config.AllowQuestFish && fisher.questFish > 0 && fisher.uncommon)
        {
            fisher.rolledEnemySpawn = 0;
            fisher.rolledItemDrop = fisher.questFish;
            _pendingChoices[self.whoAmI] = QuestFishHelper.MakeQuestFishChoice(fisher.questFish);
            return;
        }

        PendingLootChoice? choice = FishingProgressionEvaluator.RollCurrentLootChoice(config);
        if (choice is null)
        {
            orig(self, ref fisher);
            return;
        }

        fisher.rolledEnemySpawn = 0;
        fisher.rolledItemDrop = choice.ItemId;
        _pendingChoices[self.whoAmI] = choice;
    }

    private void OnFishingRollEnemySpawns(OrigFishingCheckRoll orig, Projectile self, ref FishingAttempt fisher)
    {
        LoadedFishingState state = _state;
        if (!state.Config.Enabled
            || !state.Config.IsRandomNpcMode()
            || state.NpcPool.Count == 0
            || !state.Config.ShouldReplaceWithNpc())
        {
            orig(self, ref fisher);
            return;
        }

        PendingNpcChoice? choice = state.NpcPool.Next();
        if (choice is null)
        {
            orig(self, ref fisher);
            return;
        }

        fisher.rolledEnemySpawn = choice.NpcId;
    }

    private void OnFishingGiveItem(OrigFishingGiveItem orig, Projectile self, Player thePlayer, int itemType)
    {
        LoadedFishingState state = _state;
        FishingLootConfig config = state.Config;
        if (!config.Enabled || thePlayer is null)
        {
            orig(self, thePlayer!, itemType);
            return;
        }

        if (config.AllowCrates && QuestFishHelper.IsCrateItem(itemType))
        {
            orig(self, thePlayer, itemType);
            return;
        }

        if (config.IsRandomNpcMode())
        {
            if (TrySpawnRandomFishingNpc(self, thePlayer, state))
            {
                return;
            }

            orig(self, thePlayer, itemType);
            return;
        }

        if (!config.IsProgressionItemMode())
        {
            orig(self, thePlayer, itemType);
            return;
        }

        if (!TryDeliverProgressionLoot(self, thePlayer, config))
        {
            orig(self, thePlayer, itemType);
        }
    }

    private bool TrySpawnRandomFishingNpc(Projectile bobber, Player player, LoadedFishingState state)
    {
        if (!state.Config.ShouldReplaceWithNpc())
        {
            return false;
        }

        PendingNpcChoice? npcChoice = state.NpcPool.Next();
        if (npcChoice is null)
        {
            return false;
        }

        SpawnFishingNpc(bobber, player, npcChoice);
        return true;
    }

    private bool TryDeliverProgressionLoot(Projectile bobber, Player player, FishingLootConfig config)
    {
        if (!_pendingChoices.TryRemove(bobber.whoAmI, out PendingLootChoice? choice))
        {
            choice = FishingProgressionEvaluator.RollCurrentLootChoice(config);
        }

        if (choice is null)
        {
            return false;
        }

        int stack = FishingProgressionEvaluator.RollStack(choice.MinStack, choice.MaxStack, choice.ItemMaxStack);
        player.QuickSpawnItem(new EntitySource_FishedOut(bobber), choice.ItemId, stack);

        if (config.AnnounceToPlayer)
        {
            IBoulderPlayer? boulderPlayer = _context?.Server.GetPlayer(player.whoAmI);
            if (boulderPlayer?.IsConnected == true)
            {
                boulderPlayer.SendInfo($"Caught: {choice.DisplayName} x{stack} [{choice.StageName}]");
            }
        }

        return true;
    }

    private static void SpawnFishingNpc(Projectile bobber, Player player, PendingNpcChoice choice)
    {
        int spawnX = (int)player.Center.X;
        int spawnY = (int)player.position.Y - 96;
        int npcIndex = NPC.NewNPC(
            new EntitySource_FishedOut(bobber),
            spawnX,
            spawnY,
            choice.NpcId,
            Target: player.whoAmI);

        if ((uint)npcIndex >= (uint)Main.maxNPCs)
        {
            return;
        }

        NPC npc = Main.npc[npcIndex];
        npc.target = player.whoAmI;
        npc.netUpdate = true;

        if (Main.netMode == 2)
        {
            NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npcIndex);
        }
    }

    private bool IsEngineGameReady() => _engine?.GameInstance is not null;

    private async ValueTask<(bool Success, string Message)> ReloadOnMainThreadAsync(CancellationToken ct)
    {
        IPluginContext? context = _context;
        if (context?.Dispatcher is { } dispatcher && !dispatcher.IsMainThread)
        {
            return await dispatcher.InvokeOnMainThreadAsync(
                () => TryReloadConfig(engineReady: _engine is not null),
                ct).ConfigureAwait(false);
        }

        return TryReloadConfig(engineReady: IsEngineGameReady() || _engine is not null);
    }

    private void LoadOrFallbackConfig(bool engineReady)
    {
        (bool success, _) = TryReloadConfig(engineReady);
        if (success)
        {
            return;
        }

        _state = FishingConfigStore.CreateFallbackState(_configPath, engineReady, _context?.Logger);
        _pendingChoices.Clear();
        _network.Clear();
    }

    private (bool Success, string Message) TryReloadConfig(bool engineReady)
    {
        if (!FishingConfigStore.TryLoad(_configPath, engineReady, out LoadedFishingState? loaded, out string? error)
            || loaded is null)
        {
            return (false, error ?? "Unknown error.");
        }

        _state = loaded;
        _pendingChoices.Clear();
        _network.Clear();

        foreach (string warning in loaded.Warnings)
        {
            _context?.Logger.LogWarning("[RandomFishingLoot] {Warning}", warning);
        }

        return (true, loaded.LoadSummary);
    }
}
