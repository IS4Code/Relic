using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using RelicEngine.Execution;
using RelicEngine.Memory;

namespace RelicEngine;

public class Program
{
    public LogicalMemory Memory { get; } = new();
    public Anchor? EntryPoint => SymbolRegistry.TryGetValue("main", out var mainSym) ? mainSym.Value as Anchor : null;
    public Dictionary<string, Symbol> SymbolRegistry { get; } = new();
    public TextWriter Output { get; set; } = Console.Out;

    public Program()
    {
        SymbolRegistry["null"] = Symbol.Null;
        SymbolRegistry["print"] = new(SystemFunction.Create(Print));
        foreach(var opCode in Enum.GetValues<OpCode>())
        {
            // Intrinsics
            SymbolRegistry[opCode.ToString().ToLowerInvariant()] = SymbolCache.OpCodes[opCode];
        }
    }

    private void Print(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        foreach(var argument in arguments)
        {
            switch(argument.PrimitiveType)
            {
                case PrimitiveType.Symbolic:
                    Output.Write(ReadString(memory, argument));
                    break;
                case PrimitiveType.Integer or PrimitiveType.Modular:
                    if(memory.Read<BigInteger>(argument) is { } number)
                    {
                        Output.Write(number.ToString(CultureInfo.InvariantCulture));
                    }
                    break;
                case PrimitiveType.Fractional:
                    if(memory.Read<Fractional>(argument) is { } fraction)
                    {
                        Output.Write(fraction.ToString(null, CultureInfo.InvariantCulture));
                    }
                    break;
            }
        }
    }

    private static string ReadString(LogicalMemory memory, LogicalAddress start)
    {
        var builder = new StringBuilder();
        var size = memory.Size.Symbolic;
        Span<char> buffer = stackalloc char[2];
        for(BigInteger i = 0; i < size; i++)
        {
            if(memory.Read<Symbol>(start with { Index = start.Index + i }) is not { Value: Rune rune })
            {
                break;
            }
            if(rune.TryEncodeToUtf16(buffer, out var length))
            {
                builder.Append(buffer.Slice(0, length));
            }
        }
        return builder.ToString();
    }
}
