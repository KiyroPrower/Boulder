using Boulder.Engine.Otapi.TileStorage;
using Boulder.Protocol;
using Boulder.Sdk.Engine;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace Boulder.Engine.Otapi;

/// <summary>
/// High-Level IWorld / INpc / IProjectile adapters + explicit Low-Level ILowLevelAccess bridge over OTAPI.
/// Isolates plugins from raw Terraria static globals while still allowing opt-in low-level access.
/// </summary>
public sealed partial class OtapiWorldAdapter : IWorld, ILowLevelAccess
{
    private readonly Action<Action> _runOnMainThread;

    public OtapiWorldAdapter(Action<Action> runOnMainThread) => _runOnMainThread = runOnMainThread;

    public string Name => string.IsNullOrWhiteSpace(Main.worldName) ? "Unloaded" : Main.worldName;
    public int Width => Main.maxTilesX;
    public int Height => Main.maxTilesY;
    public bool IsHardmode => Main.hardMode;
    public bool IsDayTime => Main.dayTime;
    public double Time => Main.time;
    public int SpawnX => Main.spawnTileX;
    public int SpawnY => Main.spawnTileY;

    public TileSnapshot? GetTile(int x, int y)
    {
        if (Main.tile is null || x < 0 || x >= Main.maxTilesX || y < 0 || y >= Main.maxTilesY)
        {
            return null;
        }

        if (Main.tile is CompactTileStorage compact)
        {
            return compact.ReadSnapshot(x, y);
        }

        ITile? t = Main.tile[x, y];
        if (t is null) return null;

        return new TileSnapshot(x, y, t.active(), t.type, t.wall, t.liquid, t.liquidType(), t.frameX, t.frameY);
    }

    public bool SetTile(int x, int y, ushort tileType, bool sync = true)
    {
        if (Main.tile is null || x < 0 || x >= Main.maxTilesX || y < 0 || y >= Main.maxTilesY)
        {
            return false;
        }

        _runOnMainThread(() =>
        {
            ITile? t = Main.tile[x, y];
            if (t is null) return;
            t.active(true);
            t.type = tileType;
            WorldGen.SquareTileFrame(x, y);
            if (sync) NetMessage.SendTileSquare(-1, x, y, 1);
        });
        return true;
    }

    public bool ClearTile(int x, int y, bool sync = true)
    {
        if (Main.tile is null || x < 0 || x >= Main.maxTilesX || y < 0 || y >= Main.maxTilesY)
        {
            return false;
        }

        _runOnMainThread(() =>
        {
            Main.tile[x, y]?.ClearTile();
            WorldGen.SquareTileFrame(x, y);
            if (sync) NetMessage.SendTileSquare(-1, x, y, 1);
        });
        return true;
    }

    public void SyncTileSquare(int x, int y, int width = 1, int height = 1) =>
        _runOnMainThread(() => NetMessage.SendTileSquare(-1, x, y, Math.Max(1, width), Math.Max(1, height)));

    public IReadOnlyList<INpc> GetActiveNpcs()
    {
        if (Main.npc is null) return Array.Empty<INpc>();
        var list = new List<INpc>();
        int limit = Math.Min(Main.npc.Length, Main.maxNPCs);
        for (int i = 0; i < limit; i++)
        {
            if (Main.npc[i] is { active: true } npc)
            {
                list.Add(new OtapiNpcAdapter(npc, _runOnMainThread));
            }
        }
        return list;
    }

    public INpc? GetNpc(int index) =>
        Main.npc is not null && (uint)index < (uint)Main.npc.Length && Main.npc[index] is { active: true } npc
            ? new OtapiNpcAdapter(npc, _runOnMainThread)
            : null;

    public int SpawnNpc(int npcType, int tileX, int tileY)
    {
        int id = NPC.NewNPC(new EntitySource_DebugCommand(), tileX * 16, tileY * 16, npcType);
        if (id >= 0 && id < Main.maxNPCs)
        {
            NetMessage.SendData((int)PacketId.NpcUpdate, -1, -1, null, id);
        }
        return id;
    }

    public IReadOnlyList<IProjectile> GetActiveProjectiles()
    {
        if (Main.projectile is null) return Array.Empty<IProjectile>();
        var list = new List<IProjectile>();
        int limit = Math.Min(Main.projectile.Length, Main.maxProjectiles);
        for (int i = 0; i < limit; i++)
        {
            if (Main.projectile[i] is { active: true } proj)
            {
                list.Add(new OtapiProjectileAdapter(proj, _runOnMainThread));
            }
        }
        return list;
    }

    public IProjectile? GetProjectile(int index) =>
        Main.projectile is not null && (uint)index < (uint)Main.projectile.Length && Main.projectile[index] is { active: true } proj
            ? new OtapiProjectileAdapter(proj, _runOnMainThread)
            : null;

    // ILowLevelAccess (explicit opt-in bridge to native OTAPI objects)
    public string RuntimeEngine => $"OTAPI {typeof(Terraria.Program).Assembly.GetName().Version}";
    public string ProtocolVersion => $"{Main.versionNumber} ({Main.curRelease})";
    public object? GetNativeGame() => Main.instance;
    public object? GetNativePlayer(int playerIndex) =>
        Main.player is not null && (uint)playerIndex < (uint)Main.player.Length ? Main.player[playerIndex] : null;
    public object? GetNativeNpc(int npcIndex) =>
        Main.npc is not null && (uint)npcIndex < (uint)Main.npc.Length ? Main.npc[npcIndex] : null;
    public object? GetNativeProjectile(int projectileIndex) =>
        Main.projectile is not null && (uint)projectileIndex < (uint)Main.projectile.Length ? Main.projectile[projectileIndex] : null;

