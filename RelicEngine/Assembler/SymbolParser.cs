using System;
using System.Globalization;
using System.Text;

namespace RelicEngine.Assembler;

internal static class SymbolParser
{
    public static Symbol Parse(ReadOnlySpan<char> address)
    {
        if(address.Length >= 2 && address[1] == ':')
        {
            var local = address.Slice(2);
            switch(address[0])
            {
                case 'u':
                case 'U':
                    if(Int32.TryParse(local, NumberStyles.None, CultureInfo.InvariantCulture, out var code) && Rune.TryCreate(code, out var rune))
                    {
                        return SymbolCache.Runes[rune];
                    }
                    break;
            }
        }
        return unknownTable[address.ToString()];
    }

    static readonly SymbolCache.Table<string> unknownTable = new(x => new Unknown(x), StringComparer.OrdinalIgnoreCase);

    sealed record class Unknown(string Address);
}
