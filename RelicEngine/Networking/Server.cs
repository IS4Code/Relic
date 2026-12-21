using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using RelicEngine.Resources;

namespace RelicEngine.Networking;

public class Server(IPEndPoint bindEndPoint)
{
    readonly TcpListener listener = new(bindEndPoint);
    readonly List<Session> sessions = new();
    int lastPeerId;

    // Shared by all peers, for the random device
    public int Seed { get; } = Random.Shared.Next();

    public Session[] Sessions {
        get {
            lock(sessions)
            {
                return sessions.ToArray();
            }
        }
    }

    private Session CreateSession(TcpClient client)
    {
        client.NoDelay = true;
        // Server is 0, clients follow in sequence
        var session = new Session(client, checked((ushort)Interlocked.Increment(ref lastPeerId)), Seed);
        lock(sessions)
        {
            sessions.Add(session);
        }
        return session;
    }

    internal void Remove(Session session)
    {
        lock(sessions)
        {
            sessions.Remove(session);
        }
        session.Close();
    }

    public async Task WaitForPeers(int count)
    {
        while(Sessions.Length < count)
        {
            await Task.Delay(50);
        }
    }

    public async Task Run()
    {
        listener.Start();
        while(await listener.AcceptTcpClientAsync() is var client)
        {
            var session = CreateSession(client);

            Handle();
            async void Handle()
            {
                try
                {
                    await session.Run(CancellationToken.None);
                }
                catch(Exception e)
                {
                    Console.WriteLine(e);
                }
                finally
                {
                    Remove(session);
                }
            }
        }
    }
}

public class Session
{
    readonly TcpClient client;
    readonly NetworkStream stream;
    readonly ushort peerId;
    readonly byte[] sendBuffer = new byte[4 + 2 * UInt16.MaxValue];

    public ushort PeerId => peerId;

    internal Session(TcpClient client, ushort peerId, int seed)
    {
        this.client = client;
        this.peerId = peerId;
        stream = client.GetStream();

        // PeerID and seed, written before any frame
        Span<byte> id = stackalloc byte[6];
        BitConverter.TryWriteBytes(id, peerId);
        BitConverter.TryWriteBytes(id.Slice(2), seed);
        stream.Write(id);
    }

    internal void Close()
    {
        client.Close();
    }

    internal async Task Run(CancellationToken cancellationToken)
    {
        var buffer = new byte[2 * UInt16.MaxValue];

        while(true)
        {
            // Number of keys
            await stream.ReadExactlyAsync(buffer.AsMemory(0, 2), cancellationToken);

            int length = BitConverter.ToUInt16(buffer, 0);

            if(length > 0)
            {
                // Keys data
                await stream.ReadExactlyAsync(buffer.AsMemory(0, 2 * length), cancellationToken);
                OnUpdate(MemoryMarshal.Cast<byte, ushort>(buffer.AsSpan(0, 2 * length)));
            }
            else
            {
                OnUpdate(ReadOnlySpan<ushort>.Empty);
            }
        }
    }

    readonly KeyboardResource keyboardCache = new();
    private void OnUpdate(ReadOnlySpan<ushort> keys)
    {
        lock(keyboardCache)
        {
            keyboardCache.Switch(keys);
        }
    }

    public int GetState(KeyboardResource keyboard, Span<ushort> keyIndices)
    {
        lock(keyboardCache)
        {
            var changed = keyboard.GetSwitched(keyboardCache, keyIndices);
            keyboard.Update(keyboardCache);
            return changed;
        }
    }

    public void Synchronize(ushort peerId, ReadOnlySpan<ushort> keyIndices)
    {
        // One write per packet
        var packet = sendBuffer.AsSpan();
        BitConverter.TryWriteBytes(packet, peerId);
        BitConverter.TryWriteBytes(packet.Slice(2), checked((ushort)keyIndices.Length));
        MemoryMarshal.Cast<ushort, byte>(keyIndices).CopyTo(packet.Slice(4));
        stream.Write(packet.Slice(0, 4 + 2 * keyIndices.Length));
    }
}
