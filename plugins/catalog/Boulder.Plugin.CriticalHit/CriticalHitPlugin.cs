using Boulder.Engine.Api;
using Boulder.Protocol;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terraria;
using Terraria.ID;
using Terraria.Localization;

namespace Boulder.Plugin.CriticalHit;

public sealed class CriticalHitPlugin : BoulderPluginBase
{
    private IPluginContext? _context;
    private IBoulderEngineAccess? _engine;
    private CriticalHitConfig _config = new();
    private Dictionary<WeaponType, CompiledCritMessage[]> _compiledMessages = new();

    public override PluginMetadata Metadata { get; } = new(
        "boulder.catalog.criticalhit",
        "CriticalHit",
        new Version(1, 3, 0, 0),
        "White, Stone Free, GanDiXiEn (肝帝熙恩)",
        "Displays colored floating combat text when players hit or critically hit NPCs, classified by weapon type.");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        _engine = context.Services.GetService<IBoulderEngineAccess>();

        LoadAndCompileConfig(context);
        context.Subscribe<NpcHurtEvent>(OnNpcHurt);
        context.RegisterCommands(this);

        context.Logger.LogInformation(
            "CriticalHit enabled (enable={Enable}, onlyShowOnCrit={OnlyCrit}, categories={Categories}, engineAccess={HasEngine}).",
            _config.Enable,
            _config.OnlyShowOnCrit,
            _compiledMessages.Count,
            _engine is not null);
        return ValueTask.CompletedTask;
    }

    public override ValueTask OnDisableAsync(CancellationToken cancellationToken = default)
    {
        _compiledMessages = new();
        _engine = null;
        _context = null;
        return ValueTask.CompletedTask;
    }

    [Command(
        "criticalhit",
        Permission = "criticalhit.admin",
        Description = "Shows CriticalHit status or reloads configuration with '/criticalhit reload'.",
        Usage = "/criticalhit [reload]")]
    public void CriticalHitCommand(CommandContext ctx)
    {
        IPluginContext? context = _context;
        if (context is null)
        {
            return;
        }

        if (ctx.Args.Count > 0 && string.Equals(ctx.Args[0], "reload", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                LoadAndCompileConfig(context);
                ctx.ReplySuccess("[CriticalHit] Configuration reloaded successfully.");
            }
            catch (Exception ex)
            {
                context.Logger.LogError(ex, "[CriticalHit] Failed to reload configuration.");
                ctx.ReplyError("[CriticalHit] Failed to reload configuration.");
            }

            return;
        }

        ctx.ReplyInfo(
            $"[CriticalHit] Enabled: {_config.Enable} | OnlyShowOnCrit: {_config.OnlyShowOnCrit} | Categories: {_compiledMessages.Count}. Use '/criticalhit reload' to reload.");
    }

    private void LoadAndCompileConfig(IPluginContext context)
    {
        CriticalHitConfig loaded = context.LoadConfig<CriticalHitConfig>();
        if (loaded.EnsureDefaults())
        {
            context.SaveConfig(loaded);
        }

        _config = loaded;
        _compiledMessages = loaded.CompileLookup();
    }

    private void OnNpcHurt(NpcHurtEvent evt)
    {
        CriticalHitConfig config = _config;
        if (evt.IsCancelled || !config.Enable)
        {
            return;
        }

        if (!evt.IsCritical && config.OnlyShowOnCrit)
        {
            return;
        }

        IBoulderEngineAccess? engine = _engine;
        IPluginContext? context = _context;
        IBoulderPlayer? attacker = evt.Attacker;
        if (engine is null || context is null || attacker is null)
        {
            return;
        }

        if (!TryGetActiveCombatants(engine, evt.NpcIndex, attacker.Index, out NPC? npc, out Player? player))
        {
            return;
        }

        Item? heldItem = player!.inventory is { } inventory && (uint)player.selectedItem < (uint)inventory.Length
            ? inventory[player.selectedItem]
            : null;
        WeaponType weaponType = ClassifyWeapon(heldItem);
        if (!TrySelectMessage(weaponType, out CompiledCritMessage message))
        {
            return;
        }

        SendCombatText(context, engine, message, npc!.Center.X, npc.Top.Y);
    }

    private static bool TryGetActiveCombatants(
        IBoulderEngineAccess engine,
        int npcIndex,
        int playerIndex,
        out NPC? npc,
        out Player? player)
    {
        npc = null;
        player = null;

        NPC[]? npcs = engine.Npcs;
        Player[]? players = engine.Players;
        if (npcs is null || players is null ||
            (uint)npcIndex >= (uint)npcs.Length ||
            (uint)playerIndex >= (uint)players.Length)
        {
            return false;
        }

        NPC? candidateNpc = npcs[npcIndex];
        Player? candidatePlayer = players[playerIndex];
        if (candidateNpc is not { active: true } || candidatePlayer is not { active: true })
        {
            return false;
        }

        npc = candidateNpc;
        player = candidatePlayer;
        return true;
    }

    private bool TrySelectMessage(WeaponType weaponType, out CompiledCritMessage message)
    {
        Dictionary<WeaponType, CompiledCritMessage[]> table = _compiledMessages;
        if ((!table.TryGetValue(weaponType, out CompiledCritMessage[]? entries) || entries.Length == 0) &&
            (!table.TryGetValue(WeaponType.Melee, out entries) || entries.Length == 0))
        {
            message = default;
            return false;
        }

        message = entries[Random.Shared.Next(entries.Length)];
        return true;
    }

    private static void SendCombatText(
        IPluginContext context,
        IBoulderEngineAccess engine,
        CompiledCritMessage message,
        float worldX,
        float worldY)
    {
        void Dispatch() => engine.SendNetMessage(
            msgType: (int)PacketId.CreateCombatTextExtended,
            remoteClient: -1,
            ignoreClient: -1,
            text: NetworkText.FromLiteral(message.Text),
            number: message.PackedColor,
            number2: worldX,
            number3: worldY);

        if (context.Dispatcher?.IsMainThread != false)
        {
            Dispatch();
            return;
        }

        context.Server.RunOnMainThread(Dispatch);
    }

    private static WeaponType ClassifyWeapon(Item? item)
    {
        if (item is null || item.type <= 0)
        {
            return WeaponType.Melee;
        }

        // OTAPI 3.3.15 leaves ItemID.Sets.Explosives uninitialized (null) on dedicated servers.
        bool[]? explosivesSet = ItemID.Sets.Explosives;
        bool isExplosive = (explosivesSet is not null && (uint)item.type < (uint)explosivesSet.Length && explosivesSet[item.type]) ||
            IsKnownExplosiveItem(item.type);

        if (isExplosive)
        {
            return WeaponType.Explosive;
        }

        if (item.ranged)
        {
            return WeaponType.Ranged;
        }

        if (item.magic)
        {
            return WeaponType.Magic;
        }

        return WeaponType.Melee;
    }

    private static bool IsKnownExplosiveItem(int itemType) => itemType is
        ItemID.Bomb or
        ItemID.Dynamite or
        ItemID.Grenade or
        ItemID.StickyBomb or
        ItemID.Beenade or
        ItemID.StickyGrenade or
        ItemID.StickyDynamite or
        ItemID.BouncyBomb or
        ItemID.BouncyGrenade or
        ItemID.BombFish or
        ItemID.BouncyDynamite or
        ItemID.PartyGirlGrenade or
        ItemID.ScarabBomb or
        ItemID.WetBomb or
        ItemID.LavaBomb or
        ItemID.HoneyBomb or
        ItemID.DryBomb or
        ItemID.DirtBomb or
        ItemID.DirtStickyBomb or
        ItemID.DeadCellsSwarmGrenade or
        ItemID.FreezeBomb or
        ItemID.SuperBomb or
        ItemID.SuperStickyBomb;
}
