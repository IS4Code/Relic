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

    readonly Scope globalScope = new();
    Scope? functionScope;

    Scope CurrentScope => functionScope ?? globalScope;

    public RelicAssembler()
    {
        BindDefinition("true".AsMemory(), ModularToBinding(BigInteger.One, 2));
        BindDefinition("false".AsMemory(), ModularToBinding(BigInteger.Zero, 2));
    }

    private void EnterScope()
    {
        functionScope = new();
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
        scope.Bindings[key] = definition;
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
        BindDefinition(name, OperandToBinding(operandText, typeText));
    }

    private BindingDefinition OperandToBinding(ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        var anchor = new Anchor(definitionMemory);
        var (originalAnchor, originalIndex) = (activeAnchor, anchorIndex);
        (activeAnchor, anchorIndex) = (anchor, default);
        OperandDefinition? operand = null;
        try
        {
            if(typeText.IsEmpty && IsUntyped(operandText.Trim()))
            {
                // Only inlinable into arrays
                InlineOperand(operandText, typeText);
            }
            else
            {
                operand = ParseOperandDefinition(operandText, typeText);
            }
            FlushElements();
        }
        finally
        {
            (activeAnchor, anchorIndex) = (originalAnchor, originalIndex);
        }
        return new(operand, anchor);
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
        if(functionScope != null && functionScope.Bindings.TryGetValue(key, out var definition))
        {
            return definition;
        }
        if(globalScope.Bindings.TryGetValue(key, out definition))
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

    sealed class Scope
    {
        public Dictionary<string, BindingDefinition> Bindings { get; } = new();
        public Dictionary<string, List<LogicalAddress>> UnresolvedBindings { get; } = new();
    }

    [StructLayout(LayoutKind.Auto)]
    /// <param name="Operand">The operand the binding stands for, or null if it is untyped (only inlinable into arrays).</param>
    readonly record struct BindingDefinition(OperandDefinition? Operand, Anchor Data);
}
