using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Xml;
using RelicEngine.Execution;
using RelicEngine.Memory;

namespace RelicEngine.Assembler;

partial class RelicAssembler
{
    readonly NameTable bindingsNameTable = new();
    readonly LogicalMemory definitionMemory = new();

    readonly Dictionary<string, BindingDefinition> bindings = new();
    readonly Scope globalScope = new(null);
    Scope? functionScope;

    Scope CurrentScope => functionScope ?? globalScope;

    public RelicAssembler()
    {
        BindDefinition("true".AsMemory(), ModularToBinding(BigInteger.One, 2));
        BindDefinition("false".AsMemory(), ModularToBinding(BigInteger.Zero, 2));
    }

    private void EnterScope(string name)
    {
        functionScope = new(name);
    }

    private void ExitScope()
    {
        if(functionScope is not { } scope)
        {
            return;
        }
        functionScope = null;

        // May be defined later globally
        foreach(var (key, list) in scope.UnresolvedBindings)
        {
            if(globalScope.UnresolvedBindings.TryGetValue(key, out var globalList))
            {
                globalList.AddRange(list);
            }
            else
            {
                globalScope.UnresolvedBindings[key] = list;
            }
        }
    }

    private void BindDefinition(ReadOnlyMemory<char> name, BindingDefinition definition)
    {
        var key = bindingsNameTable.Add(name);
        var scope = CurrentScope;
        // Stays accessible through scope namespace
        var qualified = scope.Qualify(key);
        bindings[qualified] = definition;
        FillUnresolved(scope, key, definition);
        if(scope != globalScope)
        {
            FillUnresolved(globalScope, qualified, definition);
        }
    }

    private static void FillUnresolved(Scope scope, string key, BindingDefinition definition)
    {
        if(scope.UnresolvedBindings.Remove(key, out var list))
        {
            foreach(var address in list)
            {
                ResolveBinding(key, address, definition);
            }
        }
    }

    private void BindSymbol(ReadOnlyMemory<char> name, Symbol value)
    {
        var key = bindingsNameTable.Add(name);
        Program.SymbolRegistry[key] = value;
        BindDefinition(key.AsMemory(), SymbolToBinding(value));
    }

    private void BindOperand(ReadOnlyMemory<char> name, ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        if(FindAddress(operandText.Trim()) is not null)
        {
            // Alias stays an address
            BindAddress(name, operandText, typeText);
            return;
        }
        BindDefinition(name, OperandToBinding(operandText, typeText));
    }

    private void BindAddress(ReadOnlyMemory<char> name, ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        BindDefinition(name, AddressToBinding(operandText.Trim(), typeText.IsEmpty ? null : ParseTypeName(typeText)));
    }

    private BindingDefinition OperandToBinding(ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        OperandDefinition? operand = null;
        var anchor = ParseIntoDefinition(() => {
            if(typeText.IsEmpty && IsUntyped(operandText.Trim()))
            {
                // Only inlinable into arrays
                InlineOperand(operandText, typeText);
            }
            else
            {
                operand = ParseOperandDefinition(operandText, typeText);
            }
        });
        return new(operand, anchor);
    }

    private BindingDefinition AddressToBinding(ReadOnlyMemory<char> operandText, OperandType? suffix)
    {
        if(identifierRegex.IsMatch(operandText.Span))
        {
            switch(FindBinding(bindingsNameTable.Add(operandText)))
            {
                case { Address: { } address } binding:
                    CheckAddressType(operandText, address, suffix);
                    return binding with { Address = address with { Type = address.Type ?? suffix } };
                case { Operand: { } operand } binding when operand.Source.TryGetIndex(out var bound):
                    if(suffix is { } expected && expected != operand.Type)
                    {
                        throw new ArgumentException($"'{operandText}' is bound to {FormatType(operand.Type)}, not {FormatType(expected)}.", nameof(operandText));
                    }
                    return new(null, binding.Data, new(bound, operand.Type, null));
            }
            throw new ArgumentException($"'{operandText}' is not bound to an indexed operand and has no address.", nameof(operandText));
        }
        if(indexingOperand.Match(operandText) is not { Success: true } match)
        {
            throw new ArgumentException($"'{operandText}' is not an indexed operand and has no address.", nameof(operandText));
        }
        var (declared, inferred) = GetIndexedType(operandText.Slice(match.Groups["anchor"].ValueSpan));
        if(suffix is { } suffixType && declared is { } declaredType && suffixType != declaredType)
        {
            throw new ArgumentException($"'{operandText}' addresses {FormatType(declaredType)}, not {FormatType(suffixType)}.", nameof(operandText));
        }
        OperandIndex index = default;
        var anchor = ParseIntoDefinition(() => {
            ParseIndex(operandText, match, suffix).TryGetIndex(out index);
        });
        return new(null, anchor, new(index, suffix ?? declared, suffix is null ? inferred : null));
    }

    private Anchor ParseIntoDefinition(Action parse)
    {
        var anchor = new Anchor(definitionMemory);
        var (originalAnchor, originalIndex) = (activeAnchor, anchorIndex);
        (activeAnchor, anchorIndex) = (anchor, default);
        try
        {
            parse();
            FlushElements();
        }
        finally
        {
            (activeAnchor, anchorIndex) = (originalAnchor, originalIndex);
        }
        return anchor;
    }

    private BindingDefinition? FindAddress(ReadOnlyMemory<char> name)
    {
        if(identifierRegex.IsMatch(name.Span) && FindBinding(bindingsNameTable.Add(name)) is { Address: not null } binding)
        {
            return binding;
        }
        return null;
    }

