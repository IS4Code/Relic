using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using RelicEngine.Media;
using RelicEngine.Resources;
using RelicEngine.Storage;
using static SDL3.SDL;

namespace RelicEngine.Sdl;

public sealed class SdlMedia(string title) : IGraphicsSystem, IInputSystem, IAudioSystem, IStorageSystem, IDisposable
{
    static readonly PixelFormat format =
        BitConverter.IsLittleEndian
        ? PixelFormat.ABGR8888
        : PixelFormat.RGBA8888;

    IntPtr window, renderer, texture, surface;
    int width, height;
    ulong framePeriod, nextFrame;
    ScreenResource? screen;
    readonly KeyboardResource keyboard = new();
    readonly WavesResource waves = new();

    public bool IsClosed { get; private set; }

    public bool Synchronized { get; set; } = true;

    public Resource? Screen => screen;
    public Resource? Keyboard => keyboard;
    public Resource? Waves => waves;

    public float Volume {
        get => waves.Volume;
        set => waves.Volume = value;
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
            IntPtr newTexture, newSurface;
            if(
                (newTexture = CreateTexture(renderer, format, TextureAccess.Streaming, width, height)) == IntPtr.Zero ||
                !SetTextureScaleMode(newTexture, ScaleMode.Nearest) ||
                !SetTextureBlendMode(newTexture, BlendMode.None) ||
                (newSurface = CreateSurface(width, height, format)) == IntPtr.Zero
            )
            {
                throw new InvalidOperationException($"SDL initialization failed: {GetError()}");
            }
            if(screen is null)
            {
                screen = new(newSurface);
            }
            else
            {
                screen.SetSurface(newSurface);
                DestroySurface(surface);
                DestroyTexture(texture);
            }
            (texture, surface, this.width, this.height) = (newTexture, newSurface, width, height);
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

    public bool Initialize(int sampleRate)
    {
        return !IsClosed && waves.Initialize(sampleRate);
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
        var pixels = Marshal.PtrToStructure<Surface>(surface);
        UpdateTexture(texture, IntPtr.Zero, pixels.Pixels, pixels.Pitch);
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
        while(PollEvent(out var e))
        {
            if((EventType)e.Type == EventType.Quit)
            {
                IsClosed = true;
            }
        }
        keyboard.Update(GetKeyboardState(out _));
        return !IsClosed;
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
        while(!finished.Wait(10))
        {
            // Stay responsive
            PumpEvents();
        }
        // Preserve until finished
        GC.KeepAlive(callback);
        return path;
    }

    public void Dispose()
    {
        if(surface != IntPtr.Zero)
        {
            DestroySurface(surface);
        }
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
        Quit();
        surface = texture = renderer = window = IntPtr.Zero;
        screen = null;
        IsClosed = true;
    }
}
