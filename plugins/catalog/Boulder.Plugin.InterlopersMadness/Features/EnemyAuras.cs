using Boulder.Engine.Api;
using Boulder.Sdk;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Plugin.InterlopersMadness;

public static class AuraMath
{
    public static bool Inside(double dx, double dy, double radiusPixels) =>
        dx * dx + dy * dy <= radiusPixels * radiusPixels;
}

internal sealed class EnemyAuras : IFeature
{
    private const long NeverChecked = long.MinValue / 2;

    private readonly record struct ActiveAura(AuraRule Rule, int NpcIndex);

    private readonly IBoulderEngineAccess? _engine;
    private readonly IBoulderServer _server;
    private readonly BuffTracker _buffs;
    private EnemyAurasConfig _config = new();
    private AuraRule[] _rules = Array.Empty<AuraRule>();
    private ActiveAura[] _auras = Array.Empty<ActiveAura>();
    private long _lastBuffCheck = NeverChecked;

    public string Name => "EnemyAuras";
    public bool Enabled => _config.Enabled;

    public EnemyAuras(IBoulderEngineAccess? engine, IBoulderServer server, BuffTracker buffs)
    {
        _engine = engine;
        _server = server;
        _buffs = buffs;
    }

    public void Reload(MadnessConfig config)
    {
        _config = config.EnemyAuras;
        _rules = [_config.Corruptor, _config.Herpling];
        _auras = Array.Empty<ActiveAura>();
        _lastBuffCheck = NeverChecked;
    }

    public void Clear()
    {
        _auras = Array.Empty<ActiveAura>();
        _lastBuffCheck = NeverChecked;
    }

    public void Update(long tick)
    {
        IBoulderEngineAccess? engine = _engine;
        if (engine is null || !_config.Enabled)
        {
            if (_auras.Length != 0)
            {
                _auras = Array.Empty<ActiveAura>();
            }

            return;
        }

        if (tick - _lastBuffCheck < _config.BuffCheckTicks)
        {
            return;
        }

        _lastBuffCheck = tick;
        Scan(engine.Npcs);
        if (_auras.Length == 0)
        {
            return;
        }

        Player[] nativePlayers = engine.Players;
        IReadOnlyList<IBoulderPlayer> online = _server.OnlinePlayers;
        for (int i = 0; i < online.Count; i++)
        {
            IBoulderPlayer player = online[i];
            int idx = player.Index;
            if (!player.IsConnected || (uint)idx >= (uint)nativePlayers.Length)
            {
                continue;
            }

            Player nativePlayer = nativePlayers[idx];
            if (nativePlayer is { active: true, dead: false })
            {
                ApplyBuffs(player, nativePlayer);
            }
        }
    }

    public void Tick(IBoulderPlayer player, Player nativePlayer) =>
        ApplyBuffs(player, nativePlayer);

    private void Scan(NPC[] npcs)
    {
        List<ActiveAura> active = new();
        int limit = Math.Min(Main.maxNPCs, npcs.Length);
        for (int i = 0; i < limit; i++)
        {
            NPC npc = npcs[i];
            if (npc is null || !npc.active || npc.life <= 0)
            {
                continue;
            }

            AuraRule? matched = FindMatchingRule(npc.type);
            if (matched is not null)
            {
                active.Add(new ActiveAura(matched, i));
            }
        }

        _auras = active.ToArray();
    }

    private AuraRule? FindMatchingRule(int npcType)
    {
        AuraRule[] rules = _rules;
        for (int i = 0; i < rules.Length; i++)
        {
            AuraRule rule = rules[i];
            if (rule.Enabled && npcType == rule.NpcId)
            {
                return rule;
            }
        }

        return null;
    }

    private void ApplyBuffs(IBoulderPlayer player, Player nativePlayer)
    {
        IBoulderEngineAccess? engine = _engine;
        ActiveAura[] auras = _auras;
        if (engine is null || auras.Length == 0)
        {
            return;
        }

        NPC[] npcs = engine.Npcs;
        Vector2 playerCenter = nativePlayer.Center;
        bool? immune = null;

        for (int i = 0; i < auras.Length; i++)
        {
            ActiveAura aura = auras[i];
            if ((uint)aura.NpcIndex >= (uint)npcs.Length)
            {
                continue;
            }

            NPC npc = npcs[aura.NpcIndex];
            if (npc is null || !npc.active || npc.life <= 0)
            {
                continue;
            }

            Vector2 npcCenter = npc.Center;
            if (!AuraMath.Inside(playerCenter.X - npcCenter.X, playerCenter.Y - npcCenter.Y, aura.Rule.RadiusTiles * 16.0))
            {
                continue;
            }

            immune ??= Perms.IsImmune(player);
            if (immune.Value)
            {
                break;
            }

            ApplyAuraBuffs(player, nativePlayer, aura.Rule.Buffs);
        }
    }

    private void ApplyAuraBuffs(IBoulderPlayer player, Player nativePlayer, List<BuffRule> buffs)
    {
        for (int i = 0; i < buffs.Count; i++)
        {
            BuffRule buff = buffs[i];
            if (buff.Enabled)
            {
                _buffs.Ensure(player, nativePlayer, buff.BuffId, buff.DurationTicks);
            }
        }
    }
}
