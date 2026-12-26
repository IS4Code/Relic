using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using RelicEngine.Media;
using RelicEngine.Networking;
using RelicEngine.Resources;
using RelicEngine.Storage;
using static SDL3.SDL;

namespace RelicEngine.Sdl;

public sealed class SdlMedia(string title) : IGraphicsSystem, IInputSystem, IAudioSystem, IStorageSystem, IApplication, IDisposable
{
    static readonly PixelFormat format =
        BitConverter.IsLittleEndian
        ? PixelFormat.ABGR8888
        : PixelFormat.RGBA8888;

    IntPtr window, renderer, texture;
    int width, height, sampleRate;
    ulong framePeriod, nextFrame;
    ScreenResource? screen, localScreen;
    readonly KeyboardResource keyboard = new();
    readonly WavesResource waves = new();
    WavesResource? localWaves;
    readonly Dictionary<int, HeadlessScreenResource> peerScreens = new();
    readonly Dictionary<int, HeadlessWavesResource> peerWaves = new();
    readonly CancellationTokenSource closing = new();
    NetworkSession? network;

    public bool IsClosed { get; private set; }

    public bool Synchronized { get; set; } = true;

    public Resource? Screen => screen;
    public Resource? Keyboard => keyboard;
    public Resource? Waves => waves;

    public float Volume {
        get => waves.Volume;
        set {
            waves.Volume = value;
            if(localWaves is not null)
            {
                localWaves.Volume = value;
            }
        }
    }

    public int WaitTimeout => 10;

    public CancellationToken CancellationToken => closing.Token;

    public NetworkSession? Network {
        get => network;
        set {
            if(network is not null)
            {
                network.PeersChanged -= OnPeersChanged;
            }
            network = value;
            if(network is not null)
            {
                network.PeersChanged += OnPeersChanged;
            }
            OnPeersChanged();
        }
    }

    private int? LocalPeerId => network is null ? 0 : network.LocalPeerId;

    private bool IsPeer(int peerId) => network is null ? peerId == 0 : network.Peers.Contains(peerId);

    private void OnPeersChanged()
    {
        foreach(var (peerId, peer) in peerScreens)
        {
            if(peer.Active != IsPeer(peerId))
            {
                peer.Active = !peer.Active;
            }
        }
        foreach(var (peerId, peer) in peerWaves)
        {
            if(peer.Active != IsPeer(peerId))
            {
                peer.Active = !peer.Active;
            }
        }
    }

    public Resource? GetScreen(int peerId)
    {
        if(screen is null || peerId is < 0 or > NetworkSession.MaxPeerId)
        {
            return null;
        }
        if(peerId == LocalPeerId)
        {
            return localScreen ??= new(CreateSurface(width, height));
        }
        if(!peerScreens.TryGetValue(peerId, out var peerScreen))
        {
            peerScreens[peerId] = peerScreen = new(width, height) { Active = IsPeer(peerId) };
        }
        return peerScreen;
    }

    public Resource? GetWaves(int peerId)
    {
        if(peerId is < 0 or > NetworkSession.MaxPeerId)
        {
            return null;
        }
        if(peerId == LocalPeerId)
        {
            if(localWaves is null)
            {
                localWaves = new() { Volume = waves.Volume };
                localWaves.Initialize(sampleRate);
            }
            return localWaves;
        }
        if(!peerWaves.TryGetValue(peerId, out var peer))
        {
            peerWaves[peerId] = peer = new() { Active = IsPeer(peerId) };
            peer.Initialize(sampleRate);
        }
        return peer;
    }

    public bool Initialize(int fps, int width, int height, int aspectX, int aspectY)
    {
        if(IsClosed || fps <= 0 || width is <= 0 or > 8192 || height is <= 0 or > 8192 || aspectX <= 0 || aspectY <= 0)
        {
            return false;
        }
        if(window == IntPtr.Zero && (!Init(InitFlags.Video) || !CreateWindowAndRenderer(title, width, height, WindowFlags.Resizable, out window, out renderer)))
        {
            throw new InvalidOperationException($"SDL initialization failed: {GetError()}");
        }
        if(screen is null || (width, height) != (this.width, this.height))
        {
            IntPtr newTexture;
            if(
                (newTexture = CreateTexture(renderer, format, TextureAccess.Streaming, width, height)) == IntPtr.Zero ||
                !SetTextureScaleMode(newTexture, ScaleMode.Nearest) ||
                !SetTextureBlendMode(newTexture, BlendMode.None)
            )
            {
                throw new InvalidOperationException($"SDL initialization failed: {GetError()}");
            }
            if(screen is null)
            {
                screen = new(CreateSurface(width, height));
            }
            else
            {
                screen.SetSurface(CreateSurface(width, height));
                localScreen?.SetSurface(CreateSurface(width, height));
                DestroyTexture(texture);
            }
            foreach(var peerScreen in peerScreens.Values)
            {
                peerScreen.Resize(width, height);
            }
            (texture, this.width, this.height) = (newTexture, width, height);
        }

        // Smallest display size
        int units = Math.Max((width + aspectX - 1) / aspectX, (height + aspectY - 1) / aspectY);
        int displayWidth = checked(aspectX * units), displayHeight = checked(aspectY * units);
        bool square = (displayWidth, displayHeight) == (width, height);
        SetRenderLogicalPresentation(renderer, displayWidth, displayHeight, square ? RendererLogicalPresentation.IntegerScale : RendererLogicalPresentation.Letterbox);
        int scale = Math.Max(1, 960 / displayWidth);
        SetWindowSize(window, displayWidth * scale, displayHeight * scale);

        // Paced by time
        SetRenderVSync(renderer, 0);
        framePeriod = 1_000_000_000UL / (ulong)fps;
        nextFrame = 0;
        return true;
    }

