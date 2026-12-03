using Boulder.Sdk;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.Challenger.Handlers;

internal static class TipsHandler
{
    private readonly record struct TipEntry(string Text, Color Color, float YOffset);

    private static readonly Dictionary<short, TipEntry> StaticTips = BuildStaticTips();

    public static void DisplayTips(ChallengerRuntime runtime, IBoulderPlayer player, short itemType)
    {
        if ((uint)player.Index >= (uint)Main.player.Length)
        {
            return;
        }

        Vector2 center = Main.player[player.Index].Center;
        if (TryGetDashTip(itemType, runtime.Config.CthulhuShieldTime, out TipEntry tip) || StaticTips.TryGetValue(itemType, out tip))
        {
            runtime.SendCombatText(player, tip.Text, tip.Color, center + new Vector2(0f, tip.YOffset));
            return;
        }

        HardmodeGearHandler.TryDisplayTip(runtime, player, itemType);
    }

    private static bool TryGetDashTip(short itemType, int cooldownSeconds, out TipEntry tip)
    {
        string? name = itemType switch
        {
            3097 => "Shield of Cthulhu",
            977 => "Tabi",
            984 => "Master Ninja Gear",
            _ => null
        };

        if (name is null)
        {
            tip = default;
            return false;
        }

        tip = new TipEntry(
            $"[{name}]\nChallenge Mode Bonus: Grants brief invincibility when dashing,\ncooldown: {cooldownSeconds}s",
            new Color(255, 199, 199),
            0f);
        return true;
    }

