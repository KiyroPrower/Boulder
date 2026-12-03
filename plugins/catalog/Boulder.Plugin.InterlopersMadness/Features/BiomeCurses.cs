using Boulder.Sdk;
using Terraria;

namespace Boulder.Plugin.InterlopersMadness;

public readonly record struct ZoneFlags(
    bool Crimson = false,
    bool Corruption = false,
    bool Jungle = false,
    bool Underworld = false,
    bool Underground = false)
{
    public bool Any => Crimson || Corruption || Jungle || Underworld;
}

public static class CurseRules
{
    public static IReadOnlyList<BuffGrant> Evaluate(
        BiomeCursesConfig config,
        ZoneFlags zones,
        Func<bool> isInWater)
    {
        if (!config.Enabled || !zones.Any)
        {
            return Array.Empty<BuffGrant>();
        }

        List<BuffGrant> grants = new(8);
        AddBiomeGrants(grants, config, zones);
        AddWaterGrants(grants, config, zones, isInWater);
        return grants;
    }

    private static void AddBiomeGrants(List<BuffGrant> grants, BiomeCursesConfig config, ZoneFlags zones)
    {
        if (zones.Crimson)
        {
            if (config.CrimsonBiome.Enabled)
            {
                Add(grants, config.CrimsonBiome);
            }

            if (zones.Underground && config.CrimsonUnderground.Enabled)
            {
                Add(grants, config.CrimsonUnderground);
            }
        }

        if (zones.Corruption)
        {
            if (zones.Underground && config.CorruptionUnderground.Enabled)
            {
                Add(grants, config.CorruptionUnderground);
            }
            else if (config.CorruptionBiome.Enabled)
            {
                Add(grants, config.CorruptionBiome);
            }
        }

        if (zones.Underworld && config.Underworld.Enabled)
        {
            Add(grants, config.Underworld);
        }
    }

    private static void AddWaterGrants(
        List<BuffGrant> grants,
        BiomeCursesConfig config,
        ZoneFlags zones,
        Func<bool> isInWater)
    {
        bool crimsonWater = zones.Crimson && config.CrimsonWater.Enabled;
        bool corruptionWater = zones.Corruption && config.CorruptionWater.Enabled;
        bool jungleWater = zones.Jungle && config.JungleWater.Enabled;
        if (!(crimsonWater || corruptionWater || jungleWater) || !isInWater())
        {
            return;
        }

        if (crimsonWater)
        {
            Add(grants, config.CrimsonWater);
        }

        if (corruptionWater)
        {
            Add(grants, config.CorruptionWater);
        }

        if (jungleWater)
        {
            Add(grants, config.JungleWater);
        }
    }

    private static void Add(List<BuffGrant> grants, BuffRule rule) =>
        grants.Add(new BuffGrant(rule.BuffId, rule.DurationTicks));
}

internal sealed class BiomeCurses : IFeature
{
    private readonly BuffTracker _buffs;
    private BiomeCursesConfig _config = new();

    public string Name => "BiomeCurses";
    public bool Enabled => _config.Enabled;

    public BiomeCurses(BuffTracker buffs)
    {
        _buffs = buffs;
    }

    public void Reload(MadnessConfig config) => _config = config.BiomeCurses;

    public void Tick(IBoulderPlayer player, Player nativePlayer)
    {
        ZoneFlags zones = new(
            nativePlayer.ZoneCrimson,
            nativePlayer.ZoneCorrupt,
            nativePlayer.ZoneJungle,
            nativePlayer.ZoneUnderworldHeight,
            nativePlayer.ZoneDirtLayerHeight || nativePlayer.ZoneRockLayerHeight);

        IReadOnlyList<BuffGrant> grants = CurseRules.Evaluate(_config, zones, () => IsInWater(nativePlayer));
        if (grants.Count == 0 || Perms.IsImmune(player))
        {
            return;
        }

        for (int i = 0; i < grants.Count; i++)
        {
            BuffGrant grant = grants[i];
            _buffs.Ensure(player, nativePlayer, grant.BuffId, grant.DurationTicks);
        }
    }

    internal static bool IsInWater(Player nativePlayer)
    {
        if (!Collision.WetCollision(nativePlayer.position, nativePlayer.width, nativePlayer.height))
        {
            return false;
        }

        if (Collision.honey || Collision.shimmer)
        {
            return false;
        }

        return !Collision.LavaCollision(nativePlayer.position, nativePlayer.width, nativePlayer.height);
    }
}
