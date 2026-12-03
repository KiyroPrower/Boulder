using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.ID;

namespace Boulder.Plugin.RandomFishingLoot;

internal sealed record LoadedFishingState(
    FishingLootConfig Config,
    NpcPool NpcPool,
    string LoadSummary,
    IReadOnlyList<string> Warnings);

internal static class FishingConfigStore
{
    public const string ConfigFileName = "RandomFishingLoot.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static bool TryLoad(
        string configPath,
        bool engineReady,
        out LoadedFishingState? state,
        out string? error)
    {
        state = null;
        error = null;

        try
        {
            string? directory = Path.GetDirectoryName(configPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            FishingLootConfig rawConfig = ReadOrCreateConfig(configPath);
            List<string> warnings = new();
            FishingLootConfig normalized = NormalizeConfig(rawConfig, warnings, engineReady);
            NpcPool npcPool = NpcPoolBuilder.Build(normalized.RandomNpc, engineReady);
            string summary = AppendWarnings(BuildLoadSummary(normalized), warnings);

            state = new LoadedFishingState(normalized, npcPool, summary, warnings);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static LoadedFishingState CreateFallbackState(string configPath, bool engineReady, ILogger? logger = null)
    {
        FishingLootConfig defaultConfig = FishingLootConfig.CreateDefault();
        try
        {
            Save(configPath, defaultConfig);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "[RandomFishingLoot] Failed to write fallback config to '{ConfigPath}'.", configPath);
        }

        List<string> warnings = new();
        FishingLootConfig normalized = NormalizeConfig(defaultConfig, warnings, engineReady);
        NpcPool npcPool = NpcPoolBuilder.Build(normalized.RandomNpc, engineReady);
        return new LoadedFishingState(
            normalized,
            npcPool,
            "Fell back to the default progression fishing loot table.",
            warnings);
    }

    public static void Save(string configPath, FishingLootConfig config)
    {
        string? directory = Path.GetDirectoryName(configPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string serialized = JsonSerializer.Serialize(config, JsonOptions) + Environment.NewLine;
        File.WriteAllText(configPath, serialized);
    }

    public static string ResolveItemDisplayName(string? configured, int itemId)
    {
        string clean = configured?.Trim() ?? string.Empty;
        if (clean.Length > 0)
        {
            return clean;
        }

        if (TryGetLocalizedItemName(itemId, out string localized))
        {
            return localized;
        }

        return ItemID.Search.TryGetName(itemId, out string? searchName) && !string.IsNullOrWhiteSpace(searchName)
            ? searchName
            : $"Item #{itemId}";
    }

    private static bool TryGetLocalizedItemName(int itemId, out string name)
    {
        try
        {
            string value = Lang.GetItemNameValue(itemId);
            if (!string.IsNullOrWhiteSpace(value))
            {
                name = value;
                return true;
            }
        }
        catch (Exception)
        {
            name = string.Empty;
            return false;
        }

        name = string.Empty;
        return false;
    }

    public static int ResolveItemMaxStack(int itemId)
    {
        try
        {
            Item item = new();
            item.SetDefaults(itemId);
            return Math.Max(1, item.maxStack);
        }
        catch
        {
            return 1;
        }
    }

    private static FishingLootConfig ReadOrCreateConfig(string configPath)
    {
        if (!File.Exists(configPath))
        {
            FishingLootConfig created = FishingLootConfig.CreateDefault();
            Save(configPath, created);
            return created;
        }

        string json = File.ReadAllText(configPath);
        return JsonSerializer.Deserialize<FishingLootConfig>(json, JsonOptions)
            ?? FishingLootConfig.CreateDefault();
    }

    private static FishingLootConfig NormalizeConfig(
        FishingLootConfig config,
        List<string> warnings,
        bool engineReady)
    {
        FishingLootConfig upgraded = UpgradeLegacyConfig(config);
        HashSet<int> blocked = new((upgraded.BlockedItemIds ?? []).Where(id => id > 0));

        upgraded.Notes ??= new List<string>();
        upgraded.BlockedItemIds = blocked.OrderBy(id => id).ToList();
        upgraded.Mode = NormalizeMode(upgraded.Mode, out string? modeWarning);
        if (modeWarning is not null)
        {
            warnings.Add(modeWarning);
        }

        upgraded.RandomNpc ??= new RandomNpcConfig();
        upgraded.RandomNpc.ReplaceChancePercent = Math.Clamp(upgraded.RandomNpc.ReplaceChancePercent, 0, 100);
        upgraded.RandomNpc.BlockedNpcIds = (upgraded.RandomNpc.BlockedNpcIds ?? [])
            .Where(id => id > 0)
            .Distinct()
            .OrderBy(id => id)
            .ToList();

        upgraded.AlwaysAvailable = NormalizeEntries(upgraded.AlwaysAvailable, blocked, engineReady);
        upgraded.Stages = (upgraded.Stages ?? [])
            .Select(stage => NormalizeStage(stage, blocked, engineReady))
            .Where(stage => stage.Items.Count > 0)
            .ToList();

        if (upgraded.Stages.Count == 0)
        {
            return NormalizeDefaultFallback(blocked, engineReady);
        }

        return upgraded;
    }

    private static FishingLootConfig NormalizeDefaultFallback(HashSet<int> blocked, bool engineReady)
    {
        FishingLootConfig fallback = FishingLootConfig.CreateDefault();
        fallback.AlwaysAvailable = NormalizeEntries(fallback.AlwaysAvailable, blocked, engineReady);
        fallback.Stages = fallback.Stages
            .Select(stage => NormalizeStage(stage, blocked, engineReady))
            .Where(stage => stage.Items.Count > 0)
            .ToList();
        return fallback;
    }

    private static FishingLootConfig UpgradeLegacyConfig(FishingLootConfig config)
    {
        int stageCount = config.Stages?.Count ?? 0;
        int alwaysCount = config.AlwaysAvailable?.Count ?? 0;
        if (stageCount > 0 || alwaysCount > 0)
        {
            return config;
        }

        // Legacy format (no stages or always-available pool): rebuild default loot table while preserving user settings.
        FishingLootConfig upgraded = FishingLootConfig.CreateDefault();
        upgraded.Enabled = config.Enabled;
        upgraded.AnnounceToPlayer = config.AnnounceToPlayer;
        upgraded.AllowQuestFish = config.AllowQuestFish;
        upgraded.AllowCrates = config.AllowCrates;
        if (!string.IsNullOrWhiteSpace(config.Mode))
        {
            upgraded.Mode = config.Mode;
        }

        upgraded.BlockedItemIds = config.BlockedItemIds ?? new List<int>();
        upgraded.RandomNpc = config.RandomNpc ?? new RandomNpcConfig();
        return upgraded;
    }

    private static FishingLootStage NormalizeStage(FishingLootStage? stage, HashSet<int> blocked, bool engineReady)
    {
        FishingLootStage normalized = stage ?? new FishingLootStage();
        normalized.Id = NormalizeKey(normalized.Id, "stage");
        string trimmedName = normalized.Name?.Trim() ?? string.Empty;
        normalized.Name = trimmedName.Length == 0 ? normalized.Id : trimmedName;
        normalized.Description = normalized.Description?.Trim() ?? string.Empty;
        normalized.Unlock = NormalizeConditions(normalized.Unlock);
        normalized.Items = NormalizeEntries(normalized.Items, blocked, engineReady);
        return normalized;
    }

    private static UnlockConditions NormalizeConditions(UnlockConditions? conditions)
    {
        UnlockConditions normalized = conditions ?? new UnlockConditions();
        normalized.Defeated = NormalizeKeys(normalized.Defeated);
        normalized.NotDefeated = NormalizeKeys(normalized.NotDefeated);
        normalized.GameMode = normalized.GameMode is int gameMode ? Math.Clamp(gameMode, 0, 3) : null;
        return normalized;
    }

    private static List<LootEntry> NormalizeEntries(
        IEnumerable<LootEntry>? entries,
        HashSet<int> blocked,
        bool engineReady)
    {
        List<LootEntry> result = new();
        if (entries is null)
        {
            return result;
        }

        foreach (LootEntry entry in entries)
        {
            if (TryNormalizeEntry(entry, blocked, engineReady, out LootEntry? normalized) && normalized is not null)
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    private static bool TryNormalizeEntry(
        LootEntry? entry,
        HashSet<int> blocked,
        bool engineReady,
        out LootEntry? normalized)
    {
        normalized = null;
        if (entry is null || entry.ItemId <= 0 || blocked.Contains(entry.ItemId))
        {
            return false;
        }

        if (!TryValidateItem(entry.ItemId, entry.MinStack, entry.MaxStack, engineReady, out int maxStack))
        {
            return false;
        }

        int minStack = Math.Clamp(entry.MinStack <= 0 ? 1 : entry.MinStack, 1, maxStack);
        int maxAllowed = entry.MaxStack <= 0 ? minStack : entry.MaxStack;
        int maxStackValue = Math.Clamp(maxAllowed, minStack, maxStack);

        normalized = new LootEntry
        {
            Name = ResolveItemDisplayName(entry.Name, entry.ItemId),
            ItemId = entry.ItemId,
            Weight = Math.Max(1, entry.Weight),
            MinStack = minStack,
            MaxStack = maxStackValue,
            ResolvedMaxStack = maxStack
        };
        return true;
    }

    private static bool TryValidateItem(
        int itemId,
        int minStack,
        int maxStack,
        bool engineReady,
        out int itemMaxStack)
    {
        itemMaxStack = Math.Max(1, Math.Max(minStack, maxStack));
        if (!engineReady)
        {
            return itemId > 0 && itemId < ItemID.Count;
        }

        Item item = new();
        try
        {
            item.SetDefaults(itemId);
        }
        catch
        {
            return false;
        }

        if (item.IsAir || item.type <= 0 || IsDisallowedCombatItem(item))
        {
            return false;
        }

        itemMaxStack = Math.Max(1, item.maxStack);
        return true;
    }

    private static bool IsDisallowedCombatItem(Item item)
    {
        if (item.damage <= 0)
        {
            return false;
        }

        return item.pick <= 0 && item.axe <= 0 && item.hammer <= 0 && item.fishingPole <= 0;
    }

    private static string NormalizeKey(string? value, string fallback)
    {
        string clean = (value ?? string.Empty).Trim().ToLowerInvariant();
        return clean.Length == 0 ? fallback : clean;
    }

    private static List<string> NormalizeKeys(IEnumerable<string>? values)
    {
        if (values is null)
        {
            return new List<string>();
        }

        return values
            .Select(value => NormalizeKey(value, string.Empty))
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string NormalizeMode(string? mode, out string? warning)
    {
        string value = (mode ?? string.Empty).Trim().ToLowerInvariant();
        warning = null;

        if (value.Length == 0 || value is FishingLootConfig.ProgressionItemsMode or "items")
        {
            return FishingLootConfig.ProgressionItemsMode;
        }

        if (value is FishingLootConfig.RandomNpcsMode or "npcs" or "npc")
        {
            return FishingLootConfig.RandomNpcsMode;
        }

        warning = $"Unsupported Mode \"{mode}\" in config; falling back to progression_items (valid values: progression_items / random_npcs).";
        return FishingLootConfig.ProgressionItemsMode;
    }

    private static string BuildLoadSummary(FishingLootConfig config)
    {
        int stageItems = config.Stages.Sum(stage => stage.Items.Count);
        string mode = config.IsRandomNpcMode() ? "Random NPCs" : "Progression Items";
        string questFish = config.AllowQuestFish ? ", quest fish enabled" : ", quest fish disabled";
        string crate = config.AllowCrates ? ", crates preserved" : ", crates replaced";
        return $"RandomFishingLoot loaded: mode {mode}; {config.AlwaysAvailable.Count} always-available items, {config.Stages.Count} stages, {stageItems} stage items{questFish}{crate}.";
    }

    private static string AppendWarnings(string summary, List<string> warnings)
    {
        if (warnings.Count == 0)
        {
            return summary;
        }

        return summary + Environment.NewLine + string.Join(Environment.NewLine, warnings);
    }
}
