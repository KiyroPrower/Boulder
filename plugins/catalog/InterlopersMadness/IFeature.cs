using Boulder.Sdk;
using Terraria;

namespace InterlopersMadness;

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
