using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using RelicEngine.Memory;
using static SDL3.SDL;

namespace RelicEngine.Sdl;

internal sealed class ScreenResource : MediaResource, IDisposable
{
    // Owns surface
    IntPtr surfaceHandle;
    Surface surface;

    public ScreenResource(IntPtr surface)
    {
        SetSurface(surface);
        Source = PageSource.Empty with {
            Fractional = new ChannelSource(this)
        };
    }

    public override Typed<PageSource> Source { get; }

    public bool IsAcquired { get; private set; }

    internal void SetSurface(IntPtr surface)
    {
        if(surfaceHandle != IntPtr.Zero)
        {
            DestroySurface(surfaceHandle);
        }
        surfaceHandle = surface;
        this.surface = Marshal.PtrToStructure<Surface>(surface);
    }

    internal void Upload(IntPtr texture)
    {
        UpdateTexture(texture, IntPtr.Zero, surface.Pixels, surface.Pitch);
    }

    protected override void Acquire()
    {
        IsAcquired = true;
    }

    protected override void Release()
    {
        IsAcquired = false;
    }

    public void Dispose()
    {
        if(surfaceHandle != IntPtr.Zero)
        {
            DestroySurface(surfaceHandle);
            surfaceHandle = IntPtr.Zero;
        }
    }

    private unsafe Span<byte> Bytes => new((void*)surface.Pixels, surface.Pitch * surface.Height);

    protected override long Length => (long)surface.Width * surface.Height * 4;

    protected override void Save(BinaryWriter writer)
    {
        writer.Write7BitEncodedInt(surface.Width);
        writer.Write7BitEncodedInt(surface.Height);
    }

    protected override void Load(BinaryReader reader)
    {
        if(reader.Read7BitEncodedInt() != surface.Width || reader.Read7BitEncodedInt() != surface.Height)
        {
            throw new InvalidDataException("The screen has a different size.");
        }
    }

    private int GetOffset(long index)
    {
        long pixel = index >> 2;
        return (int)(pixel / surface.Width * surface.Pitch + pixel % surface.Width * 4 + (index & 3));
    }

    sealed class ChannelSource(ScreenResource screen) : PageSource<Fractional>
    {
        public override BigInteger Extent => screen.Length;

        public override IEnumerable<BigInteger> GetModifiedPages() => screen.GetActivePages();

        public override void Sync(Anchor anchor, BigInteger pageId, Fractional[] page, int start, int length)
        {
            var bytes = screen.Bytes;
            long first = (long)pageId * PageSize + start;
            length = (int)Math.Clamp(screen.Length - first, 0, length);
            for(int i = 0; i < length; i++)
            {
                // 255 is all ones
                page[start + i] = new(bytes[screen.GetOffset(first + i)] * 0x0101010101010101UL);
            }
        }

        public override void Flush(Anchor anchor, BigInteger pageId, Fractional[] page, int start, int length)
        {
            var bytes = screen.Bytes;
            long first = (long)pageId * PageSize + start;
            length = (int)Math.Clamp(screen.Length - first, 0, length);
            for(int i = 0; i < length; i++)
            {
                bytes[screen.GetOffset(first + i)] = (byte)(page[start + i].Value >> 56);
            }
        }
    }
}
