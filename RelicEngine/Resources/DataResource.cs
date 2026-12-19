using System;

namespace RelicEngine.Resources;

public abstract class DataResource : Resource
{
    public abstract long Length { get; }

    protected abstract override void Acquire();
    protected abstract override void Release();

    protected internal abstract int Read(long offset, Span<byte> buffer);
}
