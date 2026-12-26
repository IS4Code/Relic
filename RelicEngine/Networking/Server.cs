using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using RelicEngine.Execution;
using RelicEngine.Media;
using RelicEngine.Resources;
using RelicEngine.Storage;

namespace RelicEngine.Networking;

public sealed class Server : NetworkSession
{
    readonly TcpListener listener;
    readonly Guid appId;
    readonly bool dedicated;
    readonly CancellationTokenSource cancellation = new();
    readonly List<ServerConnection> pending = new();
    readonly SemaphoreSlim validated = new(0);
    // Game thread only
    readonly List<ServerConnection> players = new();
    bool waiting = true;
    readonly ushort[] switched = new ushort[KeyboardResource.DefaultLength];

    public Server(IPEndPoint endPoint, Guid appId, bool dedicated)
    {
        this.appId = appId;
        this.dedicated = dedicated;
        if(!dedicated)
        {
            LocalPeerId = 0;
            SetPeers([0]);
        }
        listener = new(endPoint);
        listener.Start();
        _ = Accept();
    }

    public IPEndPoint LocalEndPoint => (IPEndPoint)listener.LocalEndpoint;

    public override bool IsClosed => cancellation.IsCancellationRequested;

    private async Task Accept()
    {
        try
        {
            while(true)
            {
                var client = await listener.AcceptTcpClientAsync(cancellation.Token);
                client.NoDelay = true;
                var connection = new ServerConnection(client, appId, () => validated.Release());
                lock(pending)
                {
                    pending.Add(connection);
                }
                connection.Start(cancellation.Token);
            }
        }
        catch(Exception e) when(e is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Stopped
        }
    }

    internal override bool Synchronize(Fiber fiber)
    {
        var used = new HashSet<int>(Peers);

        players.RemoveAll(player => {
            if(!player.IsClosed)
            {
                return false;
            }
            player.Dispose();
            return true;
        });

        // Wait for a player
        if(dedicated && players.Count == 0 && waiting)
        {
            var application = fiber.Application;
            using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token, application?.CancellationToken ?? CancellationToken.None);
            try
            {
                while(!HasValidated())
                {
                    if(!validated.Wait(application?.WaitTimeout ?? Timeout.Infinite, stopping.Token))
                    {
                        application?.DoEvents();
                    }
                }
            }
            catch(OperationCanceledException)
            {
                return false;
            }
        }

        // Assign first empty slot
        var joined = new List<ServerConnection>();
        lock(pending)
        {
            pending.RemoveAll(connection => {
                if(connection.IsClosed)
                {
                    connection.Dispose();
                    return true;
                }
                return false;
            });
            foreach(var connection in pending.Where(connection => connection.IsValidated).ToList())
            {
                int slot = 0;
                while(used.Contains(slot))
                {
                    slot++;
                }
                if(slot > MaxPeerId)
                {
                    break;
                }
                used.Add(slot);
                connection.PeerId = slot;
                pending.Remove(connection);
                players.Add(connection);
                joined.Add(connection);
            }
        }

        var peers = players.Select(player => player.PeerId);
        if(!dedicated)
        {
            peers = peers.Append(0);
        }
        bool changed = SetPeers(peers);
        if(changed)
        {
            fiber.Memory.RefreshSize();
        }
        waiting = players.Count == 0;

        // Keys switched in this update
        var keys = new MemoryStream();
        using(var writer = keys.CreateWriter(true))
        {
            if(!dedicated && fiber.InputSystem?.Keyboard is KeyboardResource input)
            {
                var keyboard = GetKeyboard(0);
                int count = keyboard.GetSwitched<ushort>(input, switched);
                keyboard.Switch<ushort>(switched.AsSpan(0, count));
                WriteKeys(writer, 0, switched.AsSpan(0, count));
            }
            foreach(var player in players)
            {
                // At most one client frame per player
                if(player.TryTakeKeys(out var packet))
                {
                    GetKeyboard(player.PeerId).Switch<ushort>(packet);
                    WriteKeys(writer, player.PeerId, packet);
                }
            }
        }

