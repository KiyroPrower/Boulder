namespace Boulder.Sdk.Events;

/// <summary>Fired when a new world item entity is created (Item.NewItem).</summary>
public sealed class ItemCreateEvent : CancellableBoulderEvent
{
    private int _itemType;
    private int _stack;
    private int _prefix;

    public ItemCreateEvent(int itemType, int stack, int prefix, float x, float y)
    {
        _itemType = itemType;
        _stack = stack;
        _prefix = prefix;
        X = x;
        Y = y;
    }

    public int ItemType { get => _itemType; set => SetMutated(ref _itemType, value, nameof(ItemType)); }
    public int Stack { get => _stack; set => SetMutated(ref _stack, value, nameof(Stack)); }
    public int Prefix { get => _prefix; set => SetMutated(ref _prefix, value, nameof(Prefix)); }
    public float X { get; }
    public float Y { get; }
}

/// <summary>Fired when an item is used by a player.</summary>
public sealed class ItemUseEvent : CancellableBoulderEvent
{
    public ItemUseEvent(IBoulderPlayer player, int itemType, int stack, byte prefix)
    {
        Player = player;
        ItemType = itemType;
        Stack = stack;
        Prefix = prefix;
    }

    public IBoulderPlayer Player { get; }
    public int ItemType { get; }
    public int Stack { get; }
    public byte Prefix { get; }
}

/// <summary>Fired when a consumable item stack decreases due to use/consumption.</summary>
public sealed class ItemConsumeEvent : CancellableBoulderEvent
{
    public ItemConsumeEvent(IBoulderPlayer player, short slot, int itemType, int previousStack, int newStack)
    {
        Player = player;
        Slot = slot;
        ItemType = itemType;
        PreviousStack = previousStack;
        NewStack = newStack;
    }

    public IBoulderPlayer Player { get; }
    public short Slot { get; }
    public int ItemType { get; }
    public int PreviousStack { get; }
    public int NewStack { get; }
}

/// <summary>Fired when an item is dropped in the world (Packet 21/90 ItemDrop or server spawn).</summary>
public sealed class ItemDropEvent : CancellableBoulderEvent
{
    private int _itemType;
    private int _stack;
    private byte _prefix;

    public ItemDropEvent(int worldItemIndex, int itemType, int stack, byte prefix, float x, float y, IBoulderPlayer? droppedBy = null)
    {
        WorldItemIndex = worldItemIndex;
        _itemType = itemType;
        _stack = stack;
        _prefix = prefix;
        X = x;
        Y = y;
        DroppedBy = droppedBy;
    }

    public int WorldItemIndex { get; }
    public int ItemType { get => _itemType; set => SetMutated(ref _itemType, value, nameof(ItemType)); }
    public int Stack { get => _stack; set => SetMutated(ref _stack, value, nameof(Stack)); }
    public byte Prefix { get => _prefix; set => SetMutated(ref _prefix, value, nameof(Prefix)); }
    public float X { get; }
    public float Y { get; }
    public IBoulderPlayer? DroppedBy { get; }
}

/// <summary>Notification: a player took a world item. Not cancellable (see <see cref="PlayerItemPickupEvent"/>).</summary>
public sealed class ItemPickupEvent : BoulderEvent
{
    public ItemPickupEvent(IBoulderPlayer player, int worldItemIndex, int itemType, int stack)
    {
        Player = player;
        WorldItemIndex = worldItemIndex;
        ItemType = itemType;
        Stack = stack;
    }

    public IBoulderPlayer Player { get; }
    public int WorldItemIndex { get; }
    public int ItemType { get; }
    public int Stack { get; }
}

/// <summary>Fired when a world item is transformed (e.g., Shimmer decraft/transmutation, Packet 145/146).</summary>
public sealed class ItemTransformEvent : CancellableBoulderEvent
{
    private int _newItemType;

    public ItemTransformEvent(int worldItemIndex, int previousItemType, int newItemType, string reason)
    {
        WorldItemIndex = worldItemIndex;
        PreviousItemType = previousItemType;
        _newItemType = newItemType;
        Reason = reason;
    }

    public int WorldItemIndex { get; }
    public int PreviousItemType { get; }
    public int NewItemType { get => _newItemType; set => SetMutated(ref _newItemType, value, nameof(NewItemType)); }
    public string Reason { get; }
}

/// <summary>Never raised: a vanilla client crafts locally and the server only sees inventory slots change.</summary>
[Obsolete("ItemCraftEvent is never raised: vanilla crafting is not observable by a server. Watch PlayerInventoryUpdateEvent instead.", true)]
public sealed class ItemCraftEvent : CancellableBoulderEvent
{
    private int _resultStack;

    public ItemCraftEvent(IBoulderPlayer? player, int recipeIndex, int resultItemType, int resultStack)
    {
        Player = player;
        RecipeIndex = recipeIndex;
        ResultItemType = resultItemType;
        _resultStack = resultStack;
    }

    public IBoulderPlayer? Player { get; }
    public int RecipeIndex { get; }
    public int ResultItemType { get; }
    public int ResultStack { get => _resultStack; set => SetMutated(ref _resultStack, value, nameof(ResultStack)); }
}

/// <summary>Fired when an item's prefix/reforge changes (Item.Prefix / Packet 5 prefix change).</summary>
public sealed class ItemPrefixChangeEvent : CancellableBoulderEvent
{
    private byte _newPrefix;

    public ItemPrefixChangeEvent(IBoulderPlayer? player, int itemType, byte previousPrefix, byte newPrefix)
    {
        Player = player;
        ItemType = itemType;
        PreviousPrefix = previousPrefix;
        _newPrefix = newPrefix;
    }

    public IBoulderPlayer? Player { get; }
    public int ItemType { get; }
    public byte PreviousPrefix { get; }
    public byte NewPrefix { get => _newPrefix; set => SetMutated(ref _newPrefix, value, nameof(NewPrefix)); }
}
