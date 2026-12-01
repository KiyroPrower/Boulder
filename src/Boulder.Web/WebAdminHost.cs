using System.Net;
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
using Microsoft.Extensions.Logging;

namespace Boulder.Web;

public sealed record ExecuteCommandRequest(string Command);
public sealed record KickPlayerRequest(string? Reason);
public sealed record BroadcastRequest(string Message);

/// <summary>
/// Pure .NET 9 zero-AspNetCore-dependency HTTP + WebSocket Web Admin host.
/// Runs completely off Terraria's 60 TPS game loop thread on standard Microsoft.NETCore.App 9.0+.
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

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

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

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (!_settings.Enabled)
        {
            return Task.CompletedTask;
        }

        string host = string.IsNullOrWhiteSpace(_settings.BindHost) || _settings.BindHost == "0.0.0.0"
            ? "localhost"
            : _settings.BindHost;
        string prefix = $"http://{host}:{_settings.Port}/";

        var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();

        _listener = listener;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ListeningUrl = prefix.TrimEnd('/');
        _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, _cts.Token), _cts.Token);

        _logger.LogInformation("Boulder Web Admin UI & REST/WS API listening on {Url}", ListeningUrl);
        return Task.CompletedTask;
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleRequestSafeAsync(ctx, ct), ct);
        }
    }

    private async Task HandleRequestSafeAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            await RouteRequestAsync(ctx, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "WebAdmin request error for {Path}", ctx.Request.Url?.AbsolutePath);
            try
            {
                if (ctx.Response.OutputStream.CanWrite)
                {
                    await WriteJsonAsync(ctx.Response, 500, new { error = ex.Message }, ct).ConfigureAwait(false);
                }
            }
            catch { }
        }
    }

    private async Task RouteRequestAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        string path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/');
        if (string.IsNullOrEmpty(path))
        {
            path = "/";
        }

        string method = ctx.Request.HttpMethod.ToUpperInvariant();

        // Embedded dark-mode Live Admin Dashboard
        if (method == "GET" && path == "/")
        {
            byte[] html = Encoding.UTF8.GetBytes(DashboardHtml.Page);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.ContentLength64 = html.Length;
            await ctx.Response.OutputStream.WriteAsync(html, ct).ConfigureAwait(false);
            ctx.Response.Close();
            return;
        }

        // Public health check
        if (method == "GET" && path.Equals("/api/v1/health", StringComparison.OrdinalIgnoreCase))
        {
            await WriteJsonAsync(ctx.Response, 200, new
            {
                status = "ok",
                product = "Boulder",
                version = _server.Version,
                engine = _server.EngineName,
                running = _server.IsRunning,
                legacyBridge = _server.HasLegacyBridge
            }, ct).ConfigureAwait(false);
            return;
        }

        // Constant-time Bearer token check for all other /api/v1/* and /ws/* endpoints
        bool requiresAuth = path.StartsWith("/api/v1", StringComparison.OrdinalIgnoreCase) ||
                            path.StartsWith("/ws", StringComparison.OrdinalIgnoreCase);

        if (requiresAuth)
        {
            string? supplied = ExtractToken(ctx.Request);
            if (!ValidateToken(supplied, _settings.ApiToken))
            {
                await WriteJsonAsync(ctx.Response, 401, new
                {
                    error = "Unauthorized. Supply Authorization: Bearer <token>."
                }, ct).ConfigureAwait(false);
                return;
            }
        }

        // WebSocket live console
        if (path.Equals("/ws/console", StringComparison.OrdinalIgnoreCase))
        {
            if (!ctx.Request.IsWebSocketRequest)
            {
                await WriteJsonAsync(ctx.Response, 400, new { error = "WebSocket upgrade required." }, ct).ConfigureAwait(false);
                return;
            }

            HttpListenerWebSocketContext wsCtx = await ctx.AcceptWebSocketAsync(subProtocol: null).ConfigureAwait(false);
            using WebSocket ws = wsCtx.WebSocket;
            await HandleConsoleWebSocketAsync(ws, ct).ConfigureAwait(false);
            return;
        }

        // GET /api/v1/metrics
        if (method == "GET" && path.Equals("/api/v1/metrics", StringComparison.OrdinalIgnoreCase))
        {
            await WriteJsonAsync(ctx.Response, 200, new
            {
                world = _server.GetWorldSummary(),
                metrics = _server.GetMetricsSnapshot(),
                legacyBridge = _server.HasLegacyBridge,
                gc = new
                {
                    gen0 = GC.CollectionCount(0),
                    gen1 = GC.CollectionCount(1),
                    gen2 = GC.CollectionCount(2),
                    totalAllocatedBytes = GC.GetTotalAllocatedBytes(precise: false)
                }
            }, ct).ConfigureAwait(false);
            return;
        }

        // GET /api/v1/players
        if (method == "GET" && path.Equals("/api/v1/players", StringComparison.OrdinalIgnoreCase))
        {
            var players = _server.OnlinePlayers.Select(p => new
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
            });
            await WriteJsonAsync(ctx.Response, 200, players, ct).ConfigureAwait(false);
            return;
        }

        // POST /api/v1/players/{id}/kick
        if (method == "POST" && path.StartsWith("/api/v1/players/", StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith("/kick", StringComparison.OrdinalIgnoreCase))
        {
            string seg = path["/api/v1/players/".Length..^"/kick".Length];
            if (!int.TryParse(seg, out int id))
            {
                await WriteJsonAsync(ctx.Response, 400, new { error = "Invalid player slot ID." }, ct).ConfigureAwait(false);
                return;
            }

            IBoulderPlayer? player = _server.GetPlayer(id);
            if (player is null)
            {
                await WriteJsonAsync(ctx.Response, 404, new { error = $"Player slot {id} is not online." }, ct).ConfigureAwait(false);
                return;
            }

            KickPlayerRequest? req = await ReadJsonAsync<KickPlayerRequest>(ctx.Request, ct).ConfigureAwait(false);
            string reason = string.IsNullOrWhiteSpace(req?.Reason) ? "Kicked via Boulder Web Admin." : req.Reason;
            _server.RunOnMainThread(() => player.Kick(reason));
            await WriteJsonAsync(ctx.Response, 200, new { kicked = player.Name, reason }, ct).ConfigureAwait(false);
            return;
        }

        // GET /api/v1/plugins (Native hot-reloadable Boulder plugins)
        if (method == "GET" && path.Equals("/api/v1/plugins", StringComparison.OrdinalIgnoreCase))
        {
            await WriteJsonAsync(ctx.Response, 200, _plugins.GetLoadedPlugins(), ct).ConfigureAwait(false);
            return;
        }

        // GET /api/v1/legacy-plugins (Bridged TShock 6.x plugins)
        if (method == "GET" && path.Equals("/api/v1/legacy-plugins", StringComparison.OrdinalIgnoreCase))
        {
            await WriteJsonAsync(ctx.Response, 200, _server.GetLegacyPlugins(), ct).ConfigureAwait(false);
            return;
        }

        // POST /api/v1/plugins/{id}/reload
        if (method == "POST" && path.StartsWith("/api/v1/plugins/", StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith("/reload", StringComparison.OrdinalIgnoreCase))
        {
            string pluginId = Uri.UnescapeDataString(path["/api/v1/plugins/".Length..^"/reload".Length]);
            var res = await _plugins.HotReloadPluginAsync(pluginId, ct).ConfigureAwait(false);
            await WriteJsonAsync(ctx.Response, res.Success ? 200 : 404, new
            {
                success = res.Success,
                message = res.Message,
                plugin = res.Plugin
            }, ct).ConfigureAwait(false);
            return;
        }

        // POST /api/v1/plugins/{id}/unload
        if (method == "POST" && path.StartsWith("/api/v1/plugins/", StringComparison.OrdinalIgnoreCase) &&
            path.EndsWith("/unload", StringComparison.OrdinalIgnoreCase))
        {
            string pluginId = Uri.UnescapeDataString(path["/api/v1/plugins/".Length..^"/unload".Length]);
            var res = await _plugins.UnloadPluginAsync(pluginId, ct).ConfigureAwait(false);
            await WriteJsonAsync(ctx.Response, res.Success ? 200 : 404, new
            {
                success = res.Success,
                collected = res.ContextCollected,
                message = res.Message
            }, ct).ConfigureAwait(false);
            return;
        }

        // GET /api/v1/regions
        if (method == "GET" && path.Equals("/api/v1/regions", StringComparison.OrdinalIgnoreCase))
        {
            await WriteJsonAsync(ctx.Response, 200, _regions.GetAll(), ct).ConfigureAwait(false);
            return;
        }

        // GET /api/v1/bans
        if (method == "GET" && path.Equals("/api/v1/bans", StringComparison.OrdinalIgnoreCase))
        {
            await WriteJsonAsync(ctx.Response, 200, await _bans.GetActiveBansAsync(ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            return;
        }

        // POST /api/v1/command
        if (method == "POST" && path.Equals("/api/v1/command", StringComparison.OrdinalIgnoreCase))
        {
            ExecuteCommandRequest? req = await ReadJsonAsync<ExecuteCommandRequest>(ctx.Request, ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.Command))
            {
                await WriteJsonAsync(ctx.Response, 400, new { error = "Command cannot be empty." }, ct).ConfigureAwait(false);
                return;
            }

            var sender = new ConsoleCommandSender("WebAdmin", _consoleHub, captureOutput: true);
            bool handled = await _server.ExecuteCommandAsync(sender, req.Command, ct).ConfigureAwait(false);
            await WriteJsonAsync(ctx.Response, 200, new { handled, output = sender.CapturedOutput }, ct).ConfigureAwait(false);
            return;
        }

        // POST /api/v1/broadcast
        if (method == "POST" && path.Equals("/api/v1/broadcast", StringComparison.OrdinalIgnoreCase))
        {
            BroadcastRequest? req = await ReadJsonAsync<BroadcastRequest>(ctx.Request, ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.Message))
            {
                await WriteJsonAsync(ctx.Response, 400, new { error = "Message cannot be empty." }, ct).ConfigureAwait(false);
                return;
            }

            _server.RunOnMainThread(() => _server.Broadcast($"[Admin] {req.Message}"));
            await WriteJsonAsync(ctx.Response, 200, new { sent = true }, ct).ConfigureAwait(false);
            return;
        }

        await WriteJsonAsync(ctx.Response, 404, new { error = "Endpoint not found." }, ct).ConfigureAwait(false);
    }

    private async Task HandleConsoleWebSocketAsync(WebSocket ws, CancellationToken ct)
    {
        foreach (ConsoleLogEntry entry in _consoleHub.GetRecent(100))
        {
            await SendJsonWsAsync(ws, entry, ct).ConfigureAwait(false);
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

                    await SendJsonWsAsync(ws, entry, linkedCts.Token).ConfigureAwait(false);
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

    private static async Task WriteJsonAsync<T>(HttpListenerResponse response, int statusCode, T payload, CancellationToken ct)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
        response.StatusCode = statusCode;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
        response.Close();
    }

    private static async Task<T?> ReadJsonAsync<T>(HttpListenerRequest request, CancellationToken ct)
    {
        if (!request.HasEntityBody)
        {
            return default;
        }

        try
        {
            return await JsonSerializer.DeserializeAsync<T>(request.InputStream, JsonOpts, ct).ConfigureAwait(false);
        }
        catch
        {
            return default;
        }
    }

    private static async Task SendJsonWsAsync<T>(WebSocket ws, T payload, CancellationToken ct)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
    }

    private static string? ExtractToken(HttpListenerRequest request)
    {
        string? auth = request.Headers["Authorization"];
        if (!string.IsNullOrEmpty(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return auth[7..].Trim();
        }

        return request.QueryString["token"]?.Trim();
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
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            _cts.Dispose();
            _cts = null;
        }

        if (_listener is not null)
        {
            try
            {
                _listener.Stop();
                _listener.Close();
            }
            catch { }

            _listener = null;
        }

        if (_acceptLoop is not null)
        {
            try { await _acceptLoop.ConfigureAwait(false); } catch { }
            _acceptLoop = null;
        }
    }
}