    private static IntPtr CreateSurface(int width, int height)
    {
        var surface = SDL3.SDL.CreateSurface(width, height, format);
        if(surface == IntPtr.Zero)
        {
            throw new InvalidOperationException($"SDL initialization failed: {GetError()}");
        }
        return surface;
    }

    public bool Initialize(int sampleRate)
    {
        if(IsClosed || !waves.Initialize(sampleRate))
        {
            return false;
        }
        this.sampleRate = sampleRate;
        localWaves?.Initialize(sampleRate);
        foreach(var peer in peerWaves.Values)
        {
            peer.Initialize(sampleRate);
        }
        return true;
    }

    public bool Present()
    {
        if(IsClosed)
        {
            return false;
        }
        if(renderer == IntPtr.Zero)
        {
            return true;
        }
        // Own screen while bound
        (localScreen is { IsAcquired: true } ? localScreen : screen!).Upload(texture);
        RenderClear(renderer);
        RenderTexture(renderer, texture, IntPtr.Zero, IntPtr.Zero);
        RenderPresent(renderer);
        if(Synchronized)
        {
            var now = GetTicksNS();
            if(now < nextFrame)
            {
                DelayPrecise(nextFrame - now);
                nextFrame += framePeriod;
            }
            else
            {
                // Late frames don't accumulate
                nextFrame = now + framePeriod;
            }
        }
        DoEvents();
        keyboard.Update(GetKeyboardState(out _));
        return !IsClosed;
    }

    public void DoEvents()
    {
        while(PollEvent(out var e))
        {
            if((EventType)e.Type == EventType.Quit)
            {
                IsClosed = true;
                closing.Cancel();
            }
        }
    }

    public Stream? CreateSave()
    {
        if(PickFile(true) is not { } path)
        {
            return null;
        }
        if(!Path.HasExtension(path))
        {
            path += "." + Savegame.Extension;
        }
        return File.Create(path);
    }

    public Stream? OpenSave()
    {
        return PickFile(false) is { } path ? File.OpenRead(path) : null;
    }

    private string? PickFile(bool save)
    {
        if(IsClosed)
        {
            return null;
        }

        string? path = null;

        using var finished = new ManualResetEventSlim();
        DialogFileCallback callback = (userdata, files, filter) => {
            if(files != IntPtr.Zero && Marshal.ReadIntPtr(files) is var first && first != IntPtr.Zero)
            {
                path = Marshal.PtrToStringUTF8(first);
            }
            finished.Set();
        };

        using var filter = new DialogFileFilter("Relic savegame", Savegame.Extension);
        var filters = new[] { filter };
        if(save)
        {
            ShowSaveFileDialog(callback, IntPtr.Zero, window, filters, filters.Length, null);
        }
        else
        {
            ShowOpenFileDialog(callback, IntPtr.Zero, window, filters, filters.Length, null, false);
        }
        while(!finished.Wait(WaitTimeout))
        {
            // Stay responsive
            DoEvents();
        }
        // Preserve until finished
        GC.KeepAlive(callback);
        return path;
    }

    public void Dispose()
    {
        screen?.Dispose();
        localScreen?.Dispose();
        if(texture != IntPtr.Zero)
        {
            DestroyTexture(texture);
        }
        if(renderer != IntPtr.Zero)
        {
            DestroyRenderer(renderer);
        }
        if(window != IntPtr.Zero)
        {
            DestroyWindow(window);
        }
        waves.Dispose();
        localWaves?.Dispose();
        Quit();
        texture = renderer = window = IntPtr.Zero;
        screen = localScreen = null;
        IsClosed = true;
    }
}
