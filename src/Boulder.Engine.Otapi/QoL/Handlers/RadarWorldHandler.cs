using Boulder.Engine.Api;
using Boulder.Core.Configuration;
using Boulder.Sdk;
using Boulder.Sdk.Models;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class RadarWorldHandler
{
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<SpawnRateHandler?> _getSpawnRate;

    private static readonly string[] MoonPhases =
    {
        "Full Moon",
        "Waning Gibbous",
        "Third Quarter",
        "Waning Crescent",
        "New Moon",
        "Waxing Crescent",
        "First Quarter",
        "Waxing Gibbous"
    };

    private static readonly HashSet<int> SpecialRadarNpcs = new()
    {
        NPCID.TravellingMerchant,
        NPCID.SkeletonMerchant,
        NPCID.TruffleWorm,
        NPCID.EmpressButterfly,
        NPCID.MartianProbe,
        NPCID.LostGirl,
        NPCID.Nymph,
        NPCID.Pinky,
        NPCID.Tim,
        NPCID.RuneWizard,
        NPCID.DoctorBones,
        NPCID.DungeonSlime,
        NPCID.Mimic,
        NPCID.IceMimic,
        NPCID.BigMimicCorruption,
        NPCID.BigMimicCrimson,
        NPCID.BigMimicHallow,
        NPCID.BigMimicJungle,
        NPCID.GoblinScout,
        NPCID.Medusa,
        NPCID.Moth,
        NPCID.RainbowSlime,
        NPCID.Paladin,
        NPCID.BoneLee,
        NPCID.BloodNautilus
    };

    public RadarWorldHandler(
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig,
        Func<SpawnRateHandler?> getSpawnRate)
    {
        _engine = engine;
        _getConfig = getConfig;
        _getSpawnRate = getSpawnRate;
    }

    public void SendRareRadar(ICommandSender sender, IBoulderPlayer? player)
    {
        QoLSettings config = _getConfig();
        if (!config.Tools.EnableRadarAndWorldInfo)
        {
            sender.SendInfo("[SmartQoL] Rare Creature Radar is disabled on this server.");
            return;
        }

        NPC[] npcs = _engine.Npcs;
        if (npcs is null)
        {
            return;
        }

        Vector2 originTile = SmartQoLHelpers.GetOriginTile(player, _engine);
        var found = CollectRareNpcs(npcs, originTile);
        if (found.Count == 0)
        {
            sender.SendInfo("[SmartQoL] Radar scan complete: no rare creatures, Bound NPCs, or traveling merchants are currently active.");
            return;
        }

        found.Sort((a, b) => a.DistTiles.CompareTo(b.DistTiles));
        int showCount = Math.Min(found.Count, config.Tools.RadarMaxResults);

        sender.SendMessage($"=== Rare Creature Radar ({found.Count} active, showing nearest {showCount}) ===", new RgbaColor(255, 215, 90));
        for (int i = 0; i < showCount; i++)
        {
            var entry = found[i];
            string dir = SmartQoLHelpers.GetCompassDirection(originTile, new Vector2(entry.TileX, entry.TileY));
            sender.SendMessage(
                $"  #{i + 1} {entry.Name} — {entry.DistTiles:F0} tiles {dir} ({entry.TileX}, {entry.TileY})",
                new RgbaColor(140, 240, 175));

            if (player is { IsConnected: true } && i < 3)
            {
                SmartQoLHelpers.SendMapPing(player.Index, new Vector2(entry.TileX, entry.TileY));
            }
        }
    }

    public void SendWorldInfo(ICommandSender sender)
    {
        if (!_getConfig().Tools.EnableRadarAndWorldInfo)
        {
            sender.SendInfo("[SmartQoL] World Info is disabled on this server.");
            return;
        }

        string moon = Main.moonPhase >= 0 && Main.moonPhase < MoonPhases.Length
            ? MoonPhases[Main.moonPhase]
            : $"Phase {Main.moonPhase}";

        string clock = FormatTerrariaTime(Main.dayTime, Main.time);
        string questFish = GetAnglerQuestFishName();
        bool travelingMerchantHere = NPC.AnyNPCs(NPCID.TravellingMerchant);
        SpawnRateHandler? spawnRate = _getSpawnRate();
        string spawnText = spawnRate is null
            ? "Normal"
            : spawnRate.PausedForBoss
                ? $"{spawnRate.CurrentMode} (Paused: Boss)"
                : spawnRate.CurrentMode.ToString();

        string eventText = FormatActiveEvents();

        sender.SendMessage($"=== World Overview: {Main.worldName} ({(Main.hardMode ? "Hardmode" : "Pre-Hardmode")}) ===", new RgbaColor(130, 225, 255));
        sender.SendInfo($"  Time: {clock} | Moon: {moon} | Spawn Mode: {spawnText}");
        sender.SendInfo($"  World Purity: Hallow {WorldGen.tGood}% | Corruption {WorldGen.tEvil}% | Crimson {WorldGen.tBlood}%");
        sender.SendInfo($"  Angler Quest Fish: {questFish} | Traveling Merchant: {(travelingMerchantHere ? "Here!" : "Away")}");
        sender.SendInfo($"  Active Events: {eventText}");
    }

    private static List<(string Name, int TileX, int TileY, float DistTiles)> CollectRareNpcs(NPC[] npcs, Vector2 originTile)
    {
        var found = new List<(string Name, int TileX, int TileY, float DistTiles)>();
        int maxNpcs = Math.Min(npcs.Length, Main.maxNPCs);

        for (int i = 0; i < maxNpcs; i++)
        {
            NPC? npc = npcs[i];
            if (npc is not { active: true } || !IsRareOrSpecialNpc(npc))
            {
                continue;
            }

            int tx = (int)(npc.Center.X / 16f);
            int ty = (int)(npc.Center.Y / 16f);
            float dist = Vector2.Distance(originTile, new Vector2(tx, ty));
            found.Add((npc.FullName, tx, ty, dist));
        }

        return found;
    }

    private static bool IsRareOrSpecialNpc(NPC npc)
    {
        if (npc.rarity > 0 || SpecialRadarNpcs.Contains(npc.type))
        {
            return true;
        }

        return npc.type >= 0 &&
               npc.type < NPCID.Sets.BoundTownNPCs.Length &&
               NPCID.Sets.BoundTownNPCs[npc.type];
    }

    private static string FormatActiveEvents()
    {
        var events = new List<string>();
        if (Main.bloodMoon) events.Add("Blood Moon");
        if (Main.eclipse) events.Add("Solar Eclipse");
        if (Main.pumpkinMoon) events.Add("Pumpkin Moon");
        if (Main.snowMoon) events.Add("Frost Moon");
        if (Main.slimeRain) events.Add("Slime Rain");
        if (Sandstorm.Happening) events.Add("Sandstorm");
        if (Main.raining) events.Add("Rain");
        if (DD2Event.Ongoing) events.Add("Old One's Army");
        if (Main.invasionSize > 0) events.Add("Invasion");
        return events.Count > 0 ? string.Join(", ", events) : "None";
    }

    private static string GetAnglerQuestFishName()
    {
        if (Main.anglerQuestItemNetIDs is null || Main.anglerQuest < 0 || Main.anglerQuest >= Main.anglerQuestItemNetIDs.Length)
        {
            return "Unknown";
        }

        int fishId = Main.anglerQuestItemNetIDs[Main.anglerQuest];
        return ContentSamples.ItemsByType.TryGetValue(fishId, out Item? item) && item is not null
            ? item.Name
            : $"Item #{fishId}";
    }

    private static string FormatTerrariaTime(bool dayTime, double time)
    {
        double totalHours = time / 3600.0 + (dayTime ? 4.5 : 19.5);
        if (totalHours >= 24.0)
        {
            totalHours -= 24.0;
        }

        int hour = (int)totalHours;
        int minute = (int)((totalHours - hour) * 60.0);
        string period = dayTime ? "Day" : "Night";
        return $"{hour:D2}:{minute:D2} ({period})";
    }
}