    private (OperandType? Declared, OperandType? Inferred) GetIndexedType(ReadOnlyMemory<char> anchorText)
    {
        anchorText = anchorText.Trim();
        if(FindAddress(anchorText)?.Address is { } address)
        {
            return (address.Type, address.InferredType);
        }
        return (null, InferIndexedType(anchorText));
    }

    private static void CheckAddressType(ReadOnlyMemory<char> name, AddressDefinition address, OperandType? type)
    {
        if(type is { } expected && address.Type is { } declared && declared != expected)
        {
            throw new ArgumentException($"'{name}' addresses {FormatType(declared)}, not {FormatType(expected)}.", nameof(name));
        }
    }

    private BindingDefinition SymbolToBinding(Symbol value)
    {
        var anchor = new Anchor(definitionMemory);
        definitionMemory.Resize(new(anchor, PrimitiveType.Symbolic, 1));
        anchor.SymbolicBlock.Write(0, value);
        return new(new(PrimitiveType.Symbolic, OperandSource.SingleImmediate), anchor);
    }

    private BindingDefinition ModularToBinding(BigInteger value, BigInteger modulus)
    {
        var anchor = new Anchor(definitionMemory);
        definitionMemory.Resize(new(anchor, PrimitiveType.Modular, 1));
        anchor.ModularBlock.Write(0, value);
        return new(new(new(PrimitiveType.Modular, modulus), OperandSource.SingleImmediate), anchor);
    }

    private BindingDefinition? FindBinding(string key)
    {
        var scopeName = (functionScope?.Name).AsSpan();
        while(!scopeName.IsEmpty)
        {
            if(FindQualifiedBinding($"{scopeName}.{key}") is { } imported)
            {
                return imported;
            }
            scopeName = scopeName.LastIndexOf('.') is var dotAt and >= 0 ? scopeName.Slice(0, dotAt) : default;
        }
        return FindQualifiedBinding(key);
    }

    private BindingDefinition? FindQualifiedBinding(string key)
    {
        if(bindings.TryGetValue(key, out var definition))
        {
            return definition;
        }
        if(Program.SymbolRegistry.TryGetValue(key, out var symbol))
        {
            return SymbolToBinding(symbol);
        }
        return null;
    }

    private OpCode? FindIntrinsic(ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        if(!(typeText.IsEmpty || typeText.Span is "s"))
        {
            return null;
        }
        return FindImmediateSymbol(operandText)?.Value as OpCode?;
    }

    private SystemFunction? FindSystemFunction(ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        if(!(typeText.IsEmpty || typeText.Span is "s"))
        {
            return null;
        }
        return FindImmediateSymbol(operandText)?.Value as SystemFunction;
    }

    private Symbol? FindImmediateSymbol(ReadOnlyMemory<char> name)
    {
        if(
            !identifierRegex.IsMatch(name.Span) ||
            FindBinding(bindingsNameTable.Add(name)) is not { Operand: { Type.PrimitiveType: PrimitiveType.Symbolic } operand } binding ||
            !operand.Source.TryGetImmediate(out _)
        )
        {
            return null;
        }
        return binding.Data.Memory.Read<Symbol>(new(binding.Data, PrimitiveType.Symbolic, 0));
    }

    private OperandSource UseBinding(ReadOnlyMemory<char> name, OperandType type)
    {
        var key = bindingsNameTable.Add(name);
        var anchor = activeAnchor!;
        if(FindBinding(key) is { } definition)
        {
            var operand = CheckBindingType(name, definition, type);
            if(type is { PrimitiveType: PrimitiveType.Modular, Size: { IsZero: false } modulus })
            {
                // Pre-existing binding needs registering
                Program.Memory.RegisterModulus(modulus);
            }
            AppendDefinition(definition);
            return operand.Source;
        }
        var slotType = type;
        if(slotType is { PrimitiveType: PrimitiveType.Modular, Size: { IsZero: false } slotModulus })
        {
            // Inferred type was not parsed
            Program.Memory.RegisterModulus(slotModulus);
        }
        // May be defined later, restricted to a single value
        var unresolved = CurrentScope.UnresolvedBindings;
        if(!unresolved.TryGetValue(key, out var list))
        {
            unresolved[key] = list = new();
        }
        list.Add(new(anchor, slotType, anchorIndex[slotType]++));
        return OperandSource.SingleImmediate;
    }

    private void AppendDefinition(BindingDefinition definition)
    {
        var anchor = activeAnchor!;
        var data = definition.Data;
        foreach(var (blockType, length) in data.Length)
        {
            // Copy to the end
            var source = data[blockType];
            var target = anchor[blockType];
            Block.Copy(source, source.GetPhysicalIndex(0), target, target.GetPhysicalIndex(anchorIndex[blockType]), length);
            anchorIndex[blockType] += length;
        }
    }

    private static void ResolveBinding(string key, LogicalAddress address, BindingDefinition definition)
    {
        var source = definition.Data;
        if(definition.Operand?.Type != address.Type || source.Length != Typed<BigInteger>.One(address.PrimitiveType, BigInteger.One))
        {
            throw new ArgumentException($"'{key}' must be defined as exactly one {FormatType(address.Type)} value when used prior to definition.", nameof(definition));
        }
        var target = address.Anchor![address.PrimitiveType];
        Block.Copy(source[address.PrimitiveType], 0, target, target.GetPhysicalIndex(address.Index), 1);
    }

    sealed class Scope(string? name)
    {
        public string? Name => name;
        public Dictionary<string, List<LogicalAddress>> UnresolvedBindings { get; } = new();

        public string Qualify(string key) => name is null ? key : $"{name}.{key}";
    }

    [StructLayout(LayoutKind.Auto)]
    readonly record struct BindingDefinition(OperandDefinition? Operand, Anchor Data, AddressDefinition? Address = null);

    readonly record struct AddressDefinition(OperandIndex Index, OperandType? Type, OperandType? InferredType);
}
