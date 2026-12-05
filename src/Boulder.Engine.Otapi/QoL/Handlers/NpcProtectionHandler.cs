using System.Reflection;
using Boulder.Engine.Api;
using Boulder.Hooking;
using Boulder.Core.Configuration;
using Boulder.Protocol;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class NpcProtectionHandler
{
    private delegate void OrigNpcCheckDead(NPC self);
    private delegate void DetourNpcCheckDead(OrigNpcCheckDead orig, NPC self);

    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private readonly ILogger _logger;
    private IMethodHookHandle? _hookHandle;

    public NpcProtectionHandler(
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig,
        ILogger logger)
    {
        _engine = engine;
        _getConfig = getConfig;
        _logger = logger;
    }

    public void Register(IHookManager hooks, string ownerId)
    {
        if (_hookHandle is not null)
        {
            return;
        }

        MethodInfo? target = typeof(NPC).GetMethod(
            nameof(NPC.checkDead),
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            Type.EmptyTypes,
            modifiers: null);

        if (target is null)
        {
            _logger.LogWarning("[SmartQoL] Terraria.NPC.checkDead was not found; ImmortalTownNpcs hook skipped.");
            return;
        }

        _hookHandle = hooks.AddOnHook(
            ownerId,
            target,
            new DetourNpcCheckDead(OnNpcCheckDead),
            new HookOptions { Description = "Prevent Town NPCs from dying while preserving voodoo sacrifices" });
    }

    public void Unregister()
    {
        _hookHandle?.Dispose();
        _hookHandle = null;
    }

    private void OnNpcCheckDead(OrigNpcCheckDead orig, NPC self)
    {
        QoLSettings config = _getConfig();
        if (!config.NpcsAndSpawns.EnableImmortalTownNpcs || self is not { active: true, townNPC: true } || self.life > 0)
        {
            orig(self);
            return;
        }

        // Preserve vanilla Wall of Flesh & Skeletron voodoo doll sacrifices so progression is never softlocked
        if (config.NpcsAndSpawns.AllowVoodooSacrifice && IsVoodooSacrifice(self))
        {
            orig(self);
            return;
        }

        self.life = self.lifeMax;
        self.netUpdate = true;
        _engine.SendNetMessage((int)PacketId.NpcUpdate, -1, -1, null, self.whoAmI);
    }

    private static bool IsVoodooSacrifice(NPC self)
    {
        if (self.type == NPCID.Guide && (self.lavaWet || self.position.Y / 16f > Main.UnderworldLayer))
        {
            return true;
        }

        return self.type == NPCID.Clothier && !Main.dayTime;
    }
}
