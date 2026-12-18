using System;
using System.Numerics;
using System.Runtime.InteropServices;
using RelicEngine.Memory;
using RelicEngine.Resources;
using static SDL3.SDL;

namespace RelicEngine.Sdl;

internal sealed class ScreenResource : Resource
{
    readonly Surface surface;

    public ScreenResource(IntPtr surface)
    {
        this.surface = Marshal.PtrToStructure<Surface>(surface);
        Source = PageSource.Empty with {
            Fractional = new ChannelSource(this)
        };
    }

    public override Typed<PageSource> Source { get; }

    private unsafe Span<byte> Bytes => new((void*)surface.Pixels, surface.Pitch * surface.Height);

    private long Length => (long)surface.Width * surface.Height * 4;

    private int GetOffset(long index)
    {
        long pixel = index >> 2;
        return (int)(pixel / surface.Width * surface.Pitch + pixel % surface.Width * 4 + (index & 3));
    }

    sealed class ChannelSource(ScreenResource screen) : PageSource<Fractional>
    {
        public override BigInteger Extent => screen.Length;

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
