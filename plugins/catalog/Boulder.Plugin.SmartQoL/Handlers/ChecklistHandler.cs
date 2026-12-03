using Boulder.Engine.Api;
using Boulder.Plugin.SmartQoL.Configuration;
using Boulder.Sdk;
using Boulder.Sdk.Models;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.SmartQoL.Handlers;

public sealed class ChecklistHandler
{
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<PluginConfig> _getConfig;

    private static readonly (string Name, string Summon, bool IsHardmode, Func<bool> IsDefeated)[] BossEntries =
    {
        ("King Slime", "Slime Crown / Slime Rain", false, () => NPC.downedSlimeKing),
        ("Eye of Cthulhu", "Suspicious Looking Eye", false, () => NPC.downedBoss1),
        ("Eater of Worlds / Brain of Cthulhu", "Worm Food / Bloody Spine", false, () => NPC.downedBoss2),
        ("Queen Bee", "Abeemination", false, () => NPC.downedQueenBee),
        ("Skeletron", "Talk to Old Man at Dungeon", false, () => NPC.downedBoss3),
        ("Deerclops", "Deer Thing", false, () => NPC.downedDeerclops),
        ("Wall of Flesh", "Guide Voodoo Doll in Underworld", false, () => Main.hardMode),
        ("Queen Slime", "Gelatin Crystal (Hallow)", true, () => NPC.downedQueenSlime),
        ("The Destroyer", "Mechanical Worm", true, () => NPC.downedMechBoss1),
        ("The Twins", "Mechanical Eye", true, () => NPC.downedMechBoss2),
        ("Skeletron Prime", "Mechanical Skull", true, () => NPC.downedMechBoss3),
        ("Plantera", "Break Plantera's Bulb (Jungle)", true, () => NPC.downedPlantBoss),
        ("Golem", "Lihzahrd Power Cell (Temple)", true, () => NPC.downedGolemBoss),
        ("Duke Fishron", "Fish with Truffle Worm (Ocean)", true, () => NPC.downedFishron),
        ("Empress of Light", "Kill Prismatic Lacewing (Hallow)", true, () => NPC.downedEmpressOfLight),
        ("Lunatic Cultist", "Defeat Cultists at Dungeon", true, () => NPC.downedAncientCultist),
        ("Moon Lord", "Defeat all 4 Celestial Pillars / Celestial Sigil", true, () => NPC.downedMoonlord)
    };

    private static readonly (int NpcId, string Name, string Condition)[] TownNpcEntries =
    {
        (NPCID.Guide, "Guide", "Present from world start"),
        (NPCID.Merchant, "Merchant", "Hold 50+ Silver Coins"),
        (NPCID.Nurse, "Nurse", "Use a Life Crystal & have Merchant"),
        (NPCID.Demolitionist, "Demolitionist", "Hold an explosive & have Merchant"),
        (NPCID.DyeTrader, "Dye Trader", "Hold dye item & defeat a boss / have 4+ NPCs"),
        (NPCID.Angler, "Angler", "Find sleeping at the Ocean"),
        (NPCID.BestiaryGirl, "Zoologist", "Fill 10% of the Bestiary"),
        (NPCID.Dryad, "Dryad", "Defeat EoC, EoW/BoC, or Skeletron"),
        (NPCID.Painter, "Painter", "Have 8+ Town NPCs"),
        (NPCID.Golfer, "Golfer", "Rescue in Underground Desert"),
        (NPCID.ArmsDealer, "Arms Dealer", "Hold a gun or bullets"),
        (NPCID.DD2Bartender, "Tavernkeep", "Rescue after defeating EoW/BoC"),
        (NPCID.Stylist, "Stylist", "Rescue in a Spider Cave"),
        (NPCID.GoblinTinkerer, "Goblin Tinkerer", "Rescue underground after Goblin Army"),
        (NPCID.WitchDoctor, "Witch Doctor", "Defeat Queen Bee"),
        (NPCID.Clothier, "Clothier", "Defeat Skeletron"),
        (NPCID.Mechanic, "Mechanic", "Rescue in the Dungeon"),
        (NPCID.PartyGirl, "Party Girl", "Random chance with 14+ Town NPCs"),
        (NPCID.Wizard, "Wizard", "Rescue underground in Hardmode"),
        (NPCID.TaxCollector, "Tax Collector", "Purify Tortured Soul in Underworld (Hardmode)"),
        (NPCID.Truffle, "Truffle", "Surface Glowing Mushroom biome house (Hardmode)"),
        (NPCID.Pirate, "Pirate", "Defeat Pirate Invasion (Hardmode)"),
        (NPCID.Steampunker, "Steampunker", "Defeat any Mechanical Boss (Hardmode)"),
        (NPCID.Cyborg, "Cyborg", "Defeat Plantera (Hardmode)"),
        (NPCID.Princess, "Princess", "Have all other non-Santa Town NPCs")
    };

