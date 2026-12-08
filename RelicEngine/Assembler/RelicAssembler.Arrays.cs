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

    static readonly Regex arrayLineRegex = new($@"^{ws}{operand}({separator}{operand})*{ws}$", regexOptions);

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
        if(identifierRegex.IsMatch(operandText.Span) && FindBinding(bindingsNameTable.Add(operandText)) is null)
        {
            // Reserve the element slot
            if(typeText.IsEmpty)
            {
                throw new ArgumentException($"The type of '{operandText}' must be specified before it is defined.", nameof(typeText));
            }
            UseBinding(operandText, ParseTypeName(typeText));
            return;
        }

        // Make previous elements visible to the operand
        FlushElements();

        var binding = OperandToBinding(operandText, typeText);
        var cursor = default(Typed<BigInteger>);
        var address = EvaluateOperand(binding.Operand, binding.Data, ref cursor);

        var anchor = activeAnchor!;
        var type = binding.Operand.Type.PrimitiveType;
        var memory = address.Anchor?.Memory;
        // All values of an immediate block
        if(!binding.Operand.Source.TryGetImmediate(out int count))
        {
            count = 1;
        }
        for(int i = 0; i < count; i++)
        {
            var element = address with { Index = address.Index + i };
            var index = anchorIndex[type]++;
            switch(type)
            {
                case PrimitiveType.Integer or PrimitiveType.Modular when memory?.Read<BigInteger>(element) is { } integer:
                    ((Block<BigInteger>)anchor[type]).Write(index, integer);
                    break;
                case PrimitiveType.Fractional when memory?.Read<Fractional>(element) is { } fractional:
                    anchor.FractionalBlock.Write(index, fractional);
                    break;
                case PrimitiveType.Symbolic when memory?.Read<Symbol>(element) is { } symbol:
                    anchor.SymbolicBlock.Write(index, symbol);
                    break;
                default:
                    throw new ArgumentException($"'{operandText}' cannot be resolved.", nameof(operandText));
            }
        }
    }

    private static LogicalAddress EvaluateOperand(OperandDefinition definition, Anchor constants, ref Typed<BigInteger> cursor)
    {
        var type = definition.Type.PrimitiveType;
        var source = definition.Source;
        if(source.TryGetImmediate(out int count))
        {
            var index = cursor[type];
            cursor[type] += count;
            return new(constants, type, index);
        }
        if(!source.TryGetIndex(out var data))
        {
            return LogicalAddress.Null;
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
