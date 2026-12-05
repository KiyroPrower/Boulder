using System.Text.Json.Serialization;

namespace Boulder.Core.Configuration;

public sealed class HelpSettings
{
    [JsonPropertyName("CommandsPerPage")]
    public int CommandsPerPage { get; set; } = 30;

    [JsonPropertyName("CharsPerLine")]
    public int CharsPerLine { get; set; } = 120;

    [JsonPropertyName("SortAlphabetically")]
    public bool SortAlphabetically { get; set; }

    [JsonPropertyName("DisplayShortHints")]
    public bool DisplayShortHints { get; set; } = true;

    [JsonPropertyName("ShortCommandHints")]
    public Dictionary<string, string> ShortCommandHints { get; set; } = CreateDefaultHints();

    public void Sanitize()
    {
        CommandsPerPage = Math.Clamp(CommandsPerPage, 1, 500);
        CharsPerLine = Math.Clamp(CharsPerLine, 20, 1000);
        ShortCommandHints ??= CreateDefaultHints();
    }

    public Dictionary<string, string> BuildHintLookup()
    {
        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (ShortCommandHints is null)
        {
            return lookup;
        }

        foreach ((string key, string value) in ShortCommandHints)
        {
            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
            {
                lookup[key.Trim()] = value;
            }
        }

        return lookup;
    }

