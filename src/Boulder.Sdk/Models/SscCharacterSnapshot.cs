namespace Boulder.Sdk.Models;

public readonly record struct SscItemSlot(int NetId, int Stack, byte Prefix);

/// <summary>
/// Full, versioned Server-Side Character snapshot persisted atomically in Boulder's async SQLite WAL store.
/// </summary>
public sealed record SscCharacterSnapshot(
    long AccountId,
    string WorldName,
    int Version,
    int Health,
    int MaxHealth,
    int Mana,
    int MaxMana,
    int QuestsCompleted,
    SscItemSlot[] Inventory,
    SscItemSlot[] Armor,
    SscItemSlot[] Dye,
    SscItemSlot[] MiscEquips,
    SscItemSlot[] MiscDyes,
    SscItemSlot[] PiggyBank,
    SscItemSlot[] Safe,
    SscItemSlot[] DefendersForge,
    SscItemSlot[] VoidVault,
    DateTimeOffset SavedAtUtc);
