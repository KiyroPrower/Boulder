using System.Reflection;
using Boulder.Hooking;
using Boulder.Core.Configuration;
using Microsoft.Extensions.Logging;
using Terraria;

namespace Boulder.Engine.Otapi.QoL.Handlers;

public sealed class WorldTweaksHandler
{
    private delegate bool OrigDropMeteor(bool spawnUnderGround);
    private delegate bool DetourDropMeteor(OrigDropMeteor orig, bool spawnUnderGround);
    private delegate bool OrigMeteor(int i, int j, bool ignorePlayers);
    private delegate bool DetourMeteor(OrigMeteor orig, int i, int j, bool ignorePlayers);
    private delegate void OrigSeasonCheck();
    private delegate void DetourSeasonCheck(OrigSeasonCheck orig);

    private readonly Func<QoLSettings> _getConfig;
    private readonly Func<BoulderConfig.GameplaySettings> _getGameplay;
    private readonly ILogger _logger;
    private readonly List<IMethodHookHandle> _hookHandles = new();

    public WorldTweaksHandler(
        Func<QoLSettings> getConfig,
        Func<BoulderConfig.GameplaySettings> getGameplay,
        ILogger logger)
    {
        _getConfig = getConfig;
        _getGameplay = getGameplay;
        _logger = logger;
    }

    public void Register(IHookManager hooks, string ownerId)
    {
        if (_hookHandles.Count > 0)
        {
            return;
        }

        RegisterHook(
            hooks,
            ownerId,
            typeof(WorldGen),
            nameof(WorldGen.dropMeteor),
            [typeof(bool)],
            new DetourDropMeteor(OnDropMeteor),
            "Block natural meteor drops when DisableMeteorDrops is enabled");

        RegisterHook(
            hooks,
            ownerId,
            typeof(WorldGen),
            nameof(WorldGen.meteor),
            [typeof(int), typeof(int), typeof(bool)],
            new DetourMeteor(OnMeteor),
            "Block direct meteor crater placement when DisableMeteorDrops is enabled");

        RegisterHook(
            hooks,
            ownerId,
            typeof(Main),
            nameof(Main.checkHalloween),
            Type.EmptyTypes,
            new DetourSeasonCheck(OnCheckHalloween),
            "Force Halloween seasonal event when ForceHalloween is enabled");

        RegisterHook(
            hooks,
            ownerId,
            typeof(Main),
            nameof(Main.checkXMas),
            Type.EmptyTypes,
            new DetourSeasonCheck(OnCheckXMas),
            "Force Christmas seasonal event when ForceChristmas is enabled");
    }

    public void Unregister()
    {
        foreach (IMethodHookHandle handle in _hookHandles)
        {
            handle.Dispose();
        }

        _hookHandles.Clear();
    }

    public void ApplySeasonalOverrides()
    {
        QoLSettings config = _getConfig();
        if (config.World.ForceHalloween)
        {
            Main.halloween = true;
        }

        if (config.World.ForceChristmas)
        {
            Main.xMas = true;
        }
    }

    public void Tick(long currentTick)
    {
        if (currentTick % 120 != 0)
        {
            return;
        }

        QoLSettings config = _getConfig();
        if (config.World.ForceHalloween && !Main.halloween)
        {
            Main.halloween = true;
        }

        if (config.World.ForceChristmas && !Main.xMas)
        {
            Main.xMas = true;
        }

        if (Main.dayTime)
        {
            return;
        }

        float mult = config.World.FallenStarMultiplier;
        if (mult > 1.0f && Star.starfallBoost < mult)
        {
            Star.starfallBoost = mult;
        }
    }

    private void RegisterHook(
        IHookManager hooks,
        string ownerId,
        Type targetType,
        string methodName,
        Type[] parameterTypes,
        Delegate detour,
        string description)
    {
        MethodInfo? target = targetType.GetMethod(
            methodName,
            BindingFlags.Public | BindingFlags.Static,
            binder: null,
            parameterTypes,
            modifiers: null);

        if (target is null)
        {
            _logger.LogWarning("[SmartQoL] {Type}.{Method} was not found; WorldTweaks hook skipped.", targetType.FullName, methodName);
            return;
        }

        _hookHandles.Add(hooks.AddOnHook(
            ownerId,
            target,
            detour,
            new HookOptions { Description = description }));
    }

    private bool OnDropMeteor(OrigDropMeteor orig, bool spawnUnderGround)
    {
        if (_getGameplay().DisableMeteorDrops)
        {
            return false;
        }

        return orig(spawnUnderGround);
    }

    private bool OnMeteor(OrigMeteor orig, int i, int j, bool ignorePlayers)
    {
        if (_getGameplay().DisableMeteorDrops)
        {
            return false;
        }

        return orig(i, j, ignorePlayers);
    }

    private void OnCheckHalloween(OrigSeasonCheck orig)
    {
        if (_getConfig().World.ForceHalloween)
        {
            Main.halloween = true;
            return;
        }

        orig();
    }

    private void OnCheckXMas(OrigSeasonCheck orig)
    {
        if (_getConfig().World.ForceChristmas)
        {
            Main.xMas = true;
            return;
        }

        orig();
    }
}
