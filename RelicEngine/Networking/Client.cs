using System;
using System.Buffers;
using System.IO;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using RelicEngine.Resources;

namespace RelicEngine.Networking;

public class Client
{
    readonly TcpClient client;
    readonly NetworkStream stream;

    public ushort PeerId { get; }
    public int Seed { get; }

    private Client(TcpClient client, NetworkStream stream, ushort peerId, int seed)
    {
        this.client = client;
        this.stream = stream;
        PeerId = peerId;
        Seed = seed;
    }

    public static async Task<Client> Connect(IPEndPoint serverEndPoint)
    {
        var client = new TcpClient();
        client.NoDelay = true;
        await client.ConnectAsync(serverEndPoint);
        var stream = client.GetStream();
        var pool = ArrayPool<byte>.Shared;
        var rented = pool.Rent(6);
        try
        {
            await stream.ReadExactlyAsync(rented.AsMemory(0, 6));
            return new(client, stream, BitConverter.ToUInt16(rented, 0), BitConverter.ToInt32(rented, 2));
        }
        finally
        {
            pool.Return(rented);
        }
    }

    readonly KeyboardResource keyboard = new();
    readonly Queue<List<(ushort PeerId, ushort[] Keys)>> frames = new();
    readonly SemaphoreSlim available = new(0);
    List<(ushort PeerId, ushort[] Keys)> pending = new();
    bool closed;

    public void Update(ReadOnlySpan<bool> keyState)
    {
        Span<ushort> packet = stackalloc ushort[1 + UInt16.MaxValue];
        int length = keyboard.GetSwitched(keyState, packet.Slice(1));

        if(length > 0)
        {
            // Keys changed
            packet[0] = checked((ushort)length);
            stream.Write(MemoryMarshal.Cast<ushort, byte>(packet.Slice(0, 1 + length)));
        }
        keyboard.Update(keyState);
    }

    public async Task Run(CancellationToken cancellationToken)
    {
        try
        {
            await Receive(cancellationToken);
        }
        finally
        {
            lock(frames)
            {
                closed = true;
            }
            available.Release();
        }
    }

    private async Task Receive(CancellationToken cancellationToken)
    {
        var buffer = new byte[2 * UInt16.MaxValue];

        while(true)
        {
            // PeerID + number of keys
            await stream.ReadExactlyAsync(buffer.AsMemory(0, 4), cancellationToken);

            ushort peerId = BitConverter.ToUInt16(buffer, 0);
            int length = BitConverter.ToUInt16(buffer, 2);

            if(length > 0)
            {
                // Keys data
                await stream.ReadExactlyAsync(buffer.AsMemory(0, 2 * length), cancellationToken);
                OnUpdate(peerId, MemoryMarshal.Cast<byte, ushort>(buffer.AsSpan(0, 2 * length)));
            }
            else
            {
                OnUpdate(peerId, ReadOnlySpan<ushort>.Empty);
            }
        }
    }

    private void OnUpdate(ushort peerId, ReadOnlySpan<ushort> keyIndices)
    {
        pending.Add((peerId, keyIndices.ToArray()));

        if(peerId == 0)
        {
            OnFrame();
        }
    }

    private void OnFrame()
    {
        lock(frames)
        {
            frames.Enqueue(pending);
        }
        pending = new();
        available.Release();
    }

    public bool NextFrame(Func<ushort, KeyboardResource> getKeyboard)
    {
        while(true)
        {
            List<(ushort PeerId, ushort[] Keys)>? frame;
            lock(frames)
            {
                if(!frames.TryDequeue(out frame) && closed)
                {
                    return false;
                }
            }
            if(frame != null)
            {
                foreach(var (peerId, keys) in frame)
                {
                    getKeyboard(peerId).Switch<ushort>(keys);
                }
                return true;
            }
            available.Wait();
        }
    }
}
