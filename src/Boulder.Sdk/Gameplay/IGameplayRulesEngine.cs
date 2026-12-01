namespace Boulder.Sdk.Gameplay;

/// <summary>Mutable combat calculation context passed to <see cref="ICombatRuleProvider"/> implementations.</summary>
public sealed class CombatDamageContext
{
    public CombatDamageContext(
        string combatKind,
        int baseDamage,
        int targetDefense,
        bool isCritical,
        float knockBack,
        IBoulderPlayer? attackerPlayer = null,
        IBoulderPlayer? victimPlayer = null,
        int npcIndex = -1,
        int npcType = 0)
    {
        CombatKind = combatKind;
        BaseDamage = baseDamage;
        FinalDamage = baseDamage;
        TargetDefense = targetDefense;
        IsCritical = isCritical;
        KnockBack = knockBack;
        AttackerPlayer = attackerPlayer;
        VictimPlayer = victimPlayer;
        NpcIndex = npcIndex;
        NpcType = npcType;
    }

    public string CombatKind { get; }
    public int BaseDamage { get; }
    public int TargetDefense { get; set; }
    public int FinalDamage { get; set; }
    public double DamageMultiplier { get; set; } = 1.0;
    public int FlatDamageBonus { get; set; }
    public bool IsCritical { get; set; }
    public float KnockBack { get; set; }
    public bool IsCancelled { get; set; }
    public string? CancelReason { get; set; }
    public IBoulderPlayer? AttackerPlayer { get; }
    public IBoulderPlayer? VictimPlayer { get; }
    public int NpcIndex { get; }
    public int NpcType { get; }

    /// <summary>Computes the effective non-negative damage after multiplier and flat bonus.</summary>
    public int ComputeEffectiveDamage() =>
        IsCancelled ? 0 : Math.Max(0, (int)Math.Round(FinalDamage * DamageMultiplier) + FlatDamageBonus);
}

/// <summary>Context supplied to <see cref="INpcAiProvider"/> implementations on an NPC AI tick.</summary>
public sealed class NpcAiContext
{
    public NpcAiContext(
        int npcIndex,
        int npcType,
        int aiStyle,
        float x,
        float y,
        float velocityX,
        float velocityY,
        int targetPlayerIndex,
        int life,
        int lifeMax)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        AiStyle = aiStyle;
        X = x;
        Y = y;
        VelocityX = velocityX;
        VelocityY = velocityY;
        TargetPlayerIndex = targetPlayerIndex;
        Life = life;
        LifeMax = lifeMax;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public int AiStyle { get; }
    public float X { get; set; }
    public float Y { get; set; }
    public float VelocityX { get; set; }
    public float VelocityY { get; set; }
    public int TargetPlayerIndex { get; set; }
    public int Life { get; }
    public int LifeMax { get; }

    /// <summary>Set true to skip vanilla Terraria AI after this provider runs.</summary>
    public bool SkipVanillaAi { get; set; }

    /// <summary>Set true if velocity or target fields were changed and should be written back to the engine NPC.</summary>
    public bool ApplyMutations { get; set; }
}

/// <summary>Context supplied to <see cref="ILootRuleProvider"/> when an NPC rolls loot.</summary>
public sealed class LootRuleContext
{
    public LootRuleContext(int npcIndex, int npcType, int itemType, int stack, int prefix, float x, float y)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        ItemType = itemType;
        Stack = stack;
        Prefix = prefix;
        X = x;
        Y = y;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public int ItemType { get; set; }
    public int Stack { get; set; }
    public int Prefix { get; set; }
    public float X { get; }
    public float Y { get; }
    public bool IsCancelled { get; set; }
    public List<(int ItemType, int Stack, int Prefix)> BonusDrops { get; } = new();
}

/// <summary>Context supplied to <see cref="ISpawnRuleProvider"/> when evaluating an NPC spawn.</summary>
public sealed class SpawnRuleContext
{
    public SpawnRuleContext(int npcType, int x, int y, int targetPlayerIndex)
    {
        NpcType = npcType;
        X = x;
        Y = y;
        TargetPlayerIndex = targetPlayerIndex;
    }

    public int NpcType { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int TargetPlayerIndex { get; }
    public bool IsDenied { get; set; }
    public string? DenyReason { get; set; }
}

/// <summary>Context supplied to <see cref="IWorldInteractionRuleProvider"/> for mining, building, PvP, and progression rules.</summary>
public sealed class WorldInteractionRuleContext
{
    public WorldInteractionRuleContext(
        string ruleKind,
        IBoulderPlayer? player,
        int tileX = -1,
        int tileY = -1,
        int subjectId = 0,
        bool isHardmode = false)
    {
        RuleKind = ruleKind;
        Player = player;
        TileX = tileX;
        TileY = tileY;
        SubjectId = subjectId;
        IsHardmode = isHardmode;
    }

