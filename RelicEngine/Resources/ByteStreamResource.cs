using System;
using System.IO;
using System.Numerics;
using RelicEngine.Memory;
using RelicEngine.Resources.Sources;

namespace RelicEngine.Resources;

public sealed class ByteStreamResource(Func<Stream> factory) : StreamResource<PageSource<BigInteger>.Empty, ByteSource, PageSource<Fractional>.Empty, PageSource<Symbol>.Empty>(factory)
{

}
