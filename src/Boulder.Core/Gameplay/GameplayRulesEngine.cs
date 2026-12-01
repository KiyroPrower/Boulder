using Boulder.Sdk;
using Boulder.Sdk.Diagnostics;
using Boulder.Sdk.Gameplay;
using Microsoft.Extensions.Logging;

namespace Boulder.Core.Gameplay;

/// <summary>
/// Owner-scoped aggregation of gameplay rule providers. Providers run in ascending <c>Priority</c> order
/// (lower first, ties by registration order). A throwing provider is isolated, logged, and skipped.
/// All providers owned by a plugin are removed on unload via <see cref="IOwnerResourceCleaner"/>.
/// </summary>
public sealed class GameplayRulesEngine : IGameplayRulesEngine, IOwnerResourceCleaner
{
    private sealed record Entry<T>(string OwnerId, T Provider, int Priority, long Seq);

    private readonly ILogger<GameplayRulesEngine> _logger;
    private readonly object _sync = new();
    private long _seq;

    private volatile Entry<ICombatRuleProvider>[] _combat = [];
    private volatile Entry<INpcAiProvider>[] _ai = [];
    private volatile Entry<ILootRuleProvider>[] _loot = [];
    private volatile Entry<ISpawnRuleProvider>[] _spawn = [];
    private volatile Entry<IWorldInteractionRuleProvider>[] _world = [];
    private volatile Entry<IPlayerPhysicsRuleProvider>[] _physics = [];
    private volatile Entry<IRecipeRuleProvider>[] _recipe = [];

    public GameplayRulesEngine(ILogger<GameplayRulesEngine> logger) => _logger = logger;

    public string ResourceName => "gameplay rule provider(s)";
    public event Action? RulesChanged;

    public bool HasCombatRules => _combat.Length > 0;
    public bool HasNpcAiProviders => _ai.Length > 0;
    public bool HasLootRules => _loot.Length > 0;
    public bool HasSpawnRules => _spawn.Length > 0;
    public bool HasWorldInteractionRules => _world.Length > 0;
    public bool HasPlayerPhysicsRules => _physics.Length > 0;
    public bool HasRecipeRules => _recipe.Length > 0;

    public void RegisterCombatRule(string ownerId, ICombatRuleProvider provider) =>
        Add(ref _combat, ownerId, provider, provider.Priority);

    public void RegisterNpcAiProvider(string ownerId, INpcAiProvider provider, bool replaceExistingForSameTargets = false)
    {
        if (replaceExistingForSameTargets)
        {
            Entry<INpcAiProvider>[] old = _ai;
            if (old.Length > 0)
            {
                _logger.LogWarning(
                    "Plugin '{Owner}' explicitly replaced {Count} existing NPC AI provider(s) (owners: {Owners}).",
                    ownerId, old.Length, string.Join(", ", old.Select(e => e.OwnerId).Distinct()));
                lock (_sync)
                {
                    _ai = [];
                }
            }
        }

        Add(ref _ai, ownerId, provider, provider.Priority);
    }

    public void RegisterLootRule(string ownerId, ILootRuleProvider provider) =>
        Add(ref _loot, ownerId, provider, provider.Priority);

    public void RegisterSpawnRule(string ownerId, ISpawnRuleProvider provider) =>
        Add(ref _spawn, ownerId, provider, provider.Priority);

    public void RegisterWorldInteractionRule(string ownerId, IWorldInteractionRuleProvider provider) =>
        Add(ref _world, ownerId, provider, provider.Priority);

    public void RegisterPlayerPhysicsRule(string ownerId, IPlayerPhysicsRuleProvider provider) =>
        Add(ref _physics, ownerId, provider, provider.Priority);

    public void RegisterRecipeRule(string ownerId, IRecipeRuleProvider provider) =>
        Add(ref _recipe, ownerId, provider, provider.Priority);

    public void EvaluateCombat(CombatDamageContext context) =>
        Run(_combat, e => e.EvaluateDamage(context), "combat");

    public bool EvaluateNpcAi(NpcAiContext context)
    {
        foreach (Entry<INpcAiProvider> e in _ai)
        {
            try
            {
                if (!e.Provider.AppliesTo(context.NpcType, context.AiStyle))
                {
                    continue;
                }

                e.Provider.UpdateAi(context);
            }
            catch (Exception ex)
            {
                Isolated(e.OwnerId, "npc-ai", ex);
            }
        }

        return context.SkipVanillaAi;
    }

    public void EvaluateLoot(LootRuleContext context) =>
        Run(_loot, e => e.EvaluateLoot(context), "loot");

    public void EvaluateSpawn(SpawnRuleContext context) =>
        Run(_spawn, e => e.EvaluateSpawn(context), "spawn");

    public void EvaluateWorldInteraction(WorldInteractionRuleContext context) =>
        Run(_world, e => e.EvaluateInteraction(context), "world-interaction");

    public void EvaluatePlayerPhysics(PlayerPhysicsContext context) =>
        Run(_physics, e => e.EvaluatePhysics(context), "physics");

    public bool EvaluateRecipe(IBoulderPlayer? player, int recipeIndex, int resultItemType, out string? denyReason)
    {
        denyReason = null;
        foreach (Entry<IRecipeRuleProvider> e in _recipe)
        {
            try
            {
                if (!e.Provider.CanCraft(player, recipeIndex, resultItemType, out string? reason))
                {
                    denyReason = reason ?? $"Denied by '{e.OwnerId}'.";
                    return false;
                }
            }
            catch (Exception ex)
            {
                Isolated(e.OwnerId, "recipe", ex);
            }
        }

        return true;
    }

    public int CleanupOwner(string ownerId)
    {
        int removed = 0;
        lock (_sync)
        {
            removed += Remove(ref _combat, ownerId);
            removed += Remove(ref _ai, ownerId);
            removed += Remove(ref _loot, ownerId);
            removed += Remove(ref _spawn, ownerId);
            removed += Remove(ref _world, ownerId);
            removed += Remove(ref _physics, ownerId);
            removed += Remove(ref _recipe, ownerId);
        }

        if (removed > 0)
        {
            RaiseChanged();
        }

        return removed;
    }

    private void Add<T>(ref Entry<T>[] store, string ownerId, T provider, int priority)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(provider);
        lock (_sync)
        {
            var next = new List<Entry<T>>(store) { new(ownerId, provider, priority, ++_seq) };
            next.Sort((a, b) =>
            {
                int c = a.Priority.CompareTo(b.Priority);
                return c != 0 ? c : a.Seq.CompareTo(b.Seq);
            });
            store = next.ToArray();
        }

        RaiseChanged();
    }

    private static int Remove<T>(ref Entry<T>[] store, string ownerId)
    {
        Entry<T>[] cur = store;
        Entry<T>[] keep = cur.Where(e => !string.Equals(e.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (keep.Length != cur.Length)
        {
            store = keep;
        }

        return cur.Length - keep.Length;
    }

    private void Run<T>(Entry<T>[] list, Action<T> call, string kind)
    {
        foreach (Entry<T> e in list)
        {
            try
            {
                call(e.Provider);
            }
            catch (Exception ex)
            {
                Isolated(e.OwnerId, kind, ex);
            }
        }
    }

    private void Isolated(string owner, string kind, Exception ex) =>
        _logger.LogError(ex, "Isolated exception in {Kind} rule provider owned by '{Owner}'.", kind, owner);

    private void RaiseChanged()
    {
        try
        {
            RulesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "RulesChanged observer threw.");
        }
    }
}