    public ChecklistHandler(IBoulderEngineAccess engine, Func<PluginConfig> getConfig)
    {
        _engine = engine;
        _getConfig = getConfig;
    }

    public void SendBossChecklist(ICommandSender sender, string? filter)
    {
        if (!_getConfig().EnableChecklists)
        {
            sender.SendInfo("[SmartQoL] Boss Checklist is disabled on this server.");
            return;
        }

        if (!TryParseBossFilter(filter, out bool showPre, out bool showHm))
        {
            sender.SendError("Usage: /qol bosses [all|pre|hm]");
            return;
        }

        int defeatedCount = BossEntries.Count(static b => b.IsDefeated());
        sender.SendMessage($"=== Boss Checklist ({defeatedCount}/{BossEntries.Length} defeated) ===", new RgbaColor(255, 215, 90));

        foreach (var boss in BossEntries)
        {
            if (boss.IsHardmode ? showHm : showPre)
            {
                SendBossEntry(sender, boss);
            }
        }
    }

    private static bool TryParseBossFilter(string? filter, out bool showPre, out bool showHm)
    {
        switch ((filter ?? "all").ToLowerInvariant())
        {
            case "all":
                showPre = true;
                showHm = true;
                return true;
            case "pre":
            case "prehm":
                showPre = true;
                showHm = false;
                return true;
            case "hm":
            case "hardmode":
                showPre = false;
                showHm = true;
                return true;
            default:
                showPre = false;
                showHm = false;
                return false;
        }
    }

    private static void SendBossEntry(
        ICommandSender sender,
        (string Name, string Summon, bool IsHardmode, Func<bool> IsDefeated) boss)
    {
        bool down = boss.IsDefeated();
        string tag = down ? "[DONE]" : "[TODO]";
        string tier = boss.IsHardmode ? "HM" : "Pre";
        RgbaColor color = down ? new RgbaColor(110, 240, 130) : new RgbaColor(255, 135, 120);
        sender.SendMessage($"  {tag} ({tier}) {boss.Name} — {boss.Summon}", color);
    }

    public void SendTownNpcCensus(ICommandSender sender)
    {
        if (!_getConfig().EnableChecklists)
        {
            sender.SendInfo("[SmartQoL] Town NPC Census is disabled on this server.");
            return;
        }

        HashSet<int> aliveTypes = CollectAliveTownNpcTypes();
        var missing = new List<(string Name, string Condition)>();
        int presentCount = 0;

        foreach (var entry in TownNpcEntries)
        {
            if (aliveTypes.Contains(entry.NpcId))
            {
                presentCount++;
            }
            else
            {
                missing.Add((entry.Name, entry.Condition));
            }
        }

        sender.SendMessage($"=== Town NPC Census ({presentCount}/{TownNpcEntries.Length} present) ===", new RgbaColor(130, 225, 255));
        if (missing.Count == 0)
        {
            sender.SendSuccess("All standard Town NPCs have moved into your world!");
            return;
        }

        sender.SendInfo($"Missing Town NPCs ({missing.Count}):");
        foreach (var m in missing)
        {
            sender.SendMessage($"  [MISSING] {m.Name} — {m.Condition}", new RgbaColor(255, 200, 115));
        }
    }

    private HashSet<int> CollectAliveTownNpcTypes()
    {
        var aliveTypes = new HashSet<int>();
        NPC[] npcs = _engine.Npcs;
        if (npcs is null)
        {
            return aliveTypes;
        }

        int maxNpcs = Math.Min(npcs.Length, Main.maxNPCs);
        for (int i = 0; i < maxNpcs; i++)
        {
            if (npcs[i] is { active: true, townNPC: true } npc)
            {
                aliveTypes.Add(npc.type);
            }
        }

        return aliveTypes;
    }
}