    public object? GetNativeItem(int itemIndex) =>
        Main.item is not null && (uint)itemIndex < (uint)Main.item.Length ? Main.item[itemIndex] : null;
    public object? GetNativeChest(int chestIndex) =>
        Main.chest is not null && (uint)chestIndex < (uint)Main.chest.Length ? Main.chest[chestIndex] : null;
    public object? GetNativeTileCollection() => Main.tile;

    private sealed class OtapiNpcAdapter : INpc
    {
        private readonly NPC _npc;
        private readonly Action<Action> _dispatch;
        public OtapiNpcAdapter(NPC npc, Action<Action> dispatch) { _npc = npc; _dispatch = dispatch; }

        public int Index => _npc.whoAmI;
        public int Type => _npc.type;
        public string FullName => _npc.FullName;
        public bool IsActive => _npc.active;
        public bool IsBoss => _npc.boss;
        public bool IsTownNpc => _npc.townNPC;
        public bool IsFriendly => _npc.friendly;
        public int Life { get => _npc.life; set => _npc.life = value; }
        public int LifeMax => _npc.lifeMax;
        public float X => _npc.position.X;
        public float Y => _npc.position.Y;

        public void Teleport(float x, float y) => _dispatch(() =>
        {
            _npc.position = new Vector2(x, y);
            NetMessage.SendData((int)PacketId.NpcUpdate, -1, -1, null, _npc.whoAmI);
        });

        public void Strike(int damage, float knockBack = 0f, int hitDirection = 0, bool crit = false) => _dispatch(() =>
        {
            _npc.StrikeNPC(damage, knockBack, hitDirection, crit);
            NetMessage.SendData((int)PacketId.NpcUpdate, -1, -1, null, _npc.whoAmI);
        });

        public float VelocityX => _npc.velocity.X;
        public float VelocityY => _npc.velocity.Y;
        public int Damage => _npc.damage;
        public int Defense => _npc.defense;
        public int AiStyle => _npc.aiStyle;
        public int TargetPlayerIndex => _npc.target;
        public float[] GetAiArray() => (float[])_npc.ai.Clone();

        public void SetVelocity(float vx, float vy) => Change(() => _npc.velocity = new Vector2(vx, vy));

        public void SetAi(int slot, float value)
        {
            if ((uint)slot < (uint)_npc.ai.Length)
            {
                Change(() => _npc.ai[slot] = value);
            }
        }

        public void AddBuff(int buffType, int durationTicks) => _dispatch(() =>
        {
            _npc.AddBuff(buffType, durationTicks);
            NetMessage.SendData((int)PacketId.NpcUpdateBuff, -1, -1, null, _npc.whoAmI);
        });

        public void ClearBuff(int buffType) => _dispatch(() =>
        {
            int slot = _npc.FindBuffIndex(buffType);
            if (slot >= 0)
            {
                _npc.DelBuff(slot);
                NetMessage.SendData((int)PacketId.NpcUpdateBuff, -1, -1, null, _npc.whoAmI);
            }
        });

        public void Despawn() => Kill();

        private void Change(Action action) => _dispatch(() =>
        {
            action();
            NetMessage.SendData((int)PacketId.NpcUpdate, -1, -1, null, _npc.whoAmI);
        });

        public void Kill() => _dispatch(() =>
        {
            _npc.active = false;
            _npc.life = 0;
            NetMessage.SendData((int)PacketId.NpcUpdate, -1, -1, null, _npc.whoAmI);
        });
    }

    private sealed class OtapiProjectileAdapter : IProjectile
    {
        private readonly Projectile _proj;
        private readonly Action<Action> _dispatch;
        public OtapiProjectileAdapter(Projectile proj, Action<Action> dispatch) { _proj = proj; _dispatch = dispatch; }

        public int Index => _proj.whoAmI;
        public int Type => _proj.type;
        public int OwnerPlayerIndex => _proj.owner;
        public bool IsActive => _proj.active;
        public bool IsHostile => _proj.hostile;
        public int Damage { get => _proj.damage; set => _proj.damage = value; }
        public float X => _proj.position.X;
        public float Y => _proj.position.Y;
        public float VelocityX => _proj.velocity.X;
        public float VelocityY => _proj.velocity.Y;
        public float KnockBack => _proj.knockBack;
        public int TimeLeft => _proj.timeLeft;

        public void SetVelocity(float vx, float vy) => Change(() => _proj.velocity = new Vector2(vx, vy));

        public void SetAi(int slot, float value)
        {
            if ((uint)slot < (uint)_proj.ai.Length)
            {
                Change(() => _proj.ai[slot] = value);
            }
        }

        private void Change(Action action) => _dispatch(() =>
        {
            action();
            _proj.netUpdate = true;
            NetMessage.SendData((int)PacketId.ProjectileNew, -1, -1, null, _proj.whoAmI);
        });

        public void Kill() => _dispatch(() =>
        {
            ProjectileKey key = _proj.key;
            Vector2 position = _proj.position;
            _proj.Kill();

            // Projectile.Kill only syncs projectiles the server owns; packet 29 addresses them by ProjectileKey.
            if (!_proj.active && key.Spawner != Main.myPlayer)
            {
                NetMessage.SendData((int)PacketId.ProjectileDestroy, -1, -1, null, key, position.X, position.Y);
            }
        });
    }
}
