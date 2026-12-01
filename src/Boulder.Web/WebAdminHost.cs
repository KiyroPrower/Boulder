using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Boulder.Core.Configuration;
using Boulder.Core.Console;
using Boulder.Core.Plugins;
using Boulder.Sdk;
using Boulder.Sdk.Services;
using Boulder.Storage.Repositories;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Boulder.Web;

public sealed record ExecuteCommandRequest(string Command);
public sealed record KickPlayerRequest(string? Reason);
public sealed record BroadcastRequest(string Message);

/// <summary>
/// Non-blocking Kestrel Web Admin UI + REST API + WebSocket live console host.
/// Runs completely off Terraria's 60 TPS game loop thread.
/// </summary>
public sealed class WebAdminHost : IAsyncDisposable
{
    private readonly BoulderConfig.WebAdminSettings _settings;
    private readonly IBoulderServer _server;
    private readonly PluginManager _plugins;
    private readonly IRegionService _regions;
    private readonly BanRepository _bans;
    private readonly LiveConsoleHub _consoleHub;
    private readonly ILogger<WebAdminHost> _logger;
    private WebApplication? _app;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public WebAdminHost(
        BoulderConfig.WebAdminSettings settings,
        IBoulderServer server,
        PluginManager plugins,
        IRegionService regions,
        BanRepository bans,
        LiveConsoleHub consoleHub,
        ILogger<WebAdminHost> logger)
    {
        _settings = settings;
        _server = server;
        _plugins = plugins;
        _regions = regions;
        _bans = bans;
        _consoleHub = consoleHub;
        _logger = logger;
    }

