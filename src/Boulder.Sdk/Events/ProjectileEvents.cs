namespace Boulder.Sdk.Events;

/// <summary>Fired when a projectile is created (Packet 27 ProjectileNew / Projectile.NewProjectile). Damage and velocity are modifiable.</summary>
public sealed class ProjectileSpawnEvent : CancellableBoulderEvent
{
    private int _projectileType;
    private int _damage;
    private float _velocityX;
    private float _velocityY;
    private float _knockBack;

    public ProjectileSpawnEvent(
        int projectileIndex,
        int projectileType,
        int ownerPlayerIndex,
        float x,
        float y,
        float velocityX,
        float velocityY,
        int damage,
        float knockBack,
        IBoulderPlayer? owner = null)
    {
        ProjectileIndex = projectileIndex;
        _projectileType = projectileType;
        OwnerPlayerIndex = ownerPlayerIndex;
        X = x;
        Y = y;
        _velocityX = velocityX;
        _velocityY = velocityY;
        _damage = damage;
        _knockBack = knockBack;
        Owner = owner;
    }

    public int ProjectileIndex { get; }
    public int ProjectileType { get => _projectileType; set => SetMutated(ref _projectileType, value, nameof(ProjectileType)); }
    public int OwnerPlayerIndex { get; }
    public IBoulderPlayer? Owner { get; }
    public float X { get; }
    public float Y { get; }
    public float VelocityX { get => _velocityX; set => SetMutated(ref _velocityX, value, nameof(VelocityX)); }
    public float VelocityY { get => _velocityY; set => SetMutated(ref _velocityY, value, nameof(VelocityY)); }
    public int Damage { get => _damage; set => SetMutated(ref _damage, value, nameof(Damage)); }
    public float KnockBack { get => _knockBack; set => SetMutated(ref _knockBack, value, nameof(KnockBack)); }
}

/// <summary>Fired before a projectile executes its AI update tick (On.Terraria.Projectile.AI — lazily attached).</summary>
public sealed class ProjectileUpdateEvent : CancellableBoulderEvent
{
    public ProjectileUpdateEvent(int projectileIndex, int projectileType, int ownerPlayerIndex, float x, float y, float velocityX, float velocityY)
    {
        ProjectileIndex = projectileIndex;
        ProjectileType = projectileType;
        OwnerPlayerIndex = ownerPlayerIndex;
        X = x;
        Y = y;
        VelocityX = velocityX;
        VelocityY = velocityY;
    }

    public int ProjectileIndex { get; }
    public int ProjectileType { get; }
    public int OwnerPlayerIndex { get; }
    public float X { get; }
    public float Y { get; }
    public float VelocityX { get; }
    public float VelocityY { get; }
}

/// <summary>Fired when a projectile collides with tiles (On.Terraria.Projectile.HandleMovement — lazily attached).</summary>
public sealed class ProjectileCollisionEvent : CancellableBoulderEvent
{
    public ProjectileCollisionEvent(int projectileIndex, int projectileType, float x, float y, float velocityX, float velocityY)
    {
        ProjectileIndex = projectileIndex;
        ProjectileType = projectileType;
        X = x;
        Y = y;
        VelocityX = velocityX;
        VelocityY = velocityY;
    }

    public int ProjectileIndex { get; }
    public int ProjectileType { get; }
    public float X { get; }
    public float Y { get; }
    public float VelocityX { get; }
    public float VelocityY { get; }
}

/// <summary>Fired when a projectile deals damage to an NPC or player. Final damage is modifiable.</summary>
public sealed class ProjectileDamageEvent : CancellableBoulderEvent
{
    private int _damage;

    public ProjectileDamageEvent(int projectileIndex, int projectileType, int ownerPlayerIndex, int targetEntityIndex, bool targetIsPlayer, int damage)
    {
        ProjectileIndex = projectileIndex;
        ProjectileType = projectileType;
        OwnerPlayerIndex = ownerPlayerIndex;
        TargetEntityIndex = targetEntityIndex;
        TargetIsPlayer = targetIsPlayer;
        _damage = damage;
    }

    public int ProjectileIndex { get; }
    public int ProjectileType { get; }
    public int OwnerPlayerIndex { get; }
    public int TargetEntityIndex { get; }
    public bool TargetIsPlayer { get; }
    public int Damage { get => _damage; set => SetMutated(ref _damage, value, nameof(Damage)); }
}

/// <summary>Fired when a projectile is killed or destroyed (Packet 29 ProjectileDestroy / Projectile.Kill).</summary>
public sealed class ProjectileKillEvent : CancellableBoulderEvent
{
    public ProjectileKillEvent(int projectileIndex, int projectileType, int ownerPlayerIndex, float x, float y)
    {
        ProjectileIndex = projectileIndex;
        ProjectileType = projectileType;
        OwnerPlayerIndex = ownerPlayerIndex;
        X = x;
        Y = y;
    }

    public int ProjectileIndex { get; }
    public int ProjectileType { get; }
    public int OwnerPlayerIndex { get; }
    public float X { get; }
    public float Y { get; }
}
