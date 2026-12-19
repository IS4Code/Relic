using System;
using System.Numerics;
using RelicEngine.Memory;

namespace RelicEngine.Resources.Sources;

public class ByteSource(DataResource resource) : SharedPageSource<BigInteger>, IResourceSource<BigInteger, DataResource>, IResourceSource<BigInteger, MemoryResource>
{
    readonly SpanResource? spanResource = resource as SpanResource;

    public override BigInteger Extent => resource.Length;

    protected override void Load(BigInteger pageId, Span<BigInteger> page)
    {
        var offset = pageId * PageSize;
        if(offset.Sign < 0 || offset >= resource.Length)
        {
            return;
        }
        if(spanResource != null)
        {
            spanResource.GetSpan(checked((int)offset), PageSize).ConvertTo(page);
            return;
        }
        Span<byte> buffer = stackalloc byte[PageSize];
        int read = resource.Read((long)offset, buffer);
        ((ReadOnlySpan<byte>)buffer.Slice(0, read)).ConvertTo(page);
    }

    static PageSource<BigInteger> IResourceSource<BigInteger, DataResource>.Create(DataResource resource)
    {
        return new ByteSource(resource);
    }

    static PageSource<BigInteger> IResourceSource<BigInteger, MemoryResource>.Create(MemoryResource resource)
    {
        return new ByteSource(resource);
    }
}
