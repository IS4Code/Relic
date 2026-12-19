using System.Numerics;
using RelicEngine.Memory;
using RelicEngine.Resources.Sources;

namespace RelicEngine.Resources;

public sealed class ByteFileResource(string path) : FileResource<PageSource<BigInteger>.Empty, ByteSource, PageSource<Fractional>.Empty, PageSource<Symbol>.Empty>(path)
{

}
