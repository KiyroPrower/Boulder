using System.Collections.Concurrent;
using System.Net.Sockets;

namespace Boulder.EventLab;

/// <summary>
/// A scripted protocol peer over real TCP. It is not a Terraria client: it proves what the server decodes,
/// enforces and sends back, never how the game reacts to it.
/// </summary>
internal sealed class LabBot : IDisposable
{
    private readonly TcpClient _tcp = new();
    private readonly ConcurrentQueue<(byte Id, byte[] Payload)> _received = new();
    private NetworkStream _stream = null!;
    private volatile bool _closed;

    public LabBot(string name) => Name = name;

    public string Name { get; }
    public int Slot { get; private set; } = -1;
    public bool Closed => _closed;
    public (byte Id, byte[] Payload)[] Received => _received.ToArray();

    public void Forget()
    {
        while (_received.TryDequeue(out _))
        {
        }
    }

    public bool Got(byte id, Func<byte[], bool>? match = null) =>
        _received.Any(p => p.Id == id && (match is null || match(p.Payload)));

    public byte[]? Last(byte id) => _received.LastOrDefault(p => p.Id == id).Payload;

    public async Task ConnectAsync(int port)
    {
        await _tcp.ConnectAsync("127.0.0.1", port);
        _stream = _tcp.GetStream();
        _ = Task.Run(ReadLoopAsync);
    }

    /// <summary>The shortest handshake the server (and TShock) accepts, up to the spawn packet.</summary>
    public async Task<bool> JoinAsync(int port, int release)
    {
        await ConnectAsync(port);
        Send(1, w => w.Write($"Terraria{release}"));
        if (!await WaitAsync(() => Got(3) || _closed, 8000) || !Got(3))
        {
            return false;
        }

        Slot = Last(3)![0];
        byte slot = (byte)Slot;
        Send(4, w =>
        {
            w.Write(slot);
            w.Write((byte)0);   // skin
            w.Write((byte)1);   // voice
            w.Write(0f);        // pitch
            w.Write((byte)1);   // hair
            w.Write(Name);
            w.Write((byte)0);   // hair dye
            w.Write((ushort)0); // hidden accessories
            w.Write((byte)0);   // hidden misc
            w.Write(Enumerable.Repeat((byte)100, 21).ToArray()); // seven RGB colours
            w.Write(new byte[3]); // difficulty and consumable flags
        });
        Send(68, w => w.Write($"b0b0b0b0-1111-4222-8333-{(uint)Name.GetHashCode():x12}"));
        Send(16, w =>
        {
            w.Write(slot);
            w.Write((short)400);
            w.Write((short)400);
        });
        Send(42, w =>
        {
            w.Write(slot);
            w.Write((short)200);
            w.Write((short)200);
        });
        Send(50, w =>
        {
            w.Write(slot);
            w.Write((ushort)0);
        });
        Send(6);
        await Task.Delay(900);
        Send(8, w =>
        {
            w.Write(-1);
            w.Write(-1);
            w.Write((byte)0);
        });
        await Task.Delay(2500);
        Spawn(context: 1);
        await Task.Delay(1500);
        return !_closed;
    }

    public void Spawn(byte context, short x = -1, short y = -1) => Send(12, w =>
    {
        w.Write((byte)Slot);
        w.Write(x);
        w.Write(y);
        w.Write(0);          // respawn timer
        w.Write((short)0);   // PvE deaths
        w.Write((short)0);   // PvP deaths
        w.Write((byte)0);    // team
        w.Write(context);
    });

    public void Send(byte packetId, Action<BinaryWriter>? body = null)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write((ushort)0);
        writer.Write(packetId);
        body?.Invoke(writer);
        writer.Flush();
        byte[] frame = buffer.ToArray();
        frame[0] = (byte)frame.Length;
        frame[1] = (byte)(frame.Length >> 8);
        try
        {
            _stream.Write(frame, 0, frame.Length);
        }
        catch (IOException)
        {
            _closed = true;
        }
        catch (ObjectDisposedException)
        {
            _closed = true;
        }
    }

    private async Task ReadLoopAsync()
    {
        var header = new byte[2];
        try
        {
            while (true)
            {
                await _stream.ReadExactlyAsync(header);
                int length = header[0] | (header[1] << 8);
                if (length < 3)
                {
                    break;
                }

                var rest = new byte[length - 2];
                await _stream.ReadExactlyAsync(rest);
                _received.Enqueue((rest[0], rest[1..]));
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException or SocketException)
        {
        }

        _closed = true;
    }

    public static async Task<bool> WaitAsync(Func<bool> condition, int timeoutMs)
    {
        for (int waited = 0; waited < timeoutMs; waited += 25)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(25);
        }

        return condition();
    }

    public void Dispose()
    {
        _closed = true;
        _tcp.Dispose();
    }
}
