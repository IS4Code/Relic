using System;
using System.Collections.Generic;
using RelicEngine.Execution;
using RelicEngine.Library;
using RelicEngine.Memory;

namespace RelicEngine;

public class Program
{
    public LogicalMemory Memory { get; } = new();
    public Anchor? EntryPoint => SymbolRegistry.TryGetValue("main", out var mainSym) ? mainSym.Value as Anchor : null;
    public Dictionary<string, Symbol> SymbolRegistry { get; } = new();

    public Program()
    {
        SymbolRegistry["null"] = Symbol.Null;
        foreach(var opCode in Enum.GetValues<OpCode>())
        {
            // Intrinsics
            SymbolRegistry[opCode.ToString().ToLowerInvariant()] = SymbolCache.OpCodes[opCode];
        }
        foreach(var ns in Namespace.All.Values)
        {
            foreach(var function in ns.Functions.Values)
            {
                SymbolRegistry[function.Name] = new(function);
            }
        }
    }
}
