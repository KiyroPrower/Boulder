using Boulder.Core.Configuration;

namespace Boulder.Engine.Otapi.QoL.Models;

public sealed class PlayerQoLState
{
    public MagnetMode MagnetMode { get; set; }
    public bool BlockTombstones { get; set; }
    public bool StationAuraEnabled { get; set; }
    public bool KeepBuffsOnDeath { get; set; }
    public bool InfiniteBuffsEnabled { get; set; }
    public bool TeamBuffShareEnabled { get; set; }
    public bool AutoDoorsEnabled { get; set; }
    public bool AutoReplantEnabled { get; set; }
    public bool PortableArenaBuffsEnabled { get; set; }
    public bool CritterProtectionEnabled { get; set; }
    public long IgnoreMagnetUntilTick { get; set; }
    public long LastNurseHealTick { get; set; }
    public long LastLocateTick { get; set; }

    public Dictionary<int, long> TrackedBuffExpiresAtTick { get; } = new();
    public Dictionary<int, int> SavedDeathBuffs { get; } = new();
    public bool IsAwaitingBuffRestore { get; set; }
    public long RestoreBuffsAtTick { get; set; }

    public PlayerQoLState(
        MagnetMode defaultMagnetMode,
        bool defaultBlockTombstones,
        bool defaultStationAura,
        bool defaultKeepBuffsOnDeath,
        bool defaultInfiniteBuffs,
        bool defaultTeamBuffShare,
        bool defaultAutoDoors,
        bool defaultAutoReplant,
        bool defaultPortableArenaBuffs,
        bool defaultCritterProtection)
    {
        MagnetMode = defaultMagnetMode;
        BlockTombstones = defaultBlockTombstones;
        StationAuraEnabled = defaultStationAura;
        KeepBuffsOnDeath = defaultKeepBuffsOnDeath;
        InfiniteBuffsEnabled = defaultInfiniteBuffs;
        TeamBuffShareEnabled = defaultTeamBuffShare;
        AutoDoorsEnabled = defaultAutoDoors;
        AutoReplantEnabled = defaultAutoReplant;
        PortableArenaBuffsEnabled = defaultPortableArenaBuffs;
        CritterProtectionEnabled = defaultCritterProtection;
    }
}