    public string? ListeningUrl { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (!_settings.Enabled)
        {
            return;
        }

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        string url = $"http://{_settings.BindHost}:{_settings.Port}";
        builder.WebHost.UseUrls(url);

        WebApplication app = builder.Build();
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(20)
        });

        // Constant-time Bearer token auth middleware for /api/v1/* and /ws/*
        app.Use(async (ctx, next) =>
        {
            PathString path = ctx.Request.Path;
            bool requiresAuth = path.StartsWithSegments("/api/v1", out PathString rem) &&
                                !rem.Equals("/health", StringComparison.OrdinalIgnoreCase)
                                || path.StartsWithSegments("/ws");

            if (requiresAuth)
            {
                string? supplied = ExtractToken(ctx.Request);
                if (!ValidateToken(supplied, _settings.ApiToken))
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await ctx.Response.WriteAsJsonAsync(new { error = "Unauthorized. Supply Authorization: Bearer <token>." }, JsonOpts).ConfigureAwait(false);
                    return;
                }
            }

            await next().ConfigureAwait(false);
        });

        // Embedded dark-mode Live Admin Dashboard
        app.MapGet("/", () => Results.Content(DashboardHtml.Page, "text/html; charset=utf-8"));

        // Public health check
        app.MapGet("/api/v1/health", () => Results.Ok(new
        {
            status = "ok",
            product = "Boulder",
            version = _server.Version,
            engine = _server.EngineName,
            running = _server.IsRunning
        }));

        // Real-time 60 TPS metrics + profiler + packet telemetry
        app.MapGet("/api/v1/metrics", () => Results.Ok(new
        {
            world = _server.GetWorldSummary(),
            metrics = _server.GetMetricsSnapshot()
        }));

        // Online players
        app.MapGet("/api/v1/players", () => Results.Ok(_server.OnlinePlayers.Select(p => new
        {
            p.Index,
            p.Name,
            p.AccountName,
            p.GroupName,
            p.IsAuthenticated,
            p.IpAddress,
            p.TileX,
            p.TileY,
            p.Health,
            p.MaxHealth,
            p.Mana,
            p.MaxMana
        })));

        app.MapPost("/api/v1/players/{id:int}/kick", (int id, KickPlayerRequest? req) =>
        {
            IBoulderPlayer? player = _server.GetPlayer(id);
            if (player is null)
            {
                return Results.NotFound(new { error = $"Player slot {id} is not online." });
            }

            string reason = string.IsNullOrWhiteSpace(req?.Reason) ? "Kicked via Boulder Web Admin." : req.Reason;
            _server.RunOnMainThread(() => player.Kick(reason));
            return Results.Ok(new { kicked = player.Name, reason });
        });

        // Hot-reloadable plugin management
        app.MapGet("/api/v1/plugins", () => Results.Ok(_plugins.GetLoadedPlugins()));

        app.MapPost("/api/v1/plugins/{id}/reload", async (string id, CancellationToken ct) =>
        {
            var res = await _plugins.HotReloadPluginAsync(id, ct).ConfigureAwait(false);
            return res.Success
                ? Results.Ok(new { success = true, message = res.Message, plugin = res.Plugin })
                : Results.NotFound(new { success = false, message = res.Message });
        });

        app.MapPost("/api/v1/plugins/{id}/unload", async (string id, CancellationToken ct) =>
        {
            var res = await _plugins.UnloadPluginAsync(id, ct).ConfigureAwait(false);
            return res.Success
                ? Results.Ok(new { success = true, collected = res.ContextCollected, message = res.Message })
                : Results.NotFound(new { success = false, message = res.Message });
        });

        // Spatial regions & active bans
        app.MapGet("/api/v1/regions", () => Results.Ok(_regions.GetAll()));
        app.MapGet("/api/v1/bans", async (CancellationToken ct) => Results.Ok(await _bans.GetActiveBansAsync(ct).ConfigureAwait(false)));

        // Execute console command via REST
        app.MapPost("/api/v1/command", async (ExecuteCommandRequest req, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Command))
            {
                return Results.BadRequest(new { error = "Command cannot be empty." });
            }

            var sender = new ConsoleCommandSender("WebAdmin", _consoleHub, captureOutput: true);
            bool handled = await _server.ExecuteCommandAsync(sender, req.Command, ct).ConfigureAwait(false);
            return Results.Ok(new { handled, output = sender.CapturedOutput });
        });

        app.MapPost("/api/v1/broadcast", (BroadcastRequest req) =>
        {
            if (string.IsNullOrWhiteSpace(req.Message))
            {
                return Results.BadRequest(new { error = "Message cannot be empty." });
            }

            _server.RunOnMainThread(() => _server.Broadcast($"[Admin] {req.Message}"));
            return Results.Ok(new { sent = true });
        });

        // Live WebSocket console stream (sends recent history + real-time logs + accepts commands!)
        app.Map("/ws/console", async (HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using WebSocket ws = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            await HandleConsoleWebSocketAsync(ws, ctx.RequestAborted).ConfigureAwait(false);
        });

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        _app = app;
        ListeningUrl = app.Urls.FirstOrDefault() ?? url;
        _logger.LogInformation("Boulder Web Admin UI & REST/WS API listening on {Url}", ListeningUrl);
    }

    private async Task HandleConsoleWebSocketAsync(WebSocket ws, CancellationToken ct)
    {
        // Send recent console backlog first
        foreach (ConsoleLogEntry entry in _consoleHub.GetRecent(100))
        {
            await SendJsonAsync(ws, entry, ct).ConfigureAwait(false);
        }

        var (subId, reader) = _consoleHub.Subscribe();
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        Task sendLoop = Task.Run(async () =>
        {
            try
            {
                await foreach (ConsoleLogEntry entry in reader.ReadAllAsync(linkedCts.Token).ConfigureAwait(false))
                {
                    if (ws.State != WebSocketState.Open)
                    {
                        break;
                    }

                    await SendJsonAsync(ws, entry, linkedCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException) { }
        }, linkedCts.Token);

        byte[] buffer = new byte[4096];
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                WebSocketReceiveResult result = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                if (result.MessageType == WebSocketMessageType.Text && result.Count > 0)
                {
                    string cmd = Encoding.UTF8.GetString(buffer, 0, result.Count).Trim();
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        var sender = new ConsoleCommandSender("WebWS", _consoleHub, captureOutput: true);
                        await _server.ExecuteCommandAsync(sender, cmd, ct).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            linkedCts.Cancel();
            _consoleHub.Unsubscribe(subId);
            await sendLoop.ConfigureAwait(false);
        }
    }

    private static async Task SendJsonAsync<T>(WebSocket ws, T payload, CancellationToken ct)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
    }

    private static string? ExtractToken(HttpRequest request)
    {
        string? auth = request.Headers.Authorization.FirstOrDefault();
        if (!string.IsNullOrEmpty(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return auth[7..].Trim();
        }

        if (request.Query.TryGetValue("token", out var qToken))
        {
            return qToken.FirstOrDefault()?.Trim();
        }

        return null;
    }

    private static bool ValidateToken(string? supplied, string expected)
    {
        if (string.IsNullOrEmpty(supplied) || string.IsNullOrEmpty(expected))
        {
            return false;
        }

        byte[] a = Encoding.UTF8.GetBytes(supplied);
        byte[] b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            try
            {
                await _app.StopAsync().ConfigureAwait(false);
                await _app.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore shutdown race
            }

            _app = null;
        }
    }
}
