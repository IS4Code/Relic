using System;

namespace RelicEngine.Resources;

public abstract class SpanResource : DataResource
{
    protected internal abstract ReadOnlySpan<byte> GetSpan(int offset, int length);

    protected override void Acquire()
    {

    }

    protected override void Release()
    {

    }

    protected internal sealed override int Read(long offset, Span<byte> buffer)
    {
        return GetSpan(checked((int)offset), buffer.Length).Length;
    }
}
