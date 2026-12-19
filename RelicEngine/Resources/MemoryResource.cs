using System;
using System.Numerics;
using RelicEngine.Memory;
using RelicEngine.Resources.Sources;

namespace RelicEngine.Resources;

public abstract class MemoryResource(ReadOnlyMemory<byte> data) : SpanResource
{
    protected ReadOnlyMemory<byte> Data => data;

    public sealed override long Length => Data.Length;

    protected internal override ReadOnlySpan<byte> GetSpan(int offset, int length)
    {
        var span = Data.Span.Slice(offset);
        return span.Slice(0, Math.Min(length, span.Length));
    }
}

public class MemoryResource<TInteger, TModular, TFractional, TSymbolic> : MemoryResource
    where TInteger : IResourceSource<BigInteger, MemoryResource>
    where TModular : IResourceSource<BigInteger, MemoryResource>
    where TFractional : IResourceSource<Fractional, MemoryResource>
    where TSymbolic : IResourceSource<Symbol, MemoryResource>
{
    public override Typed<PageSource> Source { get; }

    public MemoryResource(ReadOnlyMemory<byte> data) : base(data)
    {
        Source = new(
            TInteger.Create(this),
            TModular.Create(this),
            TFractional.Create(this),
            TSymbolic.Create(this)
        );
    }
}
