using System.Collections.Concurrent;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.Logging;

namespace Boulder.Plugin.BedSet;

public sealed record BedSpawnPoint(int X, int Y);

public sealed class BedSetPlugin : BoulderPluginBase
{
    private const string KeyPrefix = "spawn:";
    private static readonly TimeSpan SpawnTeleportDelay = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<string, BedSpawnPoint> _spawns = new(StringComparer.OrdinalIgnoreCase);
    private IPluginContext? _context;

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.bedset",
        "BedSet",
        new Version(1, 0, 0, 8),
        "cmgy",
        "Sets and persists custom per-player respawn points via /shome.");

    public override async ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        await LoadStoredSpawnsAsync(context, cancellationToken).ConfigureAwait(false);

        context.Subscribe<PlayerSpawnEvent>(OnPlayerSpawn);
        context.RegisterCommands(this);
        context.Logger.LogInformation("BedSet enabled with {Count} saved spawn point(s).", _spawns.Count);
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _spawns.Clear();
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "shome",
        Permission = "bed.spawn.set",
        Description = "Set or clear your custom respawn point.",
        Usage = "/shome [clear]",
        PlayerOnly = true)]
    public async Task SetHomeCommandAsync(CommandContext ctx)
    {
        IPluginContext? context = _context;
        IBoulderPlayer? player = ctx.Player;
        if (context is null || player is null)
        {
            return;
        }

        string normalized = NormalizeName(player.Name);
        string storageKey = KeyPrefix + normalized;

        if (ctx.Args.Count > 0 && IsClearSubcommand(ctx.Args[0]))
        {
            _spawns.TryRemove(normalized, out _);
            await context.Storage.DeleteAsync(storageKey, ctx.CancellationToken).ConfigureAwait(false);
            ctx.ReplySuccess("Custom spawn point cleared.");
            return;
        }

        var point = new BedSpawnPoint(player.TileX, player.TileY);
        _spawns[normalized] = point;
        await context.Storage.SetAsync(storageKey, point, ctx.CancellationToken).ConfigureAwait(false);
        ctx.ReplySuccess($"Spawn point set successfully! (<{point.X}, {point.Y}>)");
    }

    private void OnPlayerSpawn(PlayerSpawnEvent e)
    {
        if (e.IsCancelled || _context is null)
        {
            return;
        }

        string normalized = NormalizeName(e.Player.Name);
        if (!_spawns.TryGetValue(normalized, out BedSpawnPoint? spawn))
        {
            return;
        }

        int playerIndex = e.Player.Index;
        string playerName = e.Player.Name;
        _context.RunAfter(SpawnTeleportDelay, () => TeleportSavedSpawn(playerIndex, playerName, spawn));
    }

    private void TeleportSavedSpawn(int playerIndex, string expectedName, BedSpawnPoint spawn)
    {
        IBoulderPlayer? player = _context?.Server.GetPlayer(playerIndex);
        if (player is null || !player.IsConnected || player.IsDead)
        {
            return;
        }

        if (!string.Equals(player.Name, expectedName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        player.Teleport(spawn.X, spawn.Y);
    }

    private async Task LoadStoredSpawnsAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        _spawns.Clear();
        IReadOnlyList<string> keys = await context.Storage.ListKeysAsync(cancellationToken).ConfigureAwait(false);
        foreach (string key in keys)
        {
            if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            BedSpawnPoint? point = await context.Storage.GetAsync<BedSpawnPoint>(key, cancellationToken).ConfigureAwait(false);
            if (point is not null)
            {
                _spawns[key[KeyPrefix.Length..]] = point;
            }
        }
    }

    private static bool IsClearSubcommand(string arg) =>
        string.Equals(arg, "clear", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(arg, "reset", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeName(string name) => name.Trim().ToLowerInvariant();
}
