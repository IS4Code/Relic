using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using RelicEngine.Memory;
using RelicEngine.Resources.Sources;

namespace RelicEngine.Sdl;

public sealed class HeadlessScreenResource : MediaResource
{
    readonly ChannelSource source;
    int width, height;
    bool active = true;

    public HeadlessScreenResource(int width, int height)
    {
        (this.width, this.height) = (width, height);
        source = new(this);
        Source = PageSource.Empty with {
            Fractional = source
        };
    }

    public override Typed<PageSource> Source { get; }

    protected override long Length => active ? (long)width * height * 4 : 0;

    public bool Active {
        get => active;
        set {
            active = value;
            source.Clear();
        }
    }

    public void Resize(int width, int height)
    {
        if((width, height) != (this.width, this.height))
        {
            (this.width, this.height) = (width, height);
            // Simulate clearing the device
            source.Clear();
        }
    }

    protected override void Save(BinaryWriter writer)
    {
        writer.Write7BitEncodedInt(width);
        writer.Write7BitEncodedInt(height);
    }

    protected override void Load(BinaryReader reader)
    {
        if(reader.Read7BitEncodedInt() != width || reader.Read7BitEncodedInt() != height)
        {
            throw new InvalidDataException("The screen has a different size.");
        }
    }

    sealed class ChannelSource(HeadlessScreenResource screen) : SharedPageSource<Fractional>
    {
        public override BigInteger Extent => screen.Length;

        public override IEnumerable<BigInteger> GetModifiedPages() => screen.GetActivePages();

        public new void Clear(BigInteger? start = null) => base.Clear(start);

        protected override void Load(BigInteger pageId, Span<Fractional> page)
        {

        }

        public override void Flush(Anchor anchor, BigInteger pageId, Fractional[] page, int start, int length)
        {
            for(int i = start; i < start + length; i++)
            {
                // Simulate truncating the value
                page[i] = new((page[i].Value >> 56) * 0x0101010101010101UL);
            }
            base.Flush(anchor, pageId, page, start, length);
        }
    }
}
