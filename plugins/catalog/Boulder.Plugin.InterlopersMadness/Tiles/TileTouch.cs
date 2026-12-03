using Boulder.Engine.Api;
using Terraria;

namespace Boulder.Plugin.InterlopersMadness;

internal static class TileTouch
{
    public static int TypeAt(IBoulderEngineAccess engine, int x, int y)
    {
        ITile? tile = engine.Tiles.GetTile(x, y);
        return tile is not null && tile.active() ? tile.type : -1;
    }

    public static bool Find(
        IBoulderEngineAccess engine,
        Player nativePlayer,
        int marginPixels,
        Func<int, bool> match,
        out int tileX,
        out int tileY)
    {
        int minX = (int)Math.Floor((nativePlayer.position.X - marginPixels) / 16f);
        int maxX = (int)Math.Floor((nativePlayer.position.X + nativePlayer.width + marginPixels) / 16f);
        int minY = (int)Math.Floor((nativePlayer.position.Y - marginPixels) / 16f);
        int maxY = (int)Math.Floor((nativePlayer.position.Y + nativePlayer.height + marginPixels) / 16f);

        for (int x = minX; x <= maxX; x++)
        {
            for (int y = minY; y <= maxY; y++)
            {
                int type = TypeAt(engine, x, y);
                if (type >= 0 && match(type))
                {
                    tileX = x;
                    tileY = y;
                    return true;
                }
            }
        }

        tileX = 0;
        tileY = 0;
        return false;
    }
}
