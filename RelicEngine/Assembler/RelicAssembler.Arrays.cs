using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.RegularExpressions;
using RelicEngine.Execution;
using RelicEngine.Memory;

namespace RelicEngine.Assembler;

partial class RelicAssembler
{
    // lang=regex
    const string separator = @"(\s|/\*[^*]*\*+([^/*][^*]*\*+)*/)+";

    static readonly Regex arrayLineRegex = new($@"^{ws}{operand}({separator}{operand})*{ws}$", regexOptions);

    // lang=regex
    const string sizeItem = $@"(?<size>-?\w+){ws}:{ws}(?<sizeType>[ifms])";

    static readonly Regex sizesRegex = new($@"^{ws}({sizeItem}({separator}{sizeItem})*)?{ws}$", regexOptions);

    private void DeclareExtents(ReadOnlyMemory<char> sizes)
    {
        if(sizesRegex.Match(sizes) is not { Success: true } match)
        {
            throw new ArgumentException($"'{sizes}' is not recognized as array sizes.", nameof(sizes));
        }
        var sizeCaptures = match.Groups["size"].Captures;
        var typeCaptures = match.Groups["sizeType"].Captures;
        for(int i = 0; i < sizeCaptures.Count; i++)
        {
            var type = typeCaptures[i].ValueSpan[0] switch {
                'i' => PrimitiveType.Integer,
                'm' => PrimitiveType.Modular,
                'f' => PrimitiveType.Fractional,
                _ => PrimitiveType.Symbolic
            };
            if(declaredExtents[type] is not null)
            {
                throw new ArgumentException($"The size of {type} elements is given more than once in '{sizes}'.", nameof(sizes));
            }
            var extent = ReadSize(sizes.Slice(sizeCaptures[i].ValueSpan));
            var anchor = activeAnchor!;
            if(!anchor.Memory.Resize(new(anchor, type, extent)))
            {
                throw new InvalidOperationException("Block does not fit in memory.");
            }
            declaredExtents[type] = extent;
        }
    }

    private BigInteger ReadSize(ReadOnlyMemory<char> sizeText)
    {
        if(identifierRegex.IsMatch(sizeText.Span) && FindBinding(bindingsNameTable.Add(sizeText)) is null)
        {
            throw new ArgumentException($"'{sizeText}' must be bound before it is used as an array size.", nameof(sizeText));
        }
        var binding = OperandToBinding(sizeText, "i".AsMemory());
        if(binding.Operand?.Source.TryGetImmediate(out int count) != true || count != 1)
        {
            throw new ArgumentException($"'{sizeText}' is not a single integer value.", nameof(sizeText));
        }
        return definitionMemory.Read<BigInteger>(new(binding.Data, PrimitiveType.Integer, 0)) ?? BigInteger.Zero;
    }

    private void ArrayLine(ReadOnlyMemory<char> line)
    {
        if(arrayLineRegex.Match(line) is not { Success: true } match)
        {
            throw new ArgumentException($"'{line}' is not recognized as array elements.", nameof(line));
        }
        var operandCaptures = match.Groups["op"].Captures;
        var typeCaptures = match.Groups["type"].Captures;
        for(int i = 0; i < operandCaptures.Count; i++)
        {
            InlineOperand(line.Slice(operandCaptures[i].ValueSpan), line.Slice(typeCaptures[i].ValueSpan));
        }
    }

    private void InlineOperand(ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        operandText = operandText.Trim();
        if(typeText.IsEmpty)
        {
            if(FindUntypedBinding(operandText) is { } untyped)
            {
                AppendDefinition(untyped);
                return;
            }
            if(GetBlockItems(operandText) is { } items && IsUntypedBlock(items))
            {
                // Each item with its own type
                foreach(var (itemText, itemTypeText) in items)
                {
                    InlineOperand(itemText, itemTypeText);
                }
                return;
            }
        }
        // Constants are appended to the array
        if(!IsSymbolName(operandText.Span.Trim()) && indexingOperand.IsMatch(operandText.Span))
        {
            throw new ArgumentException($"'{operandText}' is not a constant value.", nameof(operandText));
        }
        var operand = ParseOperandDefinition(operandText, typeText);
        if(!operand.Source.TryGetImmediate(out _))
        {
            throw new ArgumentException($"'{operandText}' is not bound to a constant value.", nameof(operandText));
        }
    }

    private bool IsUntyped(ReadOnlyMemory<char> operandText)
    {
        return FindUntypedBinding(operandText) is not null || (GetBlockItems(operandText) is { } items && IsUntypedBlock(items));
    }

    private BindingDefinition? FindUntypedBinding(ReadOnlyMemory<char> operandText)
    {
        if(identifierRegex.IsMatch(operandText.Span) && FindBinding(bindingsNameTable.Add(operandText)) is { Operand: null, Address: null, Indexed: null } untyped)
        {
            return untyped;
        }
        return null;
    }

    private bool IsUntypedBlock(List<(ReadOnlyMemory<char> Text, ReadOnlyMemory<char> Type)> items)
    {
        // Empty, or items that do not agree on a type
        OperandType? common = null;
        foreach(var (itemText, itemTypeText) in items)
        {
            if(itemTypeText.IsEmpty && FindUntypedBinding(itemText.Trim()) is not null)
            {
                return true;
            }
            if(GetKnownType(itemText, itemTypeText.IsEmpty ? null : ParseTypeName(itemTypeText), null) is not { } itemType)
            {
                continue;
            }
            if(common is { } known && known != itemType)
            {
                return true;
            }
            common = itemType;
        }
        return items.Count == 0;
    }
}
