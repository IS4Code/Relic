using System;
using System.Numerics;
using RelicEngine.Memory;

namespace RelicEngine.Resources;

public sealed class ByteMemoryResource : Resource
{
    readonly ReadOnlyMemory<byte> bytes;

    public override Typed<PageSource> Source { get; }

    public ByteMemoryResource(ReadOnlyMemory<byte> bytes)
    {
        this.bytes = bytes;
        Source = PageSource.Empty with {
            Modular = new ByteSource(this)
        };
    }

    sealed class ByteSource(ByteMemoryResource resource) : SharedPageSource<BigInteger>
    {
        public override BigInteger Extent => resource.bytes.Length;

        protected override void Load(BigInteger pageId, Span<BigInteger> page)
        {
            var offset = pageId * PageSize;
            if(offset.Sign < 0 || offset >= resource.bytes.Length)
            {
                return;
            }
            var start = (int)offset;
            resource.bytes.Span.Slice(start, Math.Min(PageSize, resource.bytes.Length - start)).ConvertTo(page);
        }
    }
}
