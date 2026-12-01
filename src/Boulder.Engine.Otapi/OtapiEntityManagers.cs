using Boulder.Protocol;
using Boulder.Sdk.Engine;
using Boulder.Sdk.Extensibility;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Engine.Otapi;

internal static class OtapiSnapshots
{
    public static ItemSlotSnapshot Slot(int slot, Item item) =>
        new(slot, item.type, item.Name, item.stack, (byte)item.prefix, item.rare);

    public static IReadOnlyList<ItemSlotSnapshot> Slots(params Item[]?[] arrays)
    {
        var list = new List<ItemSlotSnapshot>();
        int slot = 0;
        foreach (Item[]? array in arrays)
        {
            foreach (Item? item in array ?? Array.Empty<Item>())
            {
                if (item is { IsAir: false })
                {
                    list.Add(Slot(slot, item));
                }

                slot++;
            }
        }

        return list;
    }
}

/// <summary>Dropped world items. Reads are main-thread; mutations are marshalled.</summary>
public sealed class OtapiItemManager : IItemManager
{
    private readonly Action<Action> _run;
    private readonly Func<IExtensibilityRegistry?> _extensibility;

    public OtapiItemManager(Action<Action> runOnMainThread, Func<IExtensibilityRegistry?> extensibility)
    {
        _run = runOnMainThread;
        _extensibility = extensibility;
    }

    public IReadOnlyList<IItemEntity> GetActiveItems()
    {
        var list = new List<IItemEntity>();
        for (int i = 0; i < Main.maxItems; i++)
        {
            if (GetItem(i) is { } item)
            {
                list.Add(item);
            }
        }

        return list;
    }

    public IItemEntity? GetItem(int index) =>
        (uint)index < (uint)Main.maxItems && Main.item[index] is { IsAir: false } item ? new Entity(item, index, _run) : null;

    /// <summary>
    /// Spawns a world item after running registered <see cref="IItemProcessor"/>s.
    /// Must be called on the main thread to get a real index; returns -1 when rejected or invalid.
    /// </summary>
    public int SpawnItem(float x, float y, int itemType, int stack = 1, byte prefix = 0, bool broadcast = true)
    {
        foreach (IItemProcessor processor in _extensibility()?.GetProviders<IItemProcessor>() ?? Array.Empty<IItemProcessor>())
        {
            if (!processor.TryProcessItem(ref itemType, ref stack, ref prefix))
            {
                return -1;
            }
        }

        if (itemType <= 0 || itemType >= ItemID.Count || stack <= 0)
        {
            return -1;
        }

        int index = -1;
        _run(() =>
        {
            int created = Item.NewItem(new EntitySource_WorldEvent(), new Vector2(x, y), itemType, stack, prefix, noBroadcast: !broadcast);
            index = created < Main.maxItems ? created : -1;
        });
        return index;
    }

    public bool RemoveItem(int index)
    {
        if (GetItem(index) is not { } item)
        {
            return false;
        }

        item.Remove();
        return true;
    }

    private sealed class Entity : IItemEntity
    {
        private readonly WorldItem _item;
        private readonly Action<Action> _run;

        public Entity(WorldItem item, int index, Action<Action> run)
        {
            _item = item;
            Index = index;
            _run = run;
        }

        public int Index { get; }
        public int Type => _item.type;
        public string Name => _item.inner.Name;
        public bool IsActive => !_item.IsAir;
        public int Rarity => _item.inner.rare;
        public float X => _item.position.X;
        public float Y => _item.position.Y;

        public int Stack { get => _item.stack; set => Change(() => _item.stack = Math.Max(1, value)); }
        public byte Prefix { get => (byte)_item.prefix; set => Change(() => _item.Prefix(value)); }

        /// <summary>Server-side only: vanilla clients derive damage from item type and prefix.</summary>
        public int Damage { get => _item.inner.damage; set => Change(() => _item.inner.damage = value); }

        public void SetVelocity(float vx, float vy) => Change(() => _item.velocity = new Vector2(vx, vy));

        public void Remove() => Change(() => _item.TurnToAir());

        private void Change(Action action) => _run(() =>
        {
            action();
            NetMessage.SendData((int)PacketId.ItemDrop, -1, -1, null, Index);
        });
    }
}

/// <summary>Server-side projectile management.</summary>
public sealed class OtapiProjectileManager : IProjectileManager
{
    private readonly OtapiWorldAdapter _world;
    private readonly Action<Action> _run;

    public OtapiProjectileManager(OtapiWorldAdapter world, Action<Action> runOnMainThread)
    {
        _world = world;
        _run = runOnMainThread;
    }

    public IReadOnlyList<IProjectile> GetActiveProjectiles() => _world.GetActiveProjectiles();

    public IProjectile? GetProjectile(int index) => _world.GetProjectile(index);

    /// <summary>Returns the new index on the main thread; -1 when invalid, rejected, or only queued.</summary>
    public int SpawnProjectile(float x, float y, float vx, float vy, int projectileType, int damage, float knockBack = 0f,
        int ownerPlayerIndex = 255, float ai0 = 0f, float ai1 = 0f)
    {
        if (projectileType <= 0 || projectileType >= ProjectileID.Count)
        {
            return -1;
        }

        int index = -1;
        _run(() =>
        {
            int created = Projectile.NewProjectile(new EntitySource_WorldEvent(), x, y, vx, vy, projectileType, damage,
                knockBack, ownerPlayerIndex, ai0, ai1);
            index = created < Main.maxProjectiles ? created : -1;
        });
        return index;
    }

    public bool KillProjectile(int index)
    {
        if (GetProjectile(index) is not { } projectile)
        {
            return false;
        }

        projectile.Kill();
        return true;
    }
}