    private static Dictionary<short, TipEntry> BuildStaticTips()
    {
        var map = new Dictionary<short, TipEntry>();
        Register(map, "[Mining Set]\nChallenge Mode Bonus: Grants permanent Mining and Sugar Rush buffs;\nenables Vein Miner ability", new Color(91, 101, 132), -24f, 88, 4008, 410, 411);
        Register(map, "[Angler Set]\nChallenge Mode Bonus: Grants permanent Sonar, Fishing, Crate,\nand Calming buffs", new Color(91, 101, 132), -24f, 2367, 2368, 2369);
        Register(map, "[Ninja Set]\nChallenge Mode Bonus: 25% chance to dodge non-lethal damage\nand release smoke", Color.Black, -24f, 256, 257, 258);
        Register(map, "[Fossil Set]\nChallenge Mode Bonus: Summons an amber light orb overhead\nthat fires high-speed lightning bolts at enemies", new Color(232, 205, 119), -32f, 3374, 3375, 3376);
        Register(map, "[Crimson Set]\nChallenge Mode Bonus: On critical hits, drains health from each\nnearby enemy (-1 heal per extra enemy), 5s cooldown", new Color(209, 46, 93), -24f, 792, 793, 794);
        Register(map, "[Shadow Set]\nChallenge Mode Bonus: On critical hits, spawns Tiny Eater projectiles\naround you to attack nearby enemies, 1s cooldown", new Color(95, 91, 207), -24f, 100, 101, 102, 956, 957, 958);
        Register(map, "[Meteor Set]\nChallenge Mode Bonus: Restores some mana on critical hits and\nperiodically calls down high-damage falling stars on enemies", new Color(128, 15, 12), -24f, 123, 124, 125);
        Register(map, "[Jungle Set]\nChallenge Mode Bonus: Periodically spawns damaging spores around the player", new Color(101, 151, 8), -16f, 228, 229, 230, 960, 961, 962);
        Register(map, "[Necro Set]\nChallenge Mode Bonus: Scatters bones when taking damage;\noccasionally fires Bone Arrows when attacking", new Color(113, 113, 36), -24f, 151, 152, 153, 959);
        Register(map, "[Bee Set]\nChallenge Mode Bonus: Grants permanent Honey buff; continuously scatters\nhoney pots that heal players on contact and grant 15s Honey buff;\nself-healing is slightly lower than healing teammates", new Color(232, 229, 74), -32f, 2361, 2362, 2363);
        Register(map, "[Obsidian Set]\nChallenge Mode Bonus: Thief's Blessing attempts to roll loot drops twice\n(only works on non-boss and non-high-HP enemies)", new Color(90, 83, 160), -24f, 3266, 3267, 3268);
        Register(map, "[Molten Set]\nChallenge Mode Bonus: Lava immunity and permanent Inferno buff", new Color(255, 27, 0), -16f, 231, 232, 233);
        Register(map, "[Spider Set]\nChallenge Mode Bonus: Attacks inflict Poisoned and Acid Venom;\npress 'Up' to throw a venom flask that explodes on hitting enemies", new Color(184, 79, 29), -32f, 2370, 2371, 2372);
        Register(map, "[Crystal Assassin Set]\nChallenge Mode Bonus: Releases crystal shards when enemies are nearby;\nreleases stronger shards when hit", new Color(221, 83, 146), -24f, 4982, 4983, 4984);
        Register(map, "[Forbidden Set]\nChallenge Mode Bonus: Releases homing spirit flames to attack\nnearby enemies", new Color(222, 171, 26), -24f, 3776, 3777, 3778);
        Register(map, "[Frost Set]\nChallenge Mode Bonus: It starts snowing around you", new Color(31, 193, 229), -16f, 684, 685, 686);
        Register(map, "[Hallowed Set]\nChallenge Mode Bonus: Summons Light and Dark sword beams on hit;\ntype '/cf' to switch beam type", new Color(179, 179, 203), -16f, 551, 552, 553, 558, 559, 4873, 4896, 4897, 4898, 4899, 4900, 4901);
        Register(map, "[Chlorophyte Set]\nChallenge Mode Bonus: Fires imprecise Chlorophyte Crystal Arrows;\nPower of the Jungle increases your Max HP", new Color(103, 209, 0), -24f, 1001, 1002, 1003, 1004, 1005, 5524);
        Register(map, "[Turtle Set]\nChallenge Mode Bonus: Increases Max HP by 60 and automatically\nreleases explosive shards nearby", new Color(169, 104, 69), -24f, 1316, 1317, 1318);
        Register(map, "[Tiki Set]\nChallenge Mode Bonus: Increases Max HP by 20 and leaves spores\nalong your whip's trail", Color.Green, -24f, 1159, 1160, 1161);
        Register(map, "[Beetle Set]\nChallenge Mode Bonus: Increases Max HP by 60; part of damage taken\nheals nearby teammates and grants buffs; doubles Paladin's Hammer\ndamage when equipping Paladin's Shield or its upgrades", new Color(101, 75, 120), -32f, 2199, 2200, 2201, 2202);
        Register(map, "[Shroomite Set]\nChallenge Mode Bonus: Projectiles erratically leave mushrooms behind", new Color(47, 36, 237), -16f, 1546, 1547, 1548, 1549, 1550);
        Register(map, "[Spectre Set]\nChallenge Mode Bonus: Increases Max HP by 40 or Max Mana by 80\ndepending on headgear; summons 2 orbiting Spectre Curses to attack nearby enemies", new Color(166, 169, 218), -24f, 1503, 1504, 1505, 2189);
        Register(map, "[Spooky Set]\nChallenge Mode Bonus: Swinging a whip launches bats or\npumpkin heads", new Color(85, 75, 126), -24f, 1832, 1833, 1834);
        Register(map, "[Royal Gel]\nChallenge Mode Bonus: Causes a light rain of gel from the sky", new Color(0, 189, 238), 0f, 3090);
        Register(map, "[Brain of Confusion]\nChallenge Mode Bonus: Type '/cf' to confuse all nearby enemies", new Color(241, 108, 108), 0f, 3223);
        Register(map, "[Worm Scarf]\nChallenge Mode Bonus: Immunity to Chilled, Frostburn, Ichor, and Cursed Inferno", new Color(166, 127, 231), 0f, 3224);
        Register(map, "[Radio Thing]\nChallenge Mode Bonus: Type '/cf' to listen to the weather forecast;\nin Hardmode, can also tune into the World Prophet broadcast", new Color(167, 218, 251), 0f, 5113);
        Register(map, "[Hive Pack]\nChallenge Mode Bonus: Continuously tosses bee grenades around,\nexploding to release a bee", new Color(232, 229, 74), 0f, 3333);
        Register(map, "[Magic Quiver]\nChallenge Mode Bonus: Infinite ammo replenishment and extra buffs", new Color(232, 229, 74), 0f, 1321, 4002, 4006);
        Register(map, "[Volatile Gelatin]\nChallenge Mode Bonus: Hitting enemies has a chance to drop\nCrystal Shards, Pearlstone, Gel, etc.", new Color(232, 229, 74), 0f, 4987);
        return map;
    }

    private static void Register(Dictionary<short, TipEntry> map, string text, Color color, float yOffset, params short[] itemIds)
    {
        var entry = new TipEntry(text, color, yOffset);
        foreach (short id in itemIds)
        {
            map[id] = entry;
        }
    }
}
