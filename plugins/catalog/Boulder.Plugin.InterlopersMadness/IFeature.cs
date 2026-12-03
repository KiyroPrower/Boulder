using Boulder.Sdk;
using Terraria;

namespace Boulder.Plugin.InterlopersMadness;

internal interface IFeature
{
    string Name { get; }

    bool Enabled { get; }

    void Reload(MadnessConfig config);

    void Tick(IBoulderPlayer player, Player nativePlayer)
    {
    }

    void Update(long tick)
    {
    }

    void PlayerLeft(int index)
    {
    }

    void Clear()
    {
    }
}
