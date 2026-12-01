using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Engine;

namespace Boulder.Example.WorldModification;

public sealed class WorldModificationPlugin : BoulderPluginBase
{
    private const ushort Stone = 1;
    private const ushort StoneWall = 1;
    private const byte Water = 0;
    private const int Width = 20;

    private IPluginContext? _context;

    public override PluginMetadata Metadata { get; } =
        new("boulder.example.world", "Example WorldModification", new Version(1, 0, 0), "Boulder Team");

    public override ValueTask OnEnableAsync(IPluginContext context, CancellationToken cancellationToken = default)
    {
        _context = context;
        context.RegisterCommands(this);
        return ValueTask.CompletedTask;
    }

    /// <summary>Builds a walled platform with a small pool. Returns the number of cells filled.</summary>
    public static int BuildPlatform(IWorld world, int x, int y)
    {
        int cells = world.FillRegion(x, y, Width, 1, Stone, sync: false);
        cells += world.FillRegion(x, y - 6, Width, 6, tileType: null, wallType: StoneWall, sync: false);
        for (int i = 1; i <= 4; i++)
        {
            world.SetLiquid(x + i, y - 1, 255, Water, sync: false);
        }

        world.SyncSectionToAll(x, y - 6, Width, 7);
        return cells;
    }

    [Command("platform", Permission = "boulder.example.world", PlayerOnly = true,
        Description = "Builds a stone platform below you.", Usage = "/platform")]
    public void Platform(CommandContext ctx)
    {
        if (_context?.Server.World is not { } world || ctx.Player is not { } player)
        {
            ctx.ReplyError("The world is not available.");
            return;
        }

        int x = player.TileX - Width / 2;
        int y = player.TileY + 3;
        _context.Server.RunOnMainThread(() => ctx.ReplySuccess($"Filled {BuildPlatform(world, x, y)} cell(s)."));
    }
}
