using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace Boulder.Plugin.Challenger.CNpcs.Hardmode;

public abstract class TwinBossNpc : HardmodeBossNpc
{
    private float _skill0;
    private float _skill1;

    protected TwinBossNpc(ChallengerRuntime runtime, NPC npc, float initialSkill0, float initialSkill1)
        : base(runtime, npc)
    {
        _skill0 = initialSkill0;
        _skill1 = initialSkill1;
    }

    protected bool Bloodbound { get; private set; }
    protected abstract int PartnerNpcId { get; }
    protected abstract string BloodboundMessage { get; }
    protected abstract Color BloodboundColor { get; }

    public override void NpcAi()
    {
        NPCAimedTarget targetData = Npc.GetTargetData(true);
        if (targetData.Invalid)
        {
            return;
        }

        SetState();
        UpdateBloodboundState();
        TickAttacks(targetData.Position);
    }

    private void UpdateBloodboundState()
    {
        if (!Bloodbound && !NPC.AnyNPCs(PartnerNpcId))
        {
            Bloodbound = true;
            BroadcastPhase(BloodboundMessage, BloodboundColor);
        }
    }

    private void TickAttacks(Vector2 targetPosition)
    {
        float speedMult = Bloodbound ? 1.45f : 1f;
        _skill0 -= speedMult;
        _skill1 -= speedMult;

        Vector2 dir = Npc.DirectionTo(targetPosition);
        int dmg = ScaledDamage(Bloodbound ? 32 : 26);

        if (_skill0 < 0f)
        {
            _skill0 = FirePrimaryFan(dir, dmg);
        }

        if (_skill1 < 0f && (State >= 2 || Bloodbound))
        {
            _skill1 = FireSecondaryRing(dmg);
        }
    }

    protected abstract float FirePrimaryFan(Vector2 dir, int damage);
    protected abstract float FireSecondaryRing(int damage);
}

public sealed class Retinazer : TwinBossNpc
{
    public Retinazer(ChallengerRuntime runtime, NPC npc) : base(runtime, npc, 160f, 260f)
    {
    }

    protected override int PartnerNpcId => NPCID.Spazmatism;
    protected override string BloodboundMessage => "Spazmatism has fallen — Retinazer enters Bloodbound Overclock!";
    protected override Color BloodboundColor => new(255, 70, 70);

    protected override float FirePrimaryFan(Vector2 dir, int damage)
    {
        FireFan(dir, State >= 2 || Bloodbound ? 3 : 2, 0.16f, 14f, ProjectileID.DeathLaser, damage);
        return State == 3 ? 110f : 155f;
    }

    protected override float FireSecondaryRing(int damage)
    {
        FireRing(Vector2.UnitX, Bloodbound ? 8 : 6, 11f, ProjectileID.EyeLaser, damage, Main.time * 0.05);
        return Bloodbound ? 190f : 250f;
    }

    public override int SetState() => UpdateThreePhaseState(
        0.65f, null, Color.White,
        0.30f, "Retinazer's targeting array locks on with lethal precision!", new Color(255, 90, 90),
        "Retinazer overloads its laser core!", new Color(255, 45, 45));

    public override void OnHurtPlayers(PlayerHurtContext context) =>
        SendTauntIfEnabled("Target acquired!", new Color(255, 80, 80));
}

public sealed class Spazmatism : TwinBossNpc
{
    public Spazmatism(ChallengerRuntime runtime, NPC npc) : base(runtime, npc, 150f, 270f)
    {
    }

    protected override int PartnerNpcId => NPCID.Retinazer;
    protected override string BloodboundMessage => "Retinazer has fallen — Spazmatism erupts into Bloodbound Inferno!";
    protected override Color BloodboundColor => new(110, 255, 90);

    protected override float FirePrimaryFan(Vector2 dir, int damage)
    {
        int count = State == 3 || Bloodbound ? 5 : 3;
        FireFan(dir, count, 0.18f, 12.5f, ProjectileID.CursedFlameHostile, damage);
        return State == 3 ? 115f : 155f;
    }

    protected override float FireSecondaryRing(int damage)
    {
        int ring = Bloodbound ? 8 : 6;
        FireRing(Vector2.UnitX, ring, 8.5f, ProjectileID.CursedFlameHostile, damage);
        return Bloodbound ? 200f : 260f;
    }

    public override int SetState() => UpdateThreePhaseState(
        0.65f, null, Color.White,
        0.30f, "Spazmatism's jaws ignite with unstable cursed flames!", new Color(120, 255, 80),
        "Spazmatism goes berserk!", new Color(80, 255, 40));

    public override void OnHurtPlayers(PlayerHurtContext context)
    {
        if (context.Player.IsConnected)
        {
            context.Player.AddBuff(BuffID.CursedInferno, 180);
        }

        SendTauntIfEnabled("Burn in cursed fire!", new Color(110, 255, 80));
    }
}
