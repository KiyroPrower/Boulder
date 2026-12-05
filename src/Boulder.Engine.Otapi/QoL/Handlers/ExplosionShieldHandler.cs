using System.Reflection;
using Boulder.Engine.Api;
using Boulder.Hooking;
using Boulder.Core.Configuration;
using Boulder.Sdk;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class ExplosionShieldHandler
{
    private delegate void OrigExplodeTiles(
        Projectile self,
        Vector2 compareSpot,
        int radius,
        int minI,
        int maxI,
        int minJ,
        int maxJ,
        bool wallSplode,
        bool explodeHardmodeOres);

    private delegate void DetourExplodeTiles(
        OrigExplodeTiles orig,
        Projectile self,
        Vector2 compareSpot,
        int radius,
        int minI,
        int maxI,
        int minJ,
        int maxJ,
        bool wallSplode,
        bool explodeHardmodeOres);

    private readonly QoLHostContext _context;
    private readonly IBoulderEngineAccess _engine;
    private readonly Func<QoLSettings> _getConfig;
    private IMethodHookHandle? _hookHandle;

    public ExplosionShieldHandler(
        QoLHostContext context,
        IBoulderEngineAccess engine,
        Func<QoLSettings> getConfig)
    {
        _context = context;
        _engine = engine;
        _getConfig = getConfig;
    }

    public void Register(IHookManager hooks, string ownerId)
    {
        if (_hookHandle is not null)
        {
            return;
        }

        MethodInfo? target = typeof(Projectile).GetMethod(
            nameof(Projectile.ExplodeTiles),
            BindingFlags.Public | BindingFlags.Instance,
            binder: null,
            [
                typeof(Vector2),
                typeof(int),
                typeof(int),
                typeof(int),
                typeof(int),
                typeof(int),
                typeof(bool),
                typeof(bool)
            ],
            modifiers: null);

        if (target is null)
        {
            _context.Logger.LogWarning("[SmartQoL] Terraria.Projectile.ExplodeTiles was not found; ExplosionShield hook skipped.");
            return;
        }

        _hookHandle = hooks.AddOnHook(
            ownerId,
            target,
            new DetourExplodeTiles(OnExplodeTiles),
            new HookOptions { Description = "Block hostile tile explosions and accidental player bombs near Town NPC housing" });
    }

    public void Unregister()
    {
        _hookHandle?.Dispose();
        _hookHandle = null;
    }

    private void OnExplodeTiles(
        OrigExplodeTiles orig,
        Projectile self,
        Vector2 compareSpot,
        int radius,
        int minI,
        int maxI,
        int minJ,
        int maxJ,
        bool wallSplode,
        bool explodeHardmodeOres)
    {
        if (self is null)
        {
            return;
        }

        QoLSettings config = _getConfig();
        if (!config.World.EnableExplosionShield)
        {
            orig(self, compareSpot, radius, minI, maxI, minJ, maxJ, wallSplode, explodeHardmodeOres);
            return;
        }

        if (config.World.BlockHostileTileExplosions && self.hostile)
        {
            return;
        }

        if (config.World.ProtectTownsFromPlayerBombs &&
            !self.hostile &&
            SmartQoLHelpers.IsNearTownNpcHome(_engine.Npcs, compareSpot / 16f, config.World.ExplosionTownProtectRadiusTiles))
        {
            IBoulderPlayer? owner = _context.Server.GetPlayer(self.owner);
            if (owner is { IsConnected: true })
            {
                owner.SendInfo("[SmartQoL] Explosion tile damage blocked near Town NPC housing.");
            }

            return;
        }

        orig(self, compareSpot, radius, minI, maxI, minJ, maxJ, wallSplode, explodeHardmodeOres);
    }
}
