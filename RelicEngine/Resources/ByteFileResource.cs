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
}
