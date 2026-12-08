using System;
using System.Collections.Generic;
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
        SymbolRegistry["print"] = new(new SystemFunction(Print));
        foreach(var opCode in Enum.GetValues<OpCode>())
        {
            // Intrinsics
            SymbolRegistry[opCode.ToString().ToLowerInvariant()] = SymbolCache.OpCodes[opCode];
        }
    }

    private void Print(ReadOnlySpan<LogicalAddress> arguments, Executor executor)
    {
        foreach(var argument in arguments)
        {
            if(argument.PrimitiveType == PrimitiveType.Symbolic)
            {
                Output.Write(ReadString(executor.Memory, argument));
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
            if(memory.Read<Symbol>(start with { Index = start.Index + i }) is not { Value: { } value })
            {
                break;
            }
            if(value is Rune rune && rune.TryEncodeToUtf16(buffer, out var length))
            {
                builder.Append(buffer.Slice(0, length));
            }
        }
        return builder.ToString();
    }
}
