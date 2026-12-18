using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using RelicEngine.Execution;
using RelicEngine.Library;
using RelicEngine.Resources;

namespace RelicEngine.Assembler;

public static class SymbolFormatter
{
    public static Symbol Parse(ReadOnlySpan<char> address)
    {
        if(address.Length >= 2 && address[1] == ':')
        {
            var local = address.Slice(2);
            switch(address[0])
            {
                case 'u':
                case 'U':
                    if(Int32.TryParse(local, NumberStyles.None, CultureInfo.InvariantCulture, out var code) && Rune.TryCreate(code, out var rune))
                    {
                        return SymbolCache.Runes[rune];
                    }
                    break;
                case 'f':
                case 'F':
                    if(Namespace.TryGetFunction(local.ToString(), out var function))
                    {
                        return new(function);
                    }
                    break;
                case 'i':
                case 'I':
                    if(TryParseInstruction(local, out var instruction))
                    {
                        return instruction;
                    }
                    break;
                case 'r':
                case 'R':
                    return SymbolCache.Paths[local.ToString()];
            }
        }
        return unknownTable[address.ToString()];
    }

    public static bool IsUnknown(Symbol symbol)
    {
        return symbol.Value is Unknown;
    }

    public static string? ToString(Symbol symbol)
    {
        switch(symbol.Value)
        {
            case Rune rune:
                return String.Create(CultureInfo.InvariantCulture, $"u:{rune.Value}");
            case OpCode opCode when Enum.IsDefined(opCode):
                return "i:" + GetName(opCode);
            case Instruction instruction:
                var builder = new StringBuilder();
                return TryFormatInstruction(builder, instruction) ? builder.ToString() : null;
            case SystemFunction function when function.Name is { } name && Namespace.TryGetFunction(name, out var found) && found == function:
                return "f:" + name;
            case ResourcePath path:
                return "r:" + path.Path;
            case Unknown unknown:
                return unknown.Address;
        }
        return null;
    }

    static readonly SymbolCache.Table<string> unknownTable = new(x => new Unknown(x), StringComparer.OrdinalIgnoreCase);

    sealed record class Unknown(string Address);

    static readonly Dictionary<string, OpCode> opCodes = Enum.GetValues<OpCode>().ToDictionary(GetName, StringComparer.OrdinalIgnoreCase);

    private static string GetName(OpCode opCode) => opCode.ToString().ToLowerInvariant();

    private static bool TryParseInstruction(ReadOnlySpan<char> text, out Symbol symbol)
    {
        symbol = default;
        int nameEnd = text.IndexOfAny(":?=[");
        if(nameEnd == -1)
        {
            nameEnd = text.Length;
        }
        if(!opCodes.TryGetValue(text.Slice(0, nameEnd).ToString(), out var opCode))
        {
            return false;
        }
        text = text.Slice(nameEnd);
        if(text.IsEmpty)
        {
            // Just the opcode
            symbol = SymbolCache.OpCodes[opCode];
            return true;
        }
        // Flags in assembly order
        InstructionFlags flags = 0;
        if(TryRead(ref text, '?'))
        {
            flags |= InstructionFlags.Conditional;
        }
        if(TryRead(ref text, ':'))
        {
            flags |= InstructionFlags.Returning;
        }
        if(TryRead(ref text, '='))
        {
            flags |= InstructionFlags.Reflexive;
        }
        if(!TryRead(ref text, '['))
        {
            return false;
        }
        var operands = new List<OperandDefinition>();
        if(!TryRead(ref text, ']'))
        {
            do
            {
                if(!TryParseOperand(ref text, out var operand))
                {
                    return false;
                }
                operands.Add(operand);
            }
            while(TryRead(ref text, ','));
            if(!TryRead(ref text, ']'))
            {
                return false;
            }
        }
        if(!text.IsEmpty)
        {
            return false;
        }
        symbol = SymbolCache.Instructions[new(opCode, new(CollectionsMarshal.AsSpan(operands)), flags)];
        return true;
    }

    private static bool TryParseOperand(ref ReadOnlySpan<char> text, out OperandDefinition operand)
    {
        operand = default;
        if(!TryParseSource(ref text, out var source) || !TryRead(ref text, ':'))
        {
            return false;
        }
        int typeEnd = text.IndexOfAny(",]");
        if(typeEnd == -1 || !TryParseType(text.Slice(0, typeEnd), out var type))
        {
            return false;
        }
        text = text.Slice(typeEnd);
        operand = new(type, source);
        return true;
    }

