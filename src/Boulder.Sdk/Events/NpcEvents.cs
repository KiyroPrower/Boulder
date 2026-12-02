namespace Boulder.Sdk.Events;

/// <summary>Fired before an NPC is instantiated via NPC.NewNPC. Type and spawn position can be modified or cancelled.</summary>
public sealed class NpcSpawnAttemptEvent : CancellableBoulderEvent
{
    private int _npcType;
    private int _x;
    private int _y;

    public NpcSpawnAttemptEvent(int npcType, int x, int y, int targetPlayerIndex = 255)
    {
        _npcType = npcType;
        _x = x;
        _y = y;
        TargetPlayerIndex = targetPlayerIndex;
    }

    public int NpcType { get => _npcType; set => SetMutated(ref _npcType, value, nameof(NpcType)); }
    public int X { get => _x; set => SetMutated(ref _x, value, nameof(X)); }
    public int Y { get => _y; set => SetMutated(ref _y, value, nameof(Y)); }
    public int TargetPlayerIndex { get; }
}

/// <summary>Fired when an active NPC despawns without being killed.</summary>
public sealed class NpcDespawnEvent : BoulderEvent
{
    public NpcDespawnEvent(int npcIndex, int npcType, string name)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        Name = name;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public string Name { get; }
}

/// <summary>Fired when an NPC dies (NPC.checkDead / Hooks.NPC.Killed).</summary>
public sealed class NpcDeathEvent : BoulderEvent
{
    public NpcDeathEvent(int npcIndex, int npcType, string name, bool isBoss, float x, float y, int lastKillerPlayerIndex = -1)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        Name = name;
        IsBoss = isBoss;
        X = x;
        Y = y;
        LastKillerPlayerIndex = lastKillerPlayerIndex;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public string Name { get; }
    public bool IsBoss { get; }
    public float X { get; }
    public float Y { get; }
    public int LastKillerPlayerIndex { get; }
}

/// <summary>Fired when an NPC is struck (NPC.StrikeNPC / Packet 28 NpcStrike). Damage, knockback, and crit are modifiable.</summary>
public sealed class NpcHurtEvent : CancellableBoulderEvent
{
    private int _damage;
    private float _knockBack;
    private bool _isCritical;

    public NpcHurtEvent(
        int npcIndex,
        int npcType,
        int damage,
        float knockBack,
        int hitDirection,
        bool isCritical,
        IBoulderPlayer? attacker = null)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        _damage = damage;
        _knockBack = knockBack;
        HitDirection = hitDirection;
        _isCritical = isCritical;
        Attacker = attacker;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public int Damage { get => _damage; set => SetMutated(ref _damage, value, nameof(Damage)); }
    public float KnockBack { get => _knockBack; set => SetMutated(ref _knockBack, value, nameof(KnockBack)); }
    public int HitDirection { get; }
    public bool IsCritical { get => _isCritical; set => SetMutated(ref _isCritical, value, nameof(IsCritical)); }
    public IBoulderPlayer? Attacker { get; }
}

/// <summary>
/// Notification from <c>NPC.HealEffect</c>, which only shows the healing number: health is changed elsewhere,
/// so there is nothing to cancel or modify here.
/// </summary>
public sealed class NpcHealEvent : BoulderEvent
{
    public NpcHealEvent(int npcIndex, int npcType, int amount)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        Amount = amount;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public int Amount { get; }
}

/// <summary>
/// Fired immediately before an NPC executes its AI tick (On.Terraria.NPC.AI — lazily attached only when subscribed).
/// Cancelling skips vanilla AI so a plugin can drive custom AI directly.
/// </summary>
public sealed class NpcAiUpdateEvent : CancellableBoulderEvent
{
    public NpcAiUpdateEvent(int npcIndex, int npcType, int aiStyle, float x, float y, float velocityX, float velocityY, int targetPlayerIndex)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        AiStyle = aiStyle;
        X = x;
        Y = y;
        VelocityX = velocityX;
        VelocityY = velocityY;
        TargetPlayerIndex = targetPlayerIndex;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public int AiStyle { get; }
    public float X { get; }
    public float Y { get; }
    public float VelocityX { get; }
    public float VelocityY { get; }
    public int TargetPlayerIndex { get; }
}

/// <summary>Fired when an NPC selects or changes its player target (NPC.TargetClosest — lazily attached).</summary>
public sealed class NpcTargetChangeEvent : CancellableBoulderEvent
{
    private int _newTargetIndex;

    public NpcTargetChangeEvent(int npcIndex, int npcType, int previousTargetIndex, int newTargetIndex)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        PreviousTargetIndex = previousTargetIndex;
        _newTargetIndex = newTargetIndex;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public int PreviousTargetIndex { get; }
    public int NewTargetIndex { get => _newTargetIndex; set => SetMutated(ref _newTargetIndex, value, nameof(NewTargetIndex)); }
}

/// <summary>Fired before an NPC rolls its loot table (Hooks.NPC.DropLoot). Item type, stack, and prefix can be altered or cancelled.</summary>
public sealed class NpcLootEvent : CancellableBoulderEvent
{
    private int _itemType;
    private int _stack;
    private int _prefix;

    public NpcLootEvent(int npcIndex, int npcType, int itemType, int stack, int prefix, float x, float y)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        _itemType = itemType;
        _stack = stack;
        _prefix = prefix;
        X = x;
        Y = y;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public int ItemType { get => _itemType; set => SetMutated(ref _itemType, value, nameof(ItemType)); }
    public int Stack { get => _stack; set => SetMutated(ref _stack, value, nameof(Stack)); }
    public int Prefix { get => _prefix; set => SetMutated(ref _prefix, value, nameof(Prefix)); }
    public float X { get; }
    public float Y { get; }
}

/// <summary>Fired when an NPC drops an individual loot item or boss bag into the world.</summary>
public sealed class NpcDropEvent : CancellableBoulderEvent
{
    private int _itemType;
    private int _stack;

    public NpcDropEvent(int npcIndex, int npcType, int itemType, int stack, bool isBossBag, float x, float y)
    {
        NpcIndex = npcIndex;
        NpcType = npcType;
        _itemType = itemType;
        _stack = stack;
        IsBossBag = isBossBag;
        X = x;
        Y = y;
    }

    public int NpcIndex { get; }
    public int NpcType { get; }
    public int ItemType { get => _itemType; set => SetMutated(ref _itemType, value, nameof(ItemType)); }
    public int Stack { get => _stack; set => SetMutated(ref _stack, value, nameof(Stack)); }
    public bool IsBossBag { get; }
    public float X { get; }
    public float Y { get; }
}

/// <summary>Fired when a player talks to, catches, or releases an NPC (Packets 40, 70, 71).</summary>
public sealed class NpcInteractionEvent : CancellableBoulderEvent
{
    public NpcInteractionEvent(IBoulderPlayer player, int npcIndex, int npcType, string interactionKind)
    {
        Player = player;
        NpcIndex = npcIndex;
        NpcType = npcType;
        InteractionKind = interactionKind;
    }

    public IBoulderPlayer Player { get; }
    public int NpcIndex { get; }
    public int NpcType { get; }
    public string InteractionKind { get; }
}
