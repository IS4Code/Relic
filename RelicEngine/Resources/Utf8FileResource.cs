using System;
using System.Buffers;
using System.Text;

namespace RelicEngine.Resources;

public sealed class Utf8FileResource(string path) : TextFileResource(path)
{
    protected override int MaxRuneLength => 4;

    protected override OperationStatus Decode(ReadOnlySpan<byte> bytes, out Rune rune, out int consumed)
    {
        return Rune.DecodeFromUtf8(bytes, out rune, out consumed);
    }

    protected override int GetPreambleLength(ReadOnlySpan<byte> start)
    {
        return start.StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
    }
}
