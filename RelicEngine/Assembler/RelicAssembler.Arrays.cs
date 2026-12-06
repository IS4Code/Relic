using System;
using System.Numerics;
using System.Text.RegularExpressions;
using RelicEngine.Execution;
using RelicEngine.Memory;

namespace RelicEngine.Assembler;

partial class RelicAssembler
{
    // lang=regex
    const string separator = @"(\s|/\*[^*]*\*+([^/*][^*]*\*+)*/)+";

    // lang=regex
    const string arrayItem = $@"((?<op>""([^""\\]|\\.)*"")(?<type>)|{operand})";

    static readonly Regex arrayLineRegex = new($@"^{ws}{arrayItem}({separator}{arrayItem})*{ws}$", regexOptions);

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
            var operandText = line.Slice(operandCaptures[i].ValueSpan);
            if(operandText.Span[0] == '"')
            {
                InlineString(operandText);
            }
            else
            {
                InlineOperand(operandText, line.Slice(typeCaptures[i].ValueSpan));
            }
        }
    }

    private void InlineString(ReadOnlyMemory<char> literal)
    {
        if(!TryUnescape(literal.Span, '"', out var text))
        {
            throw new ArgumentException($"{literal} is not a valid string literal.", nameof(literal));
        }
        var block = activeAnchor!.SymbolicBlock;
        foreach(var rune in text.EnumerateRunes())
        {
            block.Write(anchorIndex.Symbolic++, SymbolCache.Runes[rune]);
        }
    }

    private void InlineOperand(ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        if(identifierRegex.IsMatch(operandText.Span) && FindBinding(bindingsNameTable.Add(operandText)) is null)
        {
            // Reserve the element slot
            OperandType? slotType = typeText.IsEmpty ? null : ParseTypeName(typeText);
            UseBinding(operandText, ref slotType);
            return;
        }

        // Make previous elements visible to the operand
        FlushElements();

        var binding = OperandToBinding(operandText, typeText);
        var cursor = default(Typed<BigInteger>);
        var address = EvaluateOperand(binding.Operand, binding.Data, ref cursor);

        var anchor = activeAnchor!;
        var type = binding.Operand.Type.PrimitiveType;
        var index = anchorIndex[type]++;
        var memory = address.Anchor?.Memory;
        switch(type)
        {
            case PrimitiveType.Integer or PrimitiveType.Modular when memory?.Read<BigInteger>(address) is { } integer:
                ((Block<BigInteger>)anchor[type]).Write(index, integer);
                break;
            case PrimitiveType.Fractional when memory?.Read<Fractional>(address) is { } fractional:
                anchor.FractionalBlock.Write(index, fractional);
                break;
            case PrimitiveType.Symbolic when memory?.Read<Symbol>(address) is { } symbol:
                anchor.SymbolicBlock.Write(index, symbol);
                break;
            default:
                throw new ArgumentException($"'{operandText}' cannot be resolved.", nameof(operandText));
        }
    }

    private static LogicalAddress EvaluateOperand(OperandDefinition definition, Anchor constants, ref Typed<BigInteger> cursor)
    {
        var type = definition.Type.PrimitiveType;
        if(definition.Source.Data is not { } data)
        {
            return new(constants, type, cursor[type]++);
        }

        // Read all operands fully first
        var anchorSymbol = ReadValue<Symbol>(EvaluateOperand(new(PrimitiveType.Symbolic, data.Anchor), constants, ref cursor));

        bool invalid = false;
        var offset = EvaluateInteger(data.Offset, constants, ref cursor, ref invalid) ?? BigInteger.Zero;
        var row = EvaluateInteger(data.Row, constants, ref cursor, ref invalid) ?? BigInteger.Zero;
        var stride = EvaluateInteger(data.Stride, constants, ref cursor, ref invalid) ?? BigInteger.One;

        if(invalid || anchorSymbol?.Value is not Anchor anchor)
        {
            return LogicalAddress.Null;
        }
        return new(anchor, type, offset + row * stride);
    }

    private static BigInteger? EvaluateInteger(OperandSource? source, Anchor constants, ref Typed<BigInteger> cursor, ref bool invalid)
    {
        if(source is null)
        {
            return null;
        }
        var result = ReadValue<BigInteger>(EvaluateOperand(new(PrimitiveType.Integer, source), constants, ref cursor));
        if(result is null)
        {
            invalid = true;
        }
        return result;
    }

    private static T? ReadValue<T>(LogicalAddress address) where T : struct, IEquatable<T>
    {
        return address.Anchor?.Memory.Read<T>(address);
    }
}
