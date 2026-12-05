using System.Reflection;
using Boulder.Engine.Api;
using Boulder.Hooking;
using Boulder.Core.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class BiomeSpreadHandler
{
    private delegate void OrigHardUpdateWorld(int i, int j);
    private delegate void DetourHardUpdateWorld(OrigHardUpdateWorld orig, int i, int j);
    private delegate void OrigSpreadGrass(int i, int j, int dirt, int grass, bool repeat, TileColorCache color);
    private delegate void DetourSpreadGrass(OrigSpreadGrass orig, int i, int j, int dirt, int grass, bool repeat, TileColorCache color);

    private readonly IBoulderEngineAccess _engine;
    private readonly Func<BoulderConfig> _getRootConfig;
    private readonly ILogger _logger;
    private readonly List<IMethodHookHandle> _hookHandles = new();

    public BiomeSpreadHandler(
        IBoulderEngineAccess engine,
        Func<BoulderConfig> getRootConfig,
        ILogger logger)
    {
        _engine = engine;
        _getRootConfig = getRootConfig;
        _logger = logger;
    }

    public void Register(IHookManager hooks, string ownerId)
    {
        if (_hookHandles.Count > 0)
        {
            return;
        }

        MethodInfo? hardUpdate = typeof(WorldGen).GetMethod(
            nameof(WorldGen.hardUpdateWorld),
            BindingFlags.Public | BindingFlags.Static,
            binder: null,
            [typeof(int), typeof(int)],
            modifiers: null);

        if (hardUpdate is not null)
        {
            _hookHandles.Add(hooks.AddOnHook(
                ownerId,
                hardUpdate,
                new DetourHardUpdateWorld(OnHardUpdateWorld),
                new HookOptions { Description = "Control Hardmode Corruption/Crimson/Hallow tile spread" }));
        }
        else
        {
            _logger.LogWarning("[SmartQoL] Terraria.WorldGen.hardUpdateWorld was not found; hardmode spread hook skipped.");
        }

        MethodInfo? spreadGrass = typeof(WorldGen).GetMethod(
            nameof(WorldGen.SpreadGrass),
            BindingFlags.Public | BindingFlags.Static,
            binder: null,
            [typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(TileColorCache)],
            modifiers: null);

        if (spreadGrass is not null)
        {
            _hookHandles.Add(hooks.AddOnHook(
                ownerId,
                spreadGrass,
                new DetourSpreadGrass(OnSpreadGrass),
                new HookOptions { Description = "Control Corruption/Crimson/Hallow grass spread" }));
        }
        else
        {
            _logger.LogWarning("[SmartQoL] Terraria.WorldGen.SpreadGrass was not found; grass spread hook skipped.");
        }
    }

    public void Unregister()
    {
        foreach (IMethodHookHandle handle in _hookHandles)
        {
            handle.Dispose();
        }

        _hookHandles.Clear();
    }

    private void OnHardUpdateWorld(OrigHardUpdateWorld orig, int i, int j)
    {
        BoulderConfig root = _getRootConfig();
        if (ShouldBlockSpread(i, j, root))
        {
            return;
        }

        orig(i, j);
    }

    private void OnSpreadGrass(OrigSpreadGrass orig, int i, int j, int dirt, int grass, bool repeat, TileColorCache color)
    {
        BoulderConfig root = _getRootConfig();
        if (IsEvilOrHallowGrass(grass) && ShouldBlockSpread(i, j, root))
        {
            return;
        }

        orig(i, j, dirt, grass, repeat, color);
    }

    private bool ShouldBlockSpread(int tileX, int tileY, BoulderConfig root) =>
        root.Gameplay.DisableEvilBiomeSpread ||
        (root.QoL.World.ProtectTownsFromBiomeSpread &&
         SmartQoLHelpers.IsNearTownNpcHome(_engine.Npcs, new Vector2(tileX, tileY), root.QoL.World.ProtectTownsRadiusTiles));

    private static bool IsEvilOrHallowGrass(int grassTileType)
    {
        return grassTileType is
            TileID.CorruptGrass or
            TileID.CrimsonGrass or
            TileID.HallowedGrass or
            TileID.CorruptJungleGrass or
            TileID.CrimsonJungleGrass;
    }
}
