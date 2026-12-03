using Boulder.Sdk;
using Terraria;

namespace Boulder.Plugin.Challenger;

public readonly record struct PlayerHurtContext(
    IBoulderPlayer Player,
    Player NativePlayer,
    int Damage,
    bool IsPvp,
    int SourceNpcIndex,
    int SourceProjectileType);

public readonly record struct NpcStrikeContext(
    NPC Npc,
    IBoulderPlayer? Attacker,
    Player NativePlayer,
    int Damage,
    float KnockBack,
    bool Critical);
