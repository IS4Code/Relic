using System;
using System.Collections.Generic;
using RelicEngine.Execution;
using RelicEngine.Resources;

namespace RelicEngine.Networking;

public abstract class NetworkSession : IDisposable
{
    public const int MaxPeerId = UInt16.MaxValue;

    SortedSet<int> peers = new();
    readonly Dictionary<int, KeyboardResource> keyboards = new();

    private protected NetworkSession()
    {

    }

    public int? LocalPeerId { get; internal set; }

    public IReadOnlySet<int> Peers => peers;

    public event Action? PeersChanged;

    public abstract bool IsClosed { get; }

    public KeyboardResource GetKeyboard(int peerId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(peerId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(peerId, MaxPeerId);
        if(!keyboards.TryGetValue(peerId, out var keyboard))
        {
            keyboards[peerId] = keyboard = new() { Active = peers.Contains(peerId) };
        }
        return keyboard;
    }

    internal bool SetPeers(IEnumerable<int> ids)
    {
        var next = new SortedSet<int>(ids);
        if(next.SetEquals(peers))
        {
            return false;
        }
        foreach(var (id, keyboard) in keyboards)
        {
            if(peers.Contains(id) != next.Contains(id))
            {
                keyboard.Active = next.Contains(id);
            }
        }
        peers = next;
        PeersChanged?.Invoke();
        return true;
    }

    internal abstract bool Synchronize(Fiber fiber);

    public abstract void Dispose();
}

internal static class Protocol
{
    public const int MaxQueuedFrames = 1024;

    public const int GuidSize = 16;

    public static readonly System.TimeSpan FlushTimeout = System.TimeSpan.FromSeconds(1);
}
