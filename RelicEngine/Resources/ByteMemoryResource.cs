using System;
using System.Numerics;
using RelicEngine.Memory;
using RelicEngine.Resources.Sources;

namespace RelicEngine.Resources;

public sealed class ByteMemoryResource(ReadOnlyMemory<byte> memory) : MemoryResource<PageSource<BigInteger>.Empty, ByteSource, PageSource<Fractional>.Empty, PageSource<Symbol>.Empty>(memory)
{

}
