using Boulder.Sdk;
using Terraria;

namespace Boulder.Plugin.Challenger;

public sealed class CPlayer
{
    public IBoulderPlayer? Player { get; }
    public bool Tips { get; set; }
    public int Index { get; } = 255;
    private bool _isActive;

    public int ExtraLife { get; set; }
    public int ExtraMana { get; set; }

    public bool FossilArmorEffectProj { get; set; }
    public int FossilArmorEffectProjIndex { get; set; } = -1;

    public int CrimsonArmorEffectTimer { get; set; }
    public int ShadowArmorEffectTimer { get; set; }
    public int SpiderArmorEffectTimer { get; set; }
    public bool HallowedArmorState { get; set; } = true;

    public bool ChlorophyteArmorEffectLife { get; set; }
    public bool TurtleArmorEffectLife { get; set; }
    public bool TikiArmorEffectLife { get; set; }
    public bool BeetleArmorEffectLife { get; set; }
    public bool SpectreArmorEffectLife { get; set; }
    public int SpectreArmorEffectProjIndex { get; set; } = -1;
    public bool SpectreArmorEffectMana { get; set; }

    public bool SolarArmorEffectLife { get; set; }
    public bool NebulaArmorEffectMana { get; set; }
    public bool StardustArmorEffectLife { get; set; }
    public bool VeinMinerOpen { get; set; }

    public int CthulhuShieldTime { get; set; }
    public long LunarPassiveTimer { get; set; }
    public long LunarActiveSkillTimer { get; set; }
    public long ShinyStoneTimer { get; set; }
    public long AnkhShieldTimer { get; set; }
    public long SoaringInsigniaTimer { get; set; }

    public bool IsActive
    {
        get
        {
            if (!_isActive || Player is null || !Player.IsConnected || Index != Player.Index)
            {
                return false;
            }

            if ((uint)Index >= (uint)Main.player.Length)
            {
                return false;
            }

            Player? native = Main.player[Index];
            return native is { active: true } && native.whoAmI == Index;
        }
        set => _isActive = value;
    }

    public CPlayer(IBoulderPlayer? player, bool tips)
    {
        if (player is null)
        {
            Player = null;
            Index = 255;
            Tips = true;
            _isActive = false;
        }
        else
        {
            Player = player;
            Index = player.Index;
            Tips = tips;
            _isActive = true;
        }
    }
}
