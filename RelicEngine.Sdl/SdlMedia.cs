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
    bool vsync;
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

    public bool Initialize(int width, int height)
    {
        if(window != IntPtr.Zero || IsClosed || width > 8192 || height > 8192)
        {
            return false;
        }
        int scale = Math.Max(1, 960 / width);
        if(
            !Init(InitFlags.Video) ||
            !CreateWindowAndRenderer(title, width * scale, height * scale, WindowFlags.Resizable, out window, out renderer) ||
            !SetRenderLogicalPresentation(renderer, width, height, RendererLogicalPresentation.IntegerScale) ||
            (texture = CreateTexture(renderer, format, TextureAccess.Streaming, width, height)) == IntPtr.Zero ||
            !SetTextureScaleMode(texture, ScaleMode.Nearest) ||
            !SetTextureBlendMode(texture, BlendMode.None) ||
            (surface = CreateSurface(width, height, format)) == IntPtr.Zero
        )
        {
            throw new InvalidOperationException($"SDL initialization failed: {GetError()}");
        }
        vsync = SetRenderVSync(renderer, 1);
        screen = new(surface);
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
        var pixels = Marshal.PtrToStructure<Surface>(surface);
        UpdateTexture(texture, IntPtr.Zero, pixels.Pixels, pixels.Pitch);
        RenderClear(renderer);
        RenderTexture(renderer, texture, IntPtr.Zero, IntPtr.Zero);
        RenderPresent(renderer);
        if(!vsync && Synchronized)
        {
            Delay(16);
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