    public static Dictionary<string, string> CreateDefaultHints() =>
        new(StringComparer.Ordinal)
        {
            ["user"] = "User management",
            ["login"] = "Log in",
            ["logout"] = "Log out",
            ["password"] = "Change password",
            ["register"] = "Register",
            ["accountinfo"] = "Account info",
            ["ban"] = "Ban",
            ["broadcast"] = "Broadcast",
            ["displaylogs"] = "Display logs",
            ["group"] = "Group management",
            ["itemban"] = "Item ban",
            ["projban"] = "Projectile ban",
            ["tileban"] = "Tile ban",
            ["su"] = "Temp SuperAdmin",
            ["sudo"] = "Run as SuperAdmin",
            ["userinfo"] = "Player info",
            ["region"] = "Region management",
            ["kick"] = "Kick",
            ["mute"] = "Mute",
            ["overridessc"] = "Override SSC",
            ["savessc"] = "Save SSC",
            ["uploadssc"] = "Upload SSC",
            ["tempgroup"] = "Temporary group",
            ["annoy"] = "Annoy",
            ["rocket"] = "Launch player",
            ["firework"] = "Fireworks",
            ["checkupdates"] = "Check updates",
            ["off"] = "Stop & save",
            ["off-nosave"] = "Stop without saving",
            ["reload"] = "Reload config",
            ["serverpassword"] = "Server password",
            ["version"] = "Version",
            ["whitelist"] = "Whitelist",
            ["give"] = "Give item",
            ["item"] = "Give self item",
            ["butcher"] = "Kill mobs",
            ["renamenpc"] = "Rename town NPC",
            ["maxspawns"] = "Max spawns per player",
            ["spawnboss"] = "Spawn boss",
            ["spawnmob"] = "Spawn mob",
            ["spawnrate"] = "Spawn rate",
            ["clearangler"] = "Reset Angler quest",
            ["home"] = "Go home",
            ["spawn"] = "Teleport to spawn",
            ["tp"] = "Teleport",
            ["tphere"] = "Teleport player here",
            ["tpnpc"] = "Teleport to NPC",
            ["tppos"] = "Teleport to coords",
            ["pos"] = "Show position",
            ["tpallow"] = "Teleport protection",
            ["worldmode"] = "Change world mode",
            ["antibuild"] = "Build protection",
            ["grow"] = "Grow plants",
            ["forcehalloween"] = "Force Halloween",
            ["forcexmas"] = "Force Christmas",
            ["worldevent"] = "World event",
            ["hardmode"] = "Toggle Hardmode",
            ["protectspawn"] = "Spawn protection",
            ["save"] = "Save world",
            ["setspawn"] = "Set world spawn",
            ["setdungeon"] = "Set Dungeon",
            ["settle"] = "Settle liquids",
            ["time"] = "Time",
            ["wind"] = "Wind speed",
            ["worldinfo"] = "World info",
            ["buff"] = "Buff self",
            ["clear"] = "Clear",
            ["gbuff"] = "Give buff",
            ["godmode"] = "God mode",
            ["heal"] = "Heal",
            ["kill"] = "Kill",
            ["me"] = "Action message",
            ["party"] = "Party chat",
            ["reply"] = "Reply whisper",
            ["rest"] = "REST management",
            ["slap"] = "Slap player",
            ["serverinfo"] = "Server info",
            ["warp"] = "Warp",
            ["whisper"] = "Whisper",
            ["wallow"] = "Whisper protection",
            ["dump-reference-data"] = "Generate docs",
            ["sync"] = "Sync",
            ["respawn"] = "Respawn",
            ["aliases"] = "Command aliases",
            ["help"] = "Help",
            ["motd"] = "MOTD",
            ["playing"] = "Online players",
            ["rules"] = "Rules",
            ["---Divider1---"] = "Commands from Cai's server below",
            ["rs"] = "Reset settings",
            ["ghost"] = "Ghost mode",
            ["maxplayers"] = "Max players",
            ["runas"] = "Run as user",
            ["exportcharacter"] = "Export character",
            ["whynot"] = "Permission check",
            ["setlang"] = "Set language",
            ["resetcharacte"] = "Reset character",
            ["searchitem"] = "Search item",
            ["searchchest"] = "Search chest",
            ["tpchest"] = "Teleport to chest",
            ["chestinfo"] = "Chest info",
            ["tpall"] = "Teleport to all",
            ["tpallchest"] = "Teleport to all chests",
            ["removechestitem"] = "Remove chest item",
            ["removeitem"] = "Remove player item",
            ["key"] = "Redeem key",
            ["load"] = "Hot reload plugin",
            ["statustext"] = "Toggle scoreboard",
            ["veinminer"] = "Vein miner",
            ["replen"] = "Replenish resources",
            ["replenreload"] = "Reload replenish",
            ["lookbag"] = "Inspect inventory",
            ["playermanager"] = "Player manager",
            ["vote"] = "Vote",
            ["worldmodify"] = "World edit",
            ["moonphase"] = "Moon phase",
            ["moonstyle"] = "Moon style",
            ["bossmanage"] = "Boss management",
            ["npcmanage"] = "NPC management",
            ["creativemode"] = "Creative mode",
            ["generatemap"] = "Generate map image",
            ["history"] = "Tile history",
            ["prunehist"] = "Prune tile history",
            ["reenact"] = "Redo",
            ["rollback"] = "Rollback edits",
            ["tpahere"] = "Request TP here",
            ["tpa"] = "Request TP",
            ["back"] = "Return to death spot",
            ["permabuff"] = "Perma buff",
            ["buffcheck"] = "List perma buffs",
            ["gpermabuff"] = "Give perma buff",
            ["regionbuff"] = "Region buff",
            ["globalbuff"] = "Global buff",
            ["clearbuffs"] = "Clear perma buffs",
            ["scommand"] = "Search command",
            ["sperm"] = "Search permission",
            ["sgcommand"] = "Check command groups",
            ["pluginlist"] = "Check plugin permissions",
            ["invsee"] = "Edit inventory",
            ["house"] = "Claim house",
            ["---Divider2---"] = "Common plugins",
            ["query"] = "Check currency",
            ["es"] = "Rate settings",
            ["bank"] = "Bank",
            ["level"] = "Level settings",
            ["rank"] = "Rank up",
            ["reset"] = "Reset class",
            ["skill"] = "Skills",
            ["task"] = "Quests",
            ["pco"] = "Planner",
            ["plus"] = "Upgrade weapon",
            ["clearallplayersplus"] = "Reset upgraded weapons",
            ["zhelp"] = "ZPM help",
            ["zsave"] = "Backup save",
            ["zvisa"] = "View save",
            ["zsaveauto"] = "Auto backup",
            ["zback"] = "Rollback save",
            ["zclone"] = "Clone save",
            ["zmodify"] = "Modify player",
            ["zfre"] = "Freeze player",
            ["zunfre"] = "Unfreeze player",
            ["zresetdb"] = "Delete player backup",
            ["zresetex"] = "Reset extra data",
            ["zreset"] = "Reset character",
            ["zresetallplayers"] = "Reset all characters",
            ["vi"] = "Inspect bag (sorted)",
            ["vid"] = "Inspect bag",
            ["vs"] = "Inspect status",
            ["zsort"] = "Leaderboard",
            ["zban"] = "Ban",
            ["zhide"] = "Hide combat text",
            ["zclear"] = "Clear",
            ["shop"] = "Shop",
            ["deal"] = "Trade",
            ["igen"] = "Quick build",
            ["relive"] = "Revive NPC",
            ["bossinfo"] = "Boss progress",
            ["zout"] = "Export save"
        };
}
