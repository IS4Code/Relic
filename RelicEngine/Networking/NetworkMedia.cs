using System;
using System.Collections.Generic;
using RelicEngine.Media;
using RelicEngine.Resources;

namespace RelicEngine.Networking;

public abstract class NetworkMedia : IGraphicsSystem, IInputSystem, IAudioSystem
{
    readonly IGraphicsSystem graphics;
    readonly IAudioSystem audio;
    readonly KeyboardResource localKeyboard;
    readonly Dictionary<int, KeyboardResource> keyboards = new();
    bool[] localKeys = Array.Empty<bool>();

    private protected NetworkMedia(IGraphicsSystem graphics, IInputSystem input, IAudioSystem audio, ushort localPeerId)
    {
        this.graphics = graphics;
        this.audio = audio;
        localKeyboard = input.Keyboard as KeyboardResource ?? throw new ArgumentException("The input system must provide a KeyboardResource.", nameof(input));
        LocalPeerId = localPeerId;
    }

    public ushort LocalPeerId { get; }
    public bool IsClosed { get; private set; }

    public Resource? Screen => GetScreen(0);
    public Resource? Keyboard => GetKeyboard(0);
    public Resource? Waves => GetWaves(0);

    public float Volume {
        get => audio.Volume;
        set => audio.Volume = value;
    }

    // Own screen and waves are the local ones
    public Resource? GetScreen(int peerId) => graphics.GetScreen(peerId == LocalPeerId ? 0 : peerId);

    public Resource? GetWaves(int peerId) => audio.GetWaves(peerId == LocalPeerId ? 0 : peerId);

    public Resource? GetKeyboard(int peerId) => peerId is >= 0 and <= UInt16.MaxValue ? GetPeerKeyboard(peerId) : null;

    private protected KeyboardResource GetPeerKeyboard(int peerId)
    {
        if(!keyboards.TryGetValue(peerId, out var keyboard))
        {
            keyboards[peerId] = keyboard = new();
        }
        return keyboard;
    }

    private protected ReadOnlySpan<bool> ReadLocalKeys()
    {
        if(localKeys.Length != localKeyboard.Length)
        {
            localKeys = new bool[localKeyboard.Length];
        }
        localKeyboard.Read(localKeys);
        return localKeys;
    }

    public bool Initialize(int fps, int width, int height, int aspectX, int aspectY) => graphics.Initialize(fps, width, height, aspectX, aspectY);

    public bool Initialize(int sampleRate) => audio.Initialize(sampleRate);

    public bool Present()
    {
        if(IsClosed || !graphics.Present() || !Synchronize())
        {
            IsClosed = true;
            return false;
        }
        return true;
    }

    private protected abstract bool Synchronize();
}

public sealed class ServerMedia(IGraphicsSystem graphics, IInputSystem input, IAudioSystem audio, Server server) : NetworkMedia(graphics, input, audio, 0)
{
    readonly ushort[] indices = new ushort[UInt16.MaxValue];

    private protected override bool Synchronize()
    {
        var sessions = server.Sessions;

        // Peers' changes first
        foreach(var session in sessions)
        {
            int changed = session.GetState(GetPeerKeyboard(session.PeerId), indices);
            if(changed > 0)
            {
                Broadcast(sessions, session.PeerId, indices.AsSpan(0, changed));
            }
        }

        // Own changes last, always sent, marks the end of the frame
        var keyboard = GetPeerKeyboard(0);
        var localKeys = ReadLocalKeys();
        int ownChanged = keyboard.GetSwitched(localKeys, indices.AsSpan());
        keyboard.Update(localKeys);
        Broadcast(sessions, 0, indices.AsSpan(0, ownChanged));
        return true;
    }

    private void Broadcast(Session[] sessions, ushort peerId, ReadOnlySpan<ushort> keyIndices)
    {
        foreach(var session in sessions)
        {
            try
            {
                session.Synchronize(peerId, keyIndices);
            }
            catch(Exception)
            {
                // Disconnected
                server.Remove(session);
            }
        }
    }
}

public sealed class ClientMedia(IGraphicsSystem graphics, IInputSystem input, IAudioSystem audio, Client client) : NetworkMedia(graphics, input, audio, client.PeerId)
{
    private protected override bool Synchronize()
    {
        try
        {
            client.Update(ReadLocalKeys());
        }
        catch(Exception)
        {
            // Disconnected
            return false;
        }
        return client.NextFrame(peerId => GetPeerKeyboard(peerId));
    }
}
