using Boulder.Sdk.Commands;

namespace Boulder.Plugin.RandomFishingLoot;

internal static class FishingCommandHandler
{
    public const string AdminPermission = "fishrand.admin";

    public static async ValueTask ExecuteAsync(
        CommandContext ctx,
        Func<LoadedFishingState> getState,
        string configPath,
        Func<CancellationToken, ValueTask<(bool Success, string Message)>> reloadAsync)
    {
        if (ctx.Args.Count == 0)
        {
            ShowStatus(ctx, getState(), configPath);
            return;
        }

        switch (ctx.Args[0].ToLowerInvariant())
        {
            case "reload":
            case "r":
                await HandleReloadAsync(ctx, reloadAsync).ConfigureAwait(false);
                break;

            case "sample":
            case "preview":
                ShowSample(ctx, getState());
                break;

            case "stages":
                ShowStages(ctx, getState());
                break;

            case "stage":
                ShowStageDetails(ctx, getState());
                break;

            default:
                ctx.ReplyInfo("Usage: /fishrand [sample [count]|stages|stage <stageId>|reload]");
                break;
        }
    }

    private static async ValueTask HandleReloadAsync(
        CommandContext ctx,
        Func<CancellationToken, ValueTask<(bool Success, string Message)>> reloadAsync)
    {
        if (!ctx.Sender.HasPermission(AdminPermission))
        {
            ctx.ReplyError("You do not have permission to reload the RandomFishingLoot config.");
            return;
        }

        (bool success, string message) = await reloadAsync(ctx.CancellationToken).ConfigureAwait(false);
        if (success)
        {
            ctx.ReplySuccess(message);
        }
        else
        {
            ctx.ReplyError($"Failed to reload RandomFishingLoot config: {message}");
        }
    }

    private static void ShowStatus(CommandContext ctx, LoadedFishingState state, string configPath)
    {
        FishingLootConfig config = state.Config;
        string status = config.Enabled ? "Enabled" : "Disabled";

        if (config.IsRandomNpcMode())
        {
            ctx.ReplyInfo($"RandomFishingLoot: {status}; Mode: Random NPCs; Active NPC pool: {state.NpcPool.Count}.");
        }
        else
        {
            FishingLootStage? activeStage = FishingProgressionEvaluator.ResolveActiveStage(config);
            LootPool pool = FishingProgressionEvaluator.BuildCurrentPool(config);
            string stageText = activeStage is null ? "None" : $"{activeStage.Name} ({activeStage.Id})";
            ctx.ReplyInfo($"RandomFishingLoot: {status}; Mode: Progression Items; Current stage: {stageText}; Current candidates: {pool.Count}.");
        }

        ctx.ReplyInfo(state.LoadSummary);
        ctx.ReplyInfo($"Config file: {configPath}");
    }

    private static void ShowSample(CommandContext ctx, LoadedFishingState state)
    {
        int count = 8;
        if (ctx.Args.Count >= 2 && int.TryParse(ctx.Args[1], out int parsed))
        {
            count = parsed;
        }

        count = Math.Clamp(count, 1, 20);
        if (state.Config.IsRandomNpcMode())
        {
            ShowNpcSample(ctx, state.NpcPool, count);
            return;
        }

        ShowItemSample(ctx, state.Config, count);
    }

    private static void ShowNpcSample(CommandContext ctx, NpcPool npcPool, int count)
    {
        if (npcPool.Count == 0)
        {
            ctx.ReplyError("There are currently no available random NPCs.");
            return;
        }

        List<string> npcs = CollectSamples(count, npcPool.Next, choice => choice.DisplayName);
        ctx.ReplyInfo($"Random NPC preview ({npcs.Count}): {string.Join(", ", npcs)}");
    }

    private static void ShowItemSample(CommandContext ctx, FishingLootConfig config, int count)
    {
        LootPool pool = FishingProgressionEvaluator.BuildCurrentPool(config);
        FishingLootStage? activeStage = FishingProgressionEvaluator.ResolveActiveStage(config);
        if (pool.Count == 0)
        {
            ctx.ReplyError("There are no available fishing loot candidates for the current stage.");
            return;
        }

        List<string> items = CollectSamples(
            count,
            pool.Next,
            choice => $"{choice.DisplayName} x{choice.MinStack}-{choice.MaxStack}");

        string stageText = activeStage?.Name ?? "None";
        ctx.ReplyInfo($"Stage [{stageText}] random preview ({items.Count}): {string.Join(", ", items)}");
    }

    private static List<string> CollectSamples<T>(int count, Func<T?> next, Func<T, string> format)
        where T : class
    {
        List<string> results = new(count);
        for (int i = 0; i < count; i++)
        {
            T? choice = next();
            if (choice is null)
            {
                break;
            }

            results.Add(format(choice));
        }

        return results;
    }

    private static void ShowStages(CommandContext ctx, LoadedFishingState state)
    {
        if (state.Config.IsRandomNpcMode())
        {
            ctx.ReplyInfo($"Currently in Random NPCs mode: {state.NpcPool.Count} catchable NPCs.");
            return;
        }

        FishingLootStage? activeStage = FishingProgressionEvaluator.ResolveActiveStage(state.Config);
        ctx.ReplyInfo("Stage loot tables:");
        foreach (FishingLootStage stage in state.Config.Stages)
        {
            string stageState = stage == activeStage
                ? "Active"
                : FishingProgressionEvaluator.IsStageUnlocked(stage)
                    ? "Passed"
                    : "Locked";

            ctx.ReplyInfo($"[{stageState}] {stage.Name} ({stage.Id}) - {stage.Items.Count} items - {stage.Description}");
        }

        ctx.ReplyInfo("Use /fishrand stage <stageId> to view the items in a specific stage.");
    }

    private static void ShowStageDetails(CommandContext ctx, LoadedFishingState state)
    {
        if (ctx.Args.Count < 2)
        {
            ctx.ReplyInfo("Usage: /fishrand stage <stageId>");
            return;
        }

        string requested = ctx.Args[1].Trim();
        FishingLootStage? stage = state.Config.Stages.FirstOrDefault(item =>
            item.Id.Equals(requested, StringComparison.OrdinalIgnoreCase));
        if (stage is null)
        {
            ctx.ReplyError($"Stage not found: {requested}");
            return;
        }

        FishingLootStage? activeStage = FishingProgressionEvaluator.ResolveActiveStage(state.Config);
        string stageState = stage == activeStage
            ? "Active"
            : FishingProgressionEvaluator.IsStageUnlocked(stage)
                ? "Unlocked"
                : "Locked";

        ctx.ReplyInfo($"[{stageState}] {stage.Name} ({stage.Id}): {stage.Description}");
        foreach (LootEntry entry in stage.Items)
        {
            string range = entry.MinStack == entry.MaxStack
                ? entry.MinStack.ToString()
                : $"{entry.MinStack}-{entry.MaxStack}";
            ctx.ReplyInfo($"{entry.Name} x{range}, weight {entry.Weight}");
        }
    }
}