    private static bool TryParseType(ReadOnlySpan<char> text, out OperandType type)
    {
        type = default;
        if(text.Length == 1)
        {
            PrimitiveType? primitive = Char.ToLowerInvariant(text[0]) switch {
                'i' => PrimitiveType.Integer,
                'f' => PrimitiveType.Fractional,
                's' => PrimitiveType.Symbolic,
                _ => null
            };
            if(primitive is not { } known)
            {
                return false;
            }
            type = known;
            return true;
        }
        if(
            text.Length < 2 ||
            Char.ToLowerInvariant(text[0]) != 'm' ||
            !BigInteger.TryParse(text.Slice(1), NumberStyles.None, CultureInfo.InvariantCulture, out var size) ||
            size.Sign <= 0
        )
        {
            return false;
        }
        type = new(PrimitiveType.Modular, size);
        return true;
    }

    private static bool TryParseSource(ref ReadOnlySpan<char> text, out OperandSource source)
    {
        source = OperandSource.SingleImmediate;
        int digits = text.IndexOfAnyExceptInRange('0', '9');
        if(digits == -1)
        {
            digits = text.Length;
        }
        if(!Int32.TryParse(text.Slice(0, digits), NumberStyles.None, CultureInfo.InvariantCulture, out int count))
        {
            return false;
        }
        text = text.Slice(digits);
        source = new(count);
        while(TryRead(ref text, '['))
        {
            if(!TryParseSum(ref text, out var sum) || !TryRead(ref text, ']'))
            {
                return false;
            }
            source = new(source, sum);
        }
        return true;
    }

    private static bool TryParseSum(ref ReadOnlySpan<char> text, out IndexSum sum)
    {
        sum = default;
        if(!text.IsEmpty && text[0] == ']')
        {
            return true;
        }
        var terms = new List<IndexProduct>();
        var factors = new List<OperandSource>();
        do
        {
            factors.Clear();
            do
            {
                if(!TryParseSource(ref text, out var factor))
                {
                    return false;
                }
                factors.Add(factor);
            }
            while(TryRead(ref text, '*'));
            terms.Add(new(CollectionsMarshal.AsSpan(factors)));
        }
        while(TryRead(ref text, '+'));
        sum = new(terms);
        return true;
    }

    private static bool TryRead(ref ReadOnlySpan<char> text, char c)
    {
        if(text.IsEmpty || text[0] != c)
        {
            return false;
        }
        text = text.Slice(1);
        return true;
    }

    private static bool TryFormatInstruction(StringBuilder builder, Instruction instruction)
    {
        if(!Enum.IsDefined(instruction.OpCode) || (instruction.Flags & ~(InstructionFlags.Returning | InstructionFlags.Conditional | InstructionFlags.Reflexive)) != 0)
        {
            return false;
        }
        builder.Append("i:");
        builder.Append(GetName(instruction.OpCode));
        if(instruction.Conditional)
        {
            builder.Append('?');
        }
        if(instruction.Returning)
        {
            builder.Append(':');
        }
        if(instruction.Reflexive)
        {
            builder.Append('=');
        }
        builder.Append('[');
        for(int i = 0; i < instruction.Operands.Count; i++)
        {
            if(i > 0)
            {
                builder.Append(',');
            }
            var (type, source) = instruction.Operands[i];
            if(!TryFormatSource(builder, source) || !TryFormatType(builder, type))
            {
                return false;
            }
        }
        builder.Append(']');
        return true;
    }

    private static bool TryFormatType(StringBuilder builder, OperandType type)
    {
        switch(type.PrimitiveType)
        {
            case PrimitiveType.Integer when type.Size.IsZero:
                builder.Append(":i");
                return true;
            case PrimitiveType.Fractional when type.Size.IsZero:
                builder.Append(":f");
                return true;
            case PrimitiveType.Symbolic when type.Size.IsZero:
                builder.Append(":s");
                return true;
            case PrimitiveType.Modular when type.Size.Sign > 0:
                builder.Append(CultureInfo.InvariantCulture, $":m{type.Size}");
                return true;
        }
        return false;
    }

    private static bool TryFormatSource(StringBuilder builder, OperandSource source)
    {
        if(source.TryGetImmediate(out int count))
        {
            builder.Append(CultureInfo.InvariantCulture, $"{count}");
            return true;
        }
        if(!source.TryGetIndex(out var index) || !TryFormatSource(builder, index.Anchor))
        {
            return false;
        }
        builder.Append('[');
        for(int i = 0; i < index.Sum.Count; i++)
        {
            if(i > 0)
            {
                builder.Append('+');
            }
            var product = index.Sum[i];
            for(int j = 0; j < product.Count; j++)
            {
                if(j > 0)
                {
                    builder.Append('*');
                }
                if(!TryFormatSource(builder, product[j]))
                {
                    return false;
                }
            }
        }
        builder.Append(']');
        return true;
    }
}