    /// <summary>Rule category: <c>"mine"</c>, <c>"build"</c>, <c>"pvp"</c>, <c>"progression"</c>, or <c>"craft"</c>.</summary>
    public string RuleKind { get; }
    public IBoulderPlayer? Player { get; }
    public int TileX { get; }
    public int TileY { get; }
    public int SubjectId { get; }
    public bool IsHardmode { get; }
    public bool IsDenied { get; set; }
    public string? DenyMessage { get; set; }
}

/// <summary>Context for modifying player movement speed and gravity rules.</summary>
public sealed class PlayerPhysicsContext
{
    public PlayerPhysicsContext(IBoulderPlayer player, float speedMultiplier = 1f, float gravityMultiplier = 1f)
    {
        Player = player;
        SpeedMultiplier = speedMultiplier;
        GravityMultiplier = gravityMultiplier;
    }

    public IBoulderPlayer Player { get; }
    public float SpeedMultiplier { get; set; }
    public float GravityMultiplier { get; set; }
}

/// <summary>Provider allowing plugins to customize combat damage formulas without IL hooks.</summary>
public interface ICombatRuleProvider
{
    int Priority => 0;
    void EvaluateDamage(CombatDamageContext context);
}

/// <summary>Provider allowing plugins to augment or replace Terraria NPC AI cleanly.</summary>
public interface INpcAiProvider
{
    int Priority => 0;
    bool AppliesTo(int npcType, int aiStyle);
    void UpdateAi(NpcAiContext context);
}

/// <summary>Provider allowing plugins to modify, cancel, or append bonus NPC loot drops.</summary>
public interface ILootRuleProvider
{
    int Priority => 0;
    void EvaluateLoot(LootRuleContext context);
}

/// <summary>Provider allowing plugins to filter or redirect NPC spawns.</summary>
public interface ISpawnRuleProvider
{
    int Priority => 0;
    void EvaluateSpawn(SpawnRuleContext context);
}

/// <summary>Provider allowing plugins to enforce custom mining, building, PvP, crafting, and progression rules.</summary>
public interface IWorldInteractionRuleProvider
{
    int Priority => 0;
    void EvaluateInteraction(WorldInteractionRuleContext context);
}

/// <summary>Provider allowing plugins to adjust player speed and gravity modifiers.</summary>
public interface IPlayerPhysicsRuleProvider
{
    int Priority => 0;
    void EvaluatePhysics(PlayerPhysicsContext context);
}

/// <summary>Provider allowing plugins to inspect or customize crafting recipe eligibility.</summary>
public interface IRecipeRuleProvider
{
    int Priority => 0;
    bool CanCraft(IBoulderPlayer? player, int recipeIndex, int resultItemType, out string? denyReason);
}

/// <summary>
/// Central high-level gameplay modding engine aggregating owner-scoped rule providers with
/// deterministic priority ordering and automatic cleanup on plugin unload.
/// </summary>
public interface IGameplayRulesEngine
{
    bool HasCombatRules { get; }
    bool HasNpcAiProviders { get; }
    bool HasLootRules { get; }
    bool HasSpawnRules { get; }
    bool HasWorldInteractionRules { get; }
    bool HasPlayerPhysicsRules { get; }
    bool HasRecipeRules { get; }

    event Action? RulesChanged;

    void RegisterCombatRule(string ownerId, ICombatRuleProvider provider);
    void RegisterNpcAiProvider(string ownerId, INpcAiProvider provider, bool replaceExistingForSameTargets = false);
    void RegisterLootRule(string ownerId, ILootRuleProvider provider);
    void RegisterSpawnRule(string ownerId, ISpawnRuleProvider provider);
    void RegisterWorldInteractionRule(string ownerId, IWorldInteractionRuleProvider provider);
    void RegisterPlayerPhysicsRule(string ownerId, IPlayerPhysicsRuleProvider provider);
    void RegisterRecipeRule(string ownerId, IRecipeRuleProvider provider);

    void EvaluateCombat(CombatDamageContext context);
    bool EvaluateNpcAi(NpcAiContext context);
    void EvaluateLoot(LootRuleContext context);
    void EvaluateSpawn(SpawnRuleContext context);
    void EvaluateWorldInteraction(WorldInteractionRuleContext context);
    void EvaluatePlayerPhysics(PlayerPhysicsContext context);
    bool EvaluateRecipe(IBoulderPlayer? player, int recipeIndex, int resultItemType, out string? denyReason);
}
