using System.Collections.Generic;
using RelicEngine.Memory;

namespace RelicEngine;

public class Program
{
    public LogicalMemory Memory { get; } = new();
    public Anchor? EntryPoint => SymbolRegistry.TryGetValue("main", out var mainSym) ? mainSym.Value as Anchor : null;
    public Dictionary<string, Symbol> SymbolRegistry { get; } = new();
}
