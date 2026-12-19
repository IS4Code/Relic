using System;
using System.IO;
using RelicEngine.Memory;

namespace RelicEngine.Resources;

public sealed class ByteStreamResource : StreamResource
{
    public override Typed<PageSource> Source { get; }

    public ByteStreamResource(Func<Stream> factory) : base(factory)
    {
        Source = PageSource.Empty with {
            Modular = new ByteSource(this)
        };
    }
}
