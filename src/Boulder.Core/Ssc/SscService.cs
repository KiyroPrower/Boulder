using Boulder.Core.Configuration;
using Boulder.Sdk;
using Boulder.Sdk.Models;
using Boulder.Storage.Repositories;
using Microsoft.Extensions.Logging;

namespace Boulder.Core.Ssc;

/// <summary>
/// Non-blocking transactional Server-Side Character (SSC) manager with versioned snapshot backups
/// and instant point-in-time rollback.
/// </summary>
public sealed class SscService
{
    private readonly SscRepository _repo;
    private readonly Func<BoulderConfig.SscSettings> _getSettings;
    private readonly ILogger<SscService> _logger;

    public SscService(
        SscRepository repo,
        Func<BoulderConfig.SscSettings> getSettings,
        ILogger<SscService> logger)
    {
        _repo = repo;
        _getSettings = getSettings;
        _logger = logger;
    }

    public bool IsEnabled => _getSettings().Enabled;

    public async Task<bool> LoadAndApplyAsync(IBoulderPlayer player, string worldName, CancellationToken ct = default)
    {
        if (!IsEnabled || !player.IsAuthenticated || player.AccountId is null)
        {
            return false;
        }

        SscCharacterSnapshot? snapshot = await _repo.LoadLatestAsync(player.AccountId.Value, worldName, ct).ConfigureAwait(false);
        if (snapshot is null)
        {
            // First login on this world: capture initial state transactionally
            SscCharacterSnapshot initial = player.CaptureSscSnapshot() with
            {
                AccountId = player.AccountId.Value,
                WorldName = worldName
            };
            await _repo.SaveTransactionalAsync(initial, ct).ConfigureAwait(false);
            return false;
        }

        player.ApplySscSnapshot(snapshot);
        _logger.LogInformation("Applied SSC snapshot v{Version} for '{Account}' on world '{World}'.",
            snapshot.Version, player.AccountName, worldName);
        return true;
    }

    public async Task<SscCharacterSnapshot?> SavePlayerAsync(IBoulderPlayer player, string worldName, CancellationToken ct = default)
    {
        if (!IsEnabled || !player.IsAuthenticated || player.AccountId is null)
        {
            return null;
        }

        SscCharacterSnapshot current = player.CaptureSscSnapshot() with
        {
            AccountId = player.AccountId.Value,
            WorldName = worldName
        };

        return await _repo.SaveTransactionalAsync(current, ct).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<int>> GetVersionsAsync(long accountId, string worldName, CancellationToken ct = default) =>
        _repo.ListHistoryVersionsAsync(accountId, worldName, ct);

    public async Task<SscCharacterSnapshot?> RollbackAsync(IBoulderPlayer? onlinePlayer, long accountId, string worldName, int version, CancellationToken ct = default)
    {
        SscCharacterSnapshot? restored = await _repo.RollbackToVersionAsync(accountId, worldName, version, ct).ConfigureAwait(false);
        if (restored is not null && onlinePlayer is { IsConnected: true })
        {
            onlinePlayer.ApplySscSnapshot(restored);
        }

        return restored;
    }
}
