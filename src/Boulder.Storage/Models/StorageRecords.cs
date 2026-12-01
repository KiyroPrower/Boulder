namespace Boulder.Storage.Models;

public sealed record AccountRecord(
    long Id,
    string Username,
    string PasswordHash,
    string GroupName,
    string LastIp,
    string LastUuid,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastLoginUtc);

public sealed record GroupRecord(
    string Name,
    string? ParentName,
    string Prefix,
    string ChatColor,
    IReadOnlyList<string> Permissions);

public sealed record BanRecord(
    long Id,
    string TargetName,
    string TargetIp,
    string TargetUuid,
    string Reason,
    string IssuedBy,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    bool Revoked)
{
    public bool IsActiveAt(DateTimeOffset utcNow) =>
        !Revoked && (ExpiresAtUtc is null || ExpiresAtUtc.Value > utcNow);
}
