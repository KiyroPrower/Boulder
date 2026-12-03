using Boulder.Sdk;
using Terraria;

namespace Boulder.Plugin.InterlopersMadness;

public readonly record struct BuffGrant(int BuffId, int DurationTicks);

public static class RefreshPolicy
{
    public const int ConfirmGraceTicks = 60;

    public static bool ShouldSend(
        bool known,
        long now,
        long expiresAt,
        long sentAt,
        int duration,
        int leeway,
        bool clientHasBuff)
    {
        if (!known)
        {
            return true;
        }

        int margin = Math.Min(leeway, duration / 2);
        if (now >= expiresAt - margin)
        {
            return true;
        }

        return !clientHasBuff && now - sentAt >= ConfirmGraceTicks;
    }
}

internal sealed class BuffTracker
{
    private readonly record struct Sent(long ExpiresAt, long SentAt);

    private readonly Dictionary<int, Sent>?[] _sent = new Dictionary<int, Sent>[256];

    public long Now { get; set; }

    public int LeewayTicks { get; set; } = 15;

    public void Ensure(IBoulderPlayer player, Player nativePlayer, int buffId, int durationTicks)
    {
        int index = player.Index;
        if ((uint)index >= (uint)_sent.Length)
        {
            return;
        }

        Dictionary<int, Sent> map = _sent[index] ??= new Dictionary<int, Sent>();
        bool known = map.TryGetValue(buffId, out Sent previous);
        if (RefreshPolicy.ShouldSend(
            known,
            Now,
            previous.ExpiresAt,
            previous.SentAt,
            durationTicks,
            LeewayTicks,
            HasBuff(nativePlayer, buffId)))
        {
            player.AddBuff(buffId, durationTicks);
            map[buffId] = new Sent(Now + durationTicks, Now);
        }
    }

    public void Clear(int index)
    {
        if ((uint)index < (uint)_sent.Length)
        {
            _sent[index]?.Clear();
        }
    }

    public void ClearAll()
    {
        Array.Clear(_sent);
    }

    private static bool HasBuff(Player nativePlayer, int buffId)
    {
        int[] buffTypes = nativePlayer.buffType;
        for (int i = 0; i < buffTypes.Length; i++)
        {
            if (buffTypes[i] == buffId)
            {
                return true;
            }
        }

        return false;
    }
}
