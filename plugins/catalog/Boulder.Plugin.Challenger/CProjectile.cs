using Terraria;

namespace Boulder.Plugin.Challenger;

public class CProjectile
{
    public ChallengerRuntime Runtime { get; }
    public Projectile Proj { get; }
    private readonly int _type;
    private readonly int _index;
    private readonly int _owner;

    public int OwnerPlayerIndex { get; }
    public float[] Ai { get; }
    public int Label { get; set; }
    private bool _isActive;

    public bool IsActive
    {
        get => Proj is not null
            && Proj.type == _type
            && Proj.whoAmI == _index
            && Proj.owner == _owner
            && (uint)OwnerPlayerIndex < (uint)Main.player.Length
            && Main.player[OwnerPlayerIndex] is { active: true }
            && Proj.active
            && _isActive;
        set => _isActive = value;
    }

    protected CProjectile(ChallengerRuntime runtime, Projectile? proj)
        : this(runtime, proj, new float[8], 0)
    {
    }

    protected CProjectile(ChallengerRuntime runtime, Projectile? proj, float[] ai, int label)
    {
        Runtime = runtime;
        Ai = ai;
        if (proj is null)
        {
            Proj = null!;
            _type = 0;
            _index = 0;
            _owner = 0;
            OwnerPlayerIndex = 0;
            Label = 0;
            _isActive = false;
        }
        else
        {
            Proj = proj;
            _type = proj.type;
            _index = proj.whoAmI;
            _owner = proj.owner;
            OwnerPlayerIndex = runtime.GetProjectileOwnerPlayerIndex(proj.whoAmI, proj.owner);
            Label = label;
            _isActive = proj.active;
        }
    }

    public void Kill()
    {
        if (Proj is not null && Proj.active)
        {
            Runtime.KillProjectile(Proj.whoAmI);
        }
    }

    public void Update()
    {
        Runtime.SyncProjectile(_index);
    }

    public virtual void ProjectileAi()
    {
    }

    public virtual void PreProjectileKilled()
    {
    }

    public virtual void MyEffect()
    {
    }
}