        // Send unsaved keys to newcomers
        byte[]? unsaved = null;
        foreach(var player in players)
        {
            bool newcomer = joined.Contains(player);
            if(newcomer)
            {
                unsaved ??= GetUnsavedKeys(fiber);
            }
            player.Send(fiber, Peers, newcomer, changed || newcomer, newcomer ? unsaved! : keys.ToArray());
        }
        return true;
    }

    private byte[] GetUnsavedKeys(Fiber fiber)
    {
        var saved = fiber.Memory.RegisteredResources.ToHashSet();
        var keys = new MemoryStream();
        using(var writer = keys.CreateWriter(true))
        {
            Span<bool> state = stackalloc bool[KeyboardResource.DefaultLength];
            foreach(var peer in Peers)
            {
                var keyboard = GetKeyboard(peer);
                if(saved.Contains(keyboard))
                {
                    continue;
                }
                // Switched from the cleared state
                keyboard.Read(state);
                int count = 0;
                for(int i = 0; i < keyboard.Length; i++)
                {
                    if(state[i])
                    {
                        switched[count++] = (ushort)i;
                    }
                }
                WriteKeys(writer, peer, switched.AsSpan(0, count));
            }
        }
        return keys.ToArray();
    }

    private static void WriteKeys(BinaryWriter writer, int peer, ReadOnlySpan<ushort> keys)
    {
        if(keys.IsEmpty)
        {
            return;
        }
        var copy = keys.ToArray();
        writer.WriteRecord(RecordType.Keys, writer => {
            writer.Write7BitEncodedInt(peer);
            writer.Write7BitEncodedInt(copy.Length);
            foreach(var key in copy)
            {
                writer.Write7BitEncodedInt(key);
            }
        });
    }

    private bool HasValidated()
    {
        lock(pending)
        {
            return pending.Any(connection => connection.IsValidated && !connection.IsClosed);
        }
    }

    public override void Dispose()
    {
        if(cancellation.IsCancellationRequested)
        {
            return;
        }
        foreach(var player in players)
        {
            player.Dispose();
        }
        players.Clear();
        cancellation.Cancel();
        listener.Stop();
        lock(pending)
        {
            foreach(var connection in pending)
            {
                connection.Dispose();
            }
            pending.Clear();
        }
    }
}

internal sealed class ServerConnection(TcpClient client, Guid appId, Action onValidated) : SnapshotEncoder, IDisposable
{
    readonly NetworkStream stream = client.GetStream();
    readonly ConcurrentQueue<ushort[]> keys = new();
    readonly ConcurrentQueue<byte[]> sends = new();
    readonly SemaphoreSlim sendsAvailable = new(0);
    int unsent;
    volatile bool validated, closed;

    IReadOnlyCollection<int> peers = [];
    bool sendPeers;
    byte[] keyRecords = [];

    public int PeerId { get; set; } = -1;
    public bool IsValidated => validated;
    public bool IsClosed => closed;

    public void Start(CancellationToken cancellationToken)
    {
        _ = Receive(cancellationToken);
        _ = SendAll(cancellationToken);
    }

    private async Task Receive(CancellationToken cancellationToken)
    {
        try
        {
            var buffer = new byte[2 * UInt16.MaxValue];
            await stream.ReadExactlyAsync(buffer.AsMemory(0, Protocol.GuidSize), cancellationToken);
            if(new Guid(buffer.AsSpan(0, Protocol.GuidSize)) != appId)
            {
                return;
            }
            validated = true;
            onValidated();
            while(true)
            {
                // Number of keys
                await stream.ReadExactlyAsync(buffer.AsMemory(0, 2), cancellationToken);
                int count = BinaryPrimitives.ReadUInt16LittleEndian(buffer);
                await stream.ReadExactlyAsync(buffer.AsMemory(0, 2 * count), cancellationToken);
                var packet = new ushort[count];
                for(int i = 0; i < count; i++)
                {
                    packet[i] = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(2 * i));
                }
                if(keys.Count >= Protocol.MaxQueuedFrames)
                {
                    // Flooding
                    return;
                }
                keys.Enqueue(packet);
            }
        }
        catch(Exception e) when(e is IOException or EndOfStreamException or OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Disconnected
        }
        finally
        {
            closed = true;
        }
    }

    private async Task SendAll(CancellationToken cancellationToken)
    {
        try
        {
            while(true)
            {
                await sendsAvailable.WaitAsync(cancellationToken);
                if(sends.TryDequeue(out var data))
                {
                    await stream.WriteAsync(data, cancellationToken);
                    Interlocked.Decrement(ref unsent);
                }
            }
        }
        catch(Exception e) when(e is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
        {
            closed = true;
        }
    }

    public bool TryTakeKeys(out ushort[] packet)
    {
        return keys.TryDequeue(out packet!);
    }

    public void Send(Fiber fiber, IReadOnlyCollection<int> peers, bool snapshot, bool sendPeers, byte[] keys)
    {
        this.peers = peers;
        this.sendPeers = sendPeers;
        keyRecords = keys;
        var buffer = new MemoryStream();
        using(var writer = buffer.CreateWriter(true))
        {
            Write(writer, snapshot ? fiber : null);
        }
        Interlocked.Increment(ref unsent);
        sends.Enqueue(buffer.ToArray());
        sendsAvailable.Release();
    }

    protected override void WriteUpdate(BinaryWriter writer)
    {
        if(sendPeers)
        {
            writer.WriteRecord(RecordType.Peer, writer => {
                writer.Write7BitEncodedInt(PeerId);
                writer.Write7BitEncodedInt(peers.Count);
                foreach(var peer in peers)
                {
                    writer.Write7BitEncodedInt(peer);
                }
            });
        }
        writer.Write(keyRecords);
    }

    public void Dispose()
    {
        SpinWait.SpinUntil(() => closed || Volatile.Read(ref unsent) == 0, Protocol.FlushTimeout);
        closed = true;
        client.Close();
    }
}
