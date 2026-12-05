using System.Text;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Engine;
using Boulder.Sdk.Models;

namespace Boulder.Engine.Otapi.Essentials.Utilities;

internal readonly record struct PageDisplayOptions(
    string HeaderTitle,
    string FooterCommandPrefix,
    string EmptyMessage,
    int PageSize = 6);

internal static class EssentialsTextHelper
{
    internal const int MaxDurationSeconds = int.MaxValue / 1000;

    internal static string NormalizeKey(string value) => value.Trim().ToLowerInvariant();

    internal static string SplitPascalCase(string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(identifier.Length + 8);
        for (int i = 0; i < identifier.Length; i++)
        {
            char c = identifier[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(identifier[i - 1]))
            {
                sb.Append(' ');
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    internal static bool TryParseDuration(string input, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string trimmed = input.Trim();
        if (int.TryParse(trimmed, out int rawSeconds))
        {
            if (rawSeconds <= 0 || rawSeconds > MaxDurationSeconds)
            {
                return false;
            }

            duration = TimeSpan.FromSeconds(rawSeconds);
            return true;
        }

        long totalSeconds = 0;
        int index = 0;
        while (index < trimmed.Length)
        {
            if (!TryReadDurationSegment(trimmed, ref index, out long segmentSeconds))
            {
                return false;
            }

            totalSeconds += segmentSeconds;
            if (totalSeconds > MaxDurationSeconds)
            {
                return false;
            }
        }

        if (totalSeconds <= 0)
        {
            return false;
        }

        duration = TimeSpan.FromSeconds(totalSeconds);
        return true;
    }

    private static bool TryReadDurationSegment(string text, ref int index, out long segmentSeconds)
    {
        segmentSeconds = 0;
        int start = index;
        while (index < text.Length && char.IsDigit(text[index]))
        {
            index++;
        }

        if (index == start || index >= text.Length)
        {
            return false;
        }

        if (!long.TryParse(text.AsSpan(start, index - start), out long amount) || amount < 0)
        {
            return false;
        }

        long multiplier = char.ToLowerInvariant(text[index++]) switch
        {
            's' => 1,
            'm' => 60,
            'h' => 3600,
            'd' => 86400,
            _ => -1
        };

        if (multiplier < 0)
        {
            return false;
        }

        segmentSeconds = amount * multiplier;
        return true;
    }

    internal static string FormatRemaining(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
        {
            return "0s";
        }

        var parts = new List<string>(4);
        if (remaining.Days > 0) parts.Add($"{remaining.Days}d");
        if (remaining.Hours > 0) parts.Add($"{remaining.Hours}h");
        if (remaining.Minutes > 0) parts.Add($"{remaining.Minutes}m");
        if (remaining.Seconds > 0 || parts.Count == 0) parts.Add($"{remaining.Seconds}s");
        return string.Join(' ', parts);
    }

    internal static IReadOnlyList<IBoulderPlayer> FindOnlinePlayers(IBoulderServer server, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<IBoulderPlayer>();
        }

        if (byte.TryParse(query, out byte slotIndex))
        {
            IBoulderPlayer? bySlot = server.GetPlayer(slotIndex);
            if (bySlot is { IsConnected: true })
            {
                return [bySlot];
            }
        }

        var matches = new List<IBoulderPlayer>();
        IBoulderPlayer? exactCaseInsensitive = null;
        foreach (IBoulderPlayer player in server.OnlinePlayers)
        {
            if (!player.IsConnected)
            {
                continue;
            }

            if (string.Equals(player.Name, query, StringComparison.Ordinal))
            {
                return [player];
            }

            if (exactCaseInsensitive is null && string.Equals(player.Name, query, StringComparison.OrdinalIgnoreCase))
            {
                exactCaseInsensitive = player;
            }

            if (player.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(player);
            }
        }

        if (exactCaseInsensitive is not null)
        {
            return [exactCaseInsensitive];
        }

        return matches;
    }

    /// <summary>
    /// Extracts the un-mangled trailing substring from <paramref name="rawInput"/> after skipping
    /// the command name plus <paramref name="argumentTokensToSkip"/> argument tokens (handling quotes).
    /// </summary>
    internal static string ExtractTailAfterTokens(string rawInput, int argumentTokensToSkip)
    {
        string trimmed = rawInput.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('.'))
        {
            trimmed = trimmed[1..].TrimStart();
        }

        int totalToSkip = 1 + Math.Max(0, argumentTokensToSkip);
        int index = 0;
        for (int skipped = 0; skipped < totalToSkip; skipped++)
        {
            index = SkipWhitespace(trimmed, index);
            if (index >= trimmed.Length)
            {
                return string.Empty;
            }

            index = AdvancePastToken(trimmed, index);
        }

        index = SkipWhitespace(trimmed, index);
        return index < trimmed.Length ? trimmed[index..] : string.Empty;
    }

    private static int SkipWhitespace(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        return index;
    }

    private static int AdvancePastToken(string text, int index)
    {
        bool inQuotes = false;
        while (index < text.Length)
        {
            char c = text[index];
            if (c == '"' && (index == 0 || text[index - 1] != '\\'))
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                break;
            }

            index++;
        }

        return index;
    }

