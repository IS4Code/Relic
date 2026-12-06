using System;
using System.Buffers;
using System.Text;

namespace RelicEngine.Assembler;

internal static class SymbolParser
{
    public static Symbol Parse(string address) => new(ParseObject(address));

    internal static object? ParseObject(string address)
    {
        if(address.Length >= 2 && address[1] == ':')
        {
            var local = address.AsSpan(2);
            switch(address[0])
            {
                case 'u':
                case 'U':
                    if(Rune.DecodeFromUtf16(local, out var rune, out var consumed) == OperationStatus.Done && consumed == local.Length)
                    {
                        return SymbolCache.Runes[rune].Value;
                    }
                    break;
            }
        }
        return new Unknown(address);
    }

    sealed record class Unknown(string Address);
}
