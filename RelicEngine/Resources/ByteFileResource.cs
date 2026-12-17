using System;
using System.Numerics;
using RelicEngine.Memory;

namespace RelicEngine.Resources;

public sealed class ByteFileResource : FileResource
{
    public override Typed<PageSource> Source { get; }

    public ByteFileResource(string path) : base(path)
    {
        Source = PageSource.Empty with {
            Modular = new ByteSource(this)
        };
    }

    sealed class ByteSource(ByteFileResource resource) : SharedPageSource<BigInteger>
    {
        public override BigInteger Extent => resource.Length;

        protected override void Load(BigInteger pageId, Span<BigInteger> page)
        {
            var offset = pageId * PageSize;
            if(offset.Sign < 0 || offset >= resource.Length)
            {
                return;
            }
            Span<byte> buffer = stackalloc byte[PageSize];
            int read = resource.Read((long)offset, buffer);
            ((ReadOnlySpan<byte>)buffer.Slice(0, read)).ConvertTo(page);
        }
    }
}