    internal static void SendPage(
        CommandContext ctx,
        int requestedPage,
        IReadOnlyList<string> items,
        PageDisplayOptions options)
    {
        if (items.Count == 0)
        {
            ctx.ReplyInfo(options.EmptyMessage);
            return;
        }

        int pageSize = Math.Max(1, options.PageSize);
        int totalPages = (items.Count + pageSize - 1) / pageSize;
        int page = Math.Clamp(requestedPage, 1, totalPages);
        int start = (page - 1) * pageSize;
        int end = Math.Min(start + pageSize, items.Count);

        ctx.ReplySuccess($"{options.HeaderTitle} ({page}/{totalPages}):");
        for (int i = start; i < end; i++)
        {
            ctx.ReplyInfo(items[i]);
        }

        if (page < totalPages)
        {
            ctx.Reply($"Type {options.FooterCommandPrefix} {page + 1} for more.", RgbaColor.Warning);
        }
    }
}

/// <summary>
/// Wraps a real <see cref="IBoulderPlayer"/> for <c>/sudo -force</c> so command dispatch grants all permissions
/// without mutating the target player's underlying RBAC group.
/// </summary>
internal sealed class ForcedSudoPlayerWrapper : IBoulderPlayer
{
    private readonly IBoulderPlayer _inner;

    public ForcedSudoPlayerWrapper(IBoulderPlayer inner) => _inner = inner;

    public string Name => _inner.Name;
    public bool IsConsole => false;
    public string GroupName => "superadmin";
    public bool HasPermission(string permission) => true;
    public void SendMessage(string message, RgbaColor? color = null) => _inner.SendMessage(message, color);

    public int Index => _inner.Index;
    public bool IsConnected => _inner.IsConnected;
    public bool IsAuthenticated => _inner.IsAuthenticated;
    public long? AccountId => _inner.AccountId;
    public string? AccountName => _inner.AccountName;
    public string IpAddress => _inner.IpAddress;
    public string ClientUuid => _inner.ClientUuid;
    public int TileX => _inner.TileX;
    public int TileY => _inner.TileY;
    public int Health => _inner.Health;
    public int MaxHealth => _inner.MaxHealth;
    public int Mana => _inner.Mana;
    public int MaxMana => _inner.MaxMana;
    public bool IsDead => _inner.IsDead;

    public float PositionX => _inner.PositionX;
    public float PositionY => _inner.PositionY;
    public float VelocityX => _inner.VelocityX;
    public float VelocityY => _inner.VelocityY;
    public byte Team => _inner.Team;
    public bool IsPvpEnabled => _inner.IsPvpEnabled;
    public int Defense => _inner.Defense;
    public int SelectedSlot => _inner.SelectedSlot;
    public int RespawnTimer => _inner.RespawnTimer;

    public void SetAuthentication(long accountId, string accountName, string groupName) =>
        _inner.SetAuthentication(accountId, accountName, groupName);
    public void SetGroup(string groupName) => _inner.SetGroup(groupName);
    public void Kick(string reason) => _inner.Kick(reason);
    public void Heal(int amount) => _inner.Heal(amount);
    public void Teleport(int tileX, int tileY) => _inner.Teleport(tileX, tileY);
    public void SendRawPacket(byte[] framedPacket) => _inner.SendRawPacket(framedPacket);
    public void SendNpcBuff(int npcIndex, int buffId, int durationTicks) => _inner.SendNpcBuff(npcIndex, buffId, durationTicks);
    public void SendWorldInfoOverride(bool? remixWorld = null, bool? tenthAnniversaryWorld = null) =>
        _inner.SendWorldInfoOverride(remixWorld, tenthAnniversaryWorld);
    public void SyncWorldInfo() => _inner.SyncWorldInfo();
    public SscCharacterSnapshot CaptureSscSnapshot() => _inner.CaptureSscSnapshot();
    public void ApplySscSnapshot(SscCharacterSnapshot snapshot) => _inner.ApplySscSnapshot(snapshot);
    public IReadOnlyList<PlayerBuffSnapshot> GetBuffs() => _inner.GetBuffs();
    public IReadOnlyList<ItemSlotSnapshot> GetInventory() => _inner.GetInventory();
    public IReadOnlyList<ItemSlotSnapshot> GetEquipment() => _inner.GetEquipment();
    public PlayerAppearanceSnapshot GetAppearance() => _inner.GetAppearance();
    public void AddBuff(int buffType, int durationTicks) => _inner.AddBuff(buffType, durationTicks);
    public void ClearBuff(int buffType) => _inner.ClearBuff(buffType);
    public void SetPvp(bool enabled, bool sync = true) => _inner.SetPvp(enabled, sync);
    public void SetTeam(byte team, bool sync = true) => _inner.SetTeam(team, sync);
    public void Damage(int amount, string? deathReason = null, int hitDirection = 0, bool pvp = false) =>
        _inner.Damage(amount, deathReason, hitDirection, pvp);
    public void Kill(string? deathReason = null) => _inner.Kill(deathReason);
    public void Respawn() => _inner.Respawn();
    public bool GiveItem(int itemType, int stack = 1, byte prefix = 0) => _inner.GiveItem(itemType, stack, prefix);
    public void SetVelocity(float vx, float vy) => _inner.SetVelocity(vx, vy);
}
