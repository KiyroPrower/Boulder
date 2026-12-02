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

    /// <summary>
    /// Encapsulates a lock-free readable snapshot array with volatile publication so mutations never pass
    /// a <c>volatile</c> field by <c>ref</c> (preserving full acquire/release memory semantics with zero CS0420).
    /// </summary>
    private sealed class RuleChannel<T>
    {
        private volatile Entry<T>[] _entries = [];

        public Entry<T>[] Snapshot => _entries;
        public bool HasAny => _entries.Length > 0;

        public void AddLocked(string ownerId, T provider, int priority, long seq)
        {
            var next = new List<Entry<T>>(_entries) { new(ownerId, provider, priority, seq) };
            next.Sort((a, b) =>
            {
                int c = a.Priority.CompareTo(b.Priority);
                return c != 0 ? c : a.Seq.CompareTo(b.Seq);
            });
            _entries = next.ToArray();
        }

        public int RemoveLocked(string ownerId)
        {
            Entry<T>[] cur = _entries;
            Entry<T>[] keep = cur.Where(e => !string.Equals(e.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (keep.Length != cur.Length)
            {
                _entries = keep;
            }

            return cur.Length - keep.Length;
        }

        public void ClearLocked() => _entries = [];
    }

    private readonly ILogger<GameplayRulesEngine> _logger;
    private readonly object _sync = new();
    private long _seq;

    private readonly RuleChannel<ICombatRuleProvider> _combat = new();
    private readonly RuleChannel<INpcAiProvider> _ai = new();
    private readonly RuleChannel<ILootRuleProvider> _loot = new();
    private readonly RuleChannel<ISpawnRuleProvider> _spawn = new();
    private readonly RuleChannel<IWorldInteractionRuleProvider> _world = new();
    private readonly RuleChannel<IPlayerPhysicsRuleProvider> _physics = new();
    private readonly RuleChannel<IRecipeRuleProvider> _recipe = new();

    public GameplayRulesEngine(ILogger<GameplayRulesEngine> logger) => _logger = logger;

    public string ResourceName => "gameplay rule provider(s)";
    public event Action? RulesChanged;

    public bool HasCombatRules => _combat.HasAny;
    public bool HasNpcAiProviders => _ai.HasAny;
    public bool HasLootRules => _loot.HasAny;
    public bool HasSpawnRules => _spawn.HasAny;
    public bool HasWorldInteractionRules => _world.HasAny;
    public bool HasPlayerPhysicsRules => _physics.HasAny;
    public bool HasRecipeRules => _recipe.HasAny;

    public void RegisterCombatRule(string ownerId, ICombatRuleProvider provider) =>
        Add(_combat, ownerId, provider, provider.Priority);

    public void RegisterNpcAiProvider(string ownerId, INpcAiProvider provider, bool replaceExistingForSameTargets = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(provider);

        if (replaceExistingForSameTargets)
        {
            Entry<INpcAiProvider>[] replaced;
            lock (_sync)
            {
                replaced = _ai.Snapshot;
                if (replaced.Length > 0)
                {
                    _ai.ClearLocked();
                }

                _ai.AddLocked(ownerId, provider, provider.Priority, ++_seq);
            }

            if (replaced.Length > 0)
            {
                _logger.LogWarning(
                    "Plugin '{Owner}' explicitly replaced {Count} existing NPC AI provider(s) (owners: {Owners}).",
                    ownerId, replaced.Length, string.Join(", ", replaced.Select(e => e.OwnerId).Distinct()));
            }

            RaiseChanged();
            return;
        }

        Add(_ai, ownerId, provider, provider.Priority);
    }

    public void RegisterLootRule(string ownerId, ILootRuleProvider provider) =>
        Add(_loot, ownerId, provider, provider.Priority);

    public void RegisterSpawnRule(string ownerId, ISpawnRuleProvider provider) =>
        Add(_spawn, ownerId, provider, provider.Priority);

    public void RegisterWorldInteractionRule(string ownerId, IWorldInteractionRuleProvider provider) =>
        Add(_world, ownerId, provider, provider.Priority);

    public void RegisterPlayerPhysicsRule(string ownerId, IPlayerPhysicsRuleProvider provider) =>
        Add(_physics, ownerId, provider, provider.Priority);

    public void RegisterRecipeRule(string ownerId, IRecipeRuleProvider provider) =>
        Add(_recipe, ownerId, provider, provider.Priority);

    public void EvaluateCombat(CombatDamageContext context) =>
        Run(_combat.Snapshot, e => e.EvaluateDamage(context), "combat");

    public bool EvaluateNpcAi(NpcAiContext context)
    {
        foreach (Entry<INpcAiProvider> e in _ai.Snapshot)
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
        Run(_loot.Snapshot, e => e.EvaluateLoot(context), "loot");

    public void EvaluateSpawn(SpawnRuleContext context) =>
        Run(_spawn.Snapshot, e => e.EvaluateSpawn(context), "spawn");

    public void EvaluateWorldInteraction(WorldInteractionRuleContext context) =>
        Run(_world.Snapshot, e => e.EvaluateInteraction(context), "world-interaction");

    public void EvaluatePlayerPhysics(PlayerPhysicsContext context) =>
        Run(_physics.Snapshot, e => e.EvaluatePhysics(context), "physics");

    public bool EvaluateRecipe(IBoulderPlayer? player, int recipeIndex, int resultItemType, out string? denyReason)
    {
        denyReason = null;
        foreach (Entry<IRecipeRuleProvider> e in _recipe.Snapshot)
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
            removed += _combat.RemoveLocked(ownerId);
            removed += _ai.RemoveLocked(ownerId);
            removed += _loot.RemoveLocked(ownerId);
            removed += _spawn.RemoveLocked(ownerId);
            removed += _world.RemoveLocked(ownerId);
            removed += _physics.RemoveLocked(ownerId);
            removed += _recipe.RemoveLocked(ownerId);
        }

        if (removed > 0)
        {
            RaiseChanged();
        }

        return removed;
    }

    private void Add<T>(RuleChannel<T> channel, string ownerId, T provider, int priority)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(provider);
        lock (_sync)
        {
            channel.AddLocked(ownerId, provider, priority, ++_seq);
        }

        RaiseChanged();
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
