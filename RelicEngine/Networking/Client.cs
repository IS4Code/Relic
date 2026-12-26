using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using RelicEngine.Execution;
using RelicEngine.Resources;
using RelicEngine.Storage;

namespace RelicEngine.Networking;

public sealed class Client : NetworkSession
{
    readonly TcpClient client = new() { NoDelay = true };
    readonly Task connecting;
    // Last local state sent
    readonly KeyboardResource sent = new();
    readonly ushort[] switched = new ushort[KeyboardResource.DefaultLength];
    ClientConnection? connection;
    bool closed;

    public Client(IPEndPoint endPoint, Guid appId)
    {
        connecting = Connect(endPoint, appId);
    }

    private async Task Connect(IPEndPoint endPoint, Guid appId)
    {
        await client.ConnectAsync(endPoint);
        await client.GetStream().WriteAsync(appId.ToByteArray());
    }

    public override bool IsClosed => closed;

    internal override bool Synchronize(Fiber fiber)
    {
        if(closed)
        {
            return false;
        }
        try
        {
            connecting.GetAwaiter().GetResult();
            var stream = client.GetStream();
            connection ??= new(fiber, this);
            if(connection.Joined && fiber.InputSystem?.Keyboard is KeyboardResource input)
            {
                SendKeys(stream, input);
            }
            // Blocks until the server frame
            using var reader = stream.CreateReader(true);
            connection.Read(reader);
            return true;
        }
        catch(Exception e) when(e is IOException or EndOfStreamException or SocketException or ObjectDisposedException or InvalidDataException)
        {
            closed = true;
            return false;
        }
    }

    private void SendKeys(NetworkStream stream, KeyboardResource keys)
    {
        int count = sent.GetSwitched<ushort>(keys, switched);
        if(count == 0)
        {
            return;
        }
        sent.Update(keys);
        // One client frame per packet
        var packet = new byte[2 + 2 * count];
        BinaryPrimitives.WriteUInt16LittleEndian(packet, (ushort)count);
        for(int i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2 + 2 * i), switched[i]);
        }
        stream.Write(packet);
    }

    public override void Dispose()
    {
        closed = true;
        client.Close();
    }
}

internal sealed class ClientConnection(Fiber fiber, Client client) : SnapshotDecoder(fiber)
{
    readonly List<(int Peer, ushort[] Keys)> keys = new();
    bool peersChanged;

    public bool Joined { get; private set; }

    protected override bool ReadRecord(RecordType type, BinaryReader reader)
    {
        switch(type)
        {
            case RecordType.Peer:
                int local = reader.ReadCount();
                var peers = new int[reader.ReadCount()];
                for(int i = 0; i < peers.Length; i++)
                {
                    peers[i] = reader.ReadCount();
                }
                client.LocalPeerId = local;
                client.SetPeers(peers);
                peersChanged = true;
                Joined = true;
                return true;
            case RecordType.Keys:
                int peer = reader.ReadCount();
                var switched = new ushort[reader.ReadCount()];
                for(int i = 0; i < switched.Length; i++)
                {
                    switched[i] = checked((ushort)reader.ReadCount());
                }
                keys.Add((peer, switched));
                return true;
        }
        return false;
    }

    protected override void Updated()
    {
        foreach(var (peer, switched) in keys)
        {
            client.GetKeyboard(peer).Switch<ushort>(switched);
        }
        keys.Clear();
        if(peersChanged)
        {
            Fiber.Memory.RefreshSize();
            peersChanged = false;
        }
    }
}
