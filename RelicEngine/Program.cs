using System.Collections.Generic;
using RelicEngine.Memory;

namespace RelicEngine;

public class Program
{
    public LogicalMemory Memory { get; } = new();
    public Anchor? EntryPoint { get; internal set; }
    public Dictionary<string, Symbol> SymbolRegistry { get; } = new();
}
