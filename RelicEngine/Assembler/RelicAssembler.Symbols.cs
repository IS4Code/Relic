using System;
using System.Collections.Generic;
using System.Xml;
using RelicEngine.Memory;

namespace RelicEngine.Assembler;

partial class RelicAssembler
{
    readonly NameTable symbolTable = new();
    readonly Dictionary<string, List<PhysicalAddress<Symbol>>> unresolvedSymbols = new();

    private void DefineSymbol(ReadOnlyMemory<char> name, Symbol value)
    {
        var key = symbolTable.Add(name);
        Program.SymbolRegistry[key] = value;
        if(unresolvedSymbols.TryGetValue(key, out var list))
        {
            foreach(var address in list)
            {
                address.Value = value;
            }
            unresolvedSymbols.Remove(key);
        }
    }

    private void ResolveSymbol(ReadOnlyMemory<char> name, PhysicalAddress<Symbol> address)
    {
        var key = symbolTable.Add(name);
        if(Program.SymbolRegistry.TryGetValue(key, out var known))
        {
            address.Value = known;
            return;
        }
        address.Value = default;
        if(!unresolvedSymbols.TryGetValue(key, out var list))
        {
            unresolvedSymbols[key] = list = new();
        }
        list.Add(address);
    }
}
