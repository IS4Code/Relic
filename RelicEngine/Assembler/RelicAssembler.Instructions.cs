using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using RelicEngine.Execution;

namespace RelicEngine.Assembler;

partial class RelicAssembler
{
    // lang=regex
    const string atom = @"-?[\w.]+|'([^'\\]|\\.)+'|""([^""\\]|\\.)*""";

    // Unspecified type must be captured as empty
    // lang=regex
    const string operand = $@"(?<op>({atom})({ws}\[{group}\])*)({ws}:{ws}(?<type>[ifs]|m\d+)|(?<type>))";

    // lang=regex
    const string op = $@"{ws}{operand}{ws}";

    // lang=regex
    const string group = @"([^][]|(?<open>\[)|(?<-open>\]))*(?(open)(?!))";

    static readonly InstructionRegistry instructions = new() {
        { $@"{op}={op}(\+{op})+", OpCode.Add },
        { $@"{op}={op}(-{op})+", OpCode.Sub },
        { $@"{op}={op}(\*{op})+", OpCode.Mul },
        { $@"{op}={op}(/{op})+", OpCode.Div },
        { $@"{op}={op}(%{op})+", OpCode.Mod },
        { $@"{op}={op}(>{op})+", OpCode.Gt },
        { $@"{op}={op}(>={op})+", OpCode.Gte },
        { $@"{op}={op}(<{op})+", OpCode.Lt },
        { $@"{op}={op}(<={op})+", OpCode.Lte },
        { $@"{op}={op}(=={op})+", OpCode.Eq },
        { $@"{op}={op}(!={op})+", OpCode.Neq },
        { $@"{op}\+={op}(\+{op})*", OpCode.Add, true },
        { $@"{op}-={op}(\+{op})*", OpCode.Sub, true },
        { $@"{op}\*={op}(\*{op})*", OpCode.Mul, true },
        { $@"{op}/={op}(\*{op})*", OpCode.Div, true },
        { $@"{op}%={op}", OpCode.Mod, true },
        { $@"{op}={op}\+{ws}", OpCode.Incr },
        { $@"{op}={op}-{ws}", OpCode.Decr },
        // Before copy, which would take -x as an atom; -5 stays a negative literal
        { $@"{op}={ws}-(?!\d){op}", OpCode.Neg },
        { $@"{op}={ws}\^{op}", OpCode.Inv },
        { $@"{op}\+\+{ws}", OpCode.Incr, true },
        { $@"{op}--{ws}", OpCode.Decr, true },
        { $@"{op}=-{ws}", OpCode.Neg, true },
        { $@"{op}=\^{ws}", OpCode.Inv, true },
        { $@"{op}={op}", OpCode.Copy },
        { $@"({op}(,{op})*=)?(?<target>{op})\(({op}(,{op})*|{ws})\){ws}", OpCode.Call },
        { $@"{ws}\#{op}={op}", OpCode.ReDim },
        { $@"{ws}\#{op}\+={op}", OpCode.ReDimAdd },
        { $@"{ws}\#{op}-={op}", OpCode.ReDimSub },
        { $@"{op}={ws}\#{op}", OpCode.GetDim },
        { ws, OpCode.Nop }
    };

    static readonly OperandType booleanType = new(PrimitiveType.Modular, 2);

    static readonly Regex condRegex = new($@"^{op}\?{ws}", regexOptions);
    static readonly Regex tailRegex = new($@"^{ws}:", regexOptions);
    static readonly Regex instructionRegex = instructions.Regex;

    private void Instruction(ReadOnlyMemory<char> instruction)
    {
        var flags = InstructionFlags.None;

        (ReadOnlyMemory<char> operand, ReadOnlyMemory<char> type)? condition = null;
        if(condRegex.Match(instruction) is { Success: true } cond)
        {
            condition = (instruction.Slice(cond.Groups["op"].ValueSpan), instruction.Slice(cond.Groups["type"].ValueSpan));
            instruction = instruction.Slice(cond.Length);
            flags |= InstructionFlags.Conditional;
        }
        if(tailRegex.Match(instruction) is { Success: true } tail)
        {
            instruction = instruction.Slice(tail.Length);
            flags |= InstructionFlags.Tail;
        }

        if(instructionRegex.Match(instruction) is not { Success: true } instr)
        {
            throw new ArgumentException($"'{instruction}' is not recognized as an instruction.", nameof(instruction));
        }

        OpCode? opCode = null;
        foreach(Group group in instr.Groups)
        {
            if(group.Success && Int32.TryParse(group.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index > 0)
            {
                bool reflexive;
                (_, opCode, reflexive) = instructions[index - 1];
                if(reflexive)
                {
                    flags |= InstructionFlags.Reflexive;
                }
                break;
            }
        }

        if(opCode is not { } code)
        {
            throw new InvalidOperationException("Instruction cannot be parsed.");
        }

        var operandCaptures = instr.Groups["op"].Captures;
        var typeCaptures = instr.Groups["type"].Captures;
        var operandTexts = new List<(ReadOnlyMemory<char> operand, ReadOnlyMemory<char> type)>(operandCaptures.Count);
        var target = instr.Groups["target"];
        for(int i = 0; i < operandCaptures.Count; i++)
        {
            var operandText = (instruction.Slice(operandCaptures[i].ValueSpan), instruction.Slice(typeCaptures[i].ValueSpan));
            if(target.Success && operandCaptures[i].Index >= target.Index && operandCaptures[i].Index < target.Index + target.Length)
            {
                // Move call target to start
                operandTexts.Insert(0, operandText);
            }
            else
            {
                operandTexts.Add(operandText);
            }
        }

        if(code == OpCode.Call && FindIntrinsic(operandTexts[0].operand, operandTexts[0].type) is { } intrinsic)
        {
            // Inlined
            code = intrinsic;
            operandTexts.RemoveAt(0);
        }

        var anchor = activeAnchor!;
        var instructionSlot = anchorIndex.Symbolic++;

        var operands = new List<OperandDefinition>();
        if(condition is { } conditionOperand)
        {
            operands.Add(ParseOperandDefinition(conditionOperand.operand, conditionOperand.type, null, booleanType));
        }
        bool duplicated = (flags & InstructionFlags.Reflexive) != 0;
        for(int i = 0; i < operandTexts.Count; i++)
        {
            var (operandText, typeText) = operandTexts[i];
            int operandIndex = duplicated && i > 0 ? i + 1 : i;
            operands.Add(ParseOperandDefinition(operandText, typeText, OpCodeInfo.GetOverrideType(code, operandIndex), OpCodeInfo.GetInferredType(code, operandIndex)));
        }

        var definition = new Instruction(
            code,
            new(CollectionsMarshal.AsSpan(operands)),
            flags
        );
        if(!OpCodeInfo.IsValid(definition, out _))
        {
            throw new ArgumentException($"'{instruction}' has operand types that are not valid for {code}.", nameof(instruction));
        }
        anchor.SymbolicBlock.Write(instructionSlot, new(definition));
    }

    private OperandDefinition ParseOperandDefinition(ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText, OperandType? sourceType = null, OperandType? inferredType = null)
    {
        OperandType? type = typeText.IsEmpty ? null : ParseTypeName(typeText);
        if(sourceType is not null)
        {
            if(type is not { } declaredType)
            {
                throw new ArgumentException($"The type of '{operandText}' must be specified.", nameof(typeText));
            }
            return new(declaredType, ParseOperandSource(operandText, ref sourceType));
        }
        var source = ParseOperandSource(operandText, ref type, inferredType);
        return new(type ?? throw new ArgumentException($"The type of '{operandText}' cannot be determined.", nameof(typeText)), source);
    }

    private OperandType ParseTypeName(ReadOnlyMemory<char> typeText)
    {
        var span = typeText.Span;
        var type = span[0] switch {
            'i' => PrimitiveType.Integer,
            'm' => PrimitiveType.Modular,
            'f' => PrimitiveType.Fractional,
            's' => PrimitiveType.Symbolic,
            _ => throw new ArgumentException($"'{span[0]}' does not indicate a recognized primitive type.", nameof(typeText))
        };
        if(type == PrimitiveType.Modular)
        {
            var sizeSpan = span.Slice(1);
            if(!BigInteger.TryParse(sizeSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size.Sign <= 0)
            {
                throw new ArgumentException($"'{sizeSpan}' is not a valid positive integer.", nameof(typeText));
            }
            Program.Memory.RegisterModulus(size);
            return new(type, size);
        }
        else if(span.Length != 1)
        {
            throw new ArgumentException($"'{typeText}' is not a valid primitive type.", nameof(typeText));
        }
        return type;
    }

    // lang=regex
    const string expr = @"([^][+*]|(?(open)[+*]|(?!))|(?<open>\[)|(?<-open>\]))+(?(open)(?!))";
    static readonly Regex indexingOperand = new($@"^(?<anchor>{expr}){ws}\[{ws}((?<offset>{expr})({ws}\+{ws}(?<row>{expr})({ws}\*{ws}(?<stride>{expr}))?)?)?{ws}\]$", regexOptions);
    private OperandSource ParseOperandSource(ReadOnlyMemory<char> operand, OperandType? type)
    {
        return ParseOperandSource(operand, ref type);
    }

    private OperandSource ParseOperandSource(ReadOnlyMemory<char> operand, ref OperandType? type, OperandType? inferredType = null)
    {
        operand = operand.Trim();
        if(indexingOperand.Match(operand) is not { Success: true } match)
        {
            return Constant(operand, ref type, inferredType);
        }
        var anchor = ParseIndexPart(operand.Slice(match.Groups["anchor"].ValueSpan), PrimitiveType.Symbolic);
        var offset = match.Groups["offset"] is { Success: true } offsetGroup ? ParseIndexPart(operand.Slice(offsetGroup.ValueSpan), PrimitiveType.Integer) : null;
        var row = match.Groups["row"] is { Success: true } rowGroup ? ParseIndexPart(operand.Slice(rowGroup.ValueSpan), PrimitiveType.Integer) : null;
        var stride = match.Groups["stride"] is { Success: true } strideGroup ? ParseIndexPart(operand.Slice(strideGroup.ValueSpan), PrimitiveType.Integer) : null;
        return new(anchor, offset, row, stride);
    }

    private OperandSource ParseIndexPart(ReadOnlyMemory<char> operand, OperandType type)
    {
        var source = ParseOperandSource(operand, type);
        if(source.TryGetImmediate(out int count) && count != 1)
        {
            throw new ArgumentException($"'{operand}' must be a single value in an index.", nameof(operand));
        }
        return source;
    }

    static readonly Regex identifierRegex = new(@"^[^\W\d]\w*$", regexOptions);
    private OperandSource Constant(ReadOnlyMemory<char> literal, ref OperandType? type, OperandType? inferredType = null)
    {
        var span = literal.Span;
        if(identifierRegex.IsMatch(span))
        {
            return UseBinding(literal, ref type, inferredType);
        }
        var anchor = activeAnchor!;
        PrimitiveType primitiveType = type ??= DetectType(span);
        ref var index = ref anchorIndex[primitiveType];
        switch(primitiveType)
        {
            case PrimitiveType.Integer when TryParseInteger(span, out var integer, NumberStyles.AllowLeadingSign):
                anchor.IntegerBlock.Write(index++, integer);
                return OperandSource.SingleImmediate;
            case PrimitiveType.Modular when TryParseModular(span, out var integer, ref type):
                Program.Memory.RegisterModulus(type.GetValueOrDefault().Size);
                anchor.ModularBlock.Write(index++, integer);
                return OperandSource.SingleImmediate;
            case PrimitiveType.Fractional when TryParseFractional(span, out var fractional):
                anchor.FractionalBlock.Write(index++, fractional);
                return OperandSource.SingleImmediate;
            case PrimitiveType.Symbolic when TryParseCharacter(span, out var rune):
                anchor.SymbolicBlock.Write(index++, SymbolCache.Runes[rune]);
                return OperandSource.SingleImmediate;
            case PrimitiveType.Symbolic when TryUnescape(span, '"', out var text):
                int count = 0;
                foreach(var character in text.EnumerateRunes())
                {
                    // Constant rune symbol
                    anchor.SymbolicBlock.Write(index++, SymbolCache.Runes[character]);
                    count++;
                }
                return new(count);
        }
        throw new ArgumentException($"'{literal}' is not a valid {primitiveType} literal.", nameof(literal));
    }

    private static PrimitiveType DetectType(ReadOnlySpan<char> span)
    {
        if(!span.IsEmpty && span[0] is '\'' or '"')
        {
            return PrimitiveType.Symbolic;
        }
        if(span.StartsWith("0.", StringComparison.Ordinal))
        {
            return PrimitiveType.Fractional;
        }
        if(span.Contains('_'))
        {
            return PrimitiveType.Modular;
        }
        return PrimitiveType.Integer;
    }

    private static bool TryParseInteger(ReadOnlySpan<char> span, out BigInteger value, NumberStyles numberStyles = NumberStyles.None)
    {
        return
            BigInteger.TryParse(span, numberStyles, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseModular(ReadOnlySpan<char> span, out BigInteger value, ref OperandType? type)
    {
        var mod = type.GetValueOrDefault().Size;
        int separatorAt = span.IndexOf('_');
        if(separatorAt != -1)
        {
            if(
                !TryParseInteger(span.Slice(separatorAt + 1), out var parsedMod) ||
                parsedMod.Sign <= 0 ||
                (!mod.IsZero && parsedMod != mod)
            )
            {
                value = default;
                return false;
            }
            mod = parsedMod;
            span = span.Slice(0, separatorAt);
        }
        if(!TryParseInteger(span, out value) || value.Sign < 0 || value >= mod)
        {
            return false;
        }
        type = new OperandType(PrimitiveType.Modular, mod);
        return true;
    }

    private static bool TryParseCharacter(ReadOnlySpan<char> span, out Rune value)
    {
        if(
            !TryUnescape(span, '\'', out var text) ||
            Rune.DecodeFromUtf16(text, out value, out int consumed) != OperationStatus.Done ||
            consumed != text.Length
        )
        {
            value = default;
            return false;
        }
        return true;
    }

    private static bool TryUnescape(ReadOnlySpan<char> span, char quote, [MaybeNullWhen(false)] out string value)
    {
        value = null;
        if(span.Length < 2 || span[0] != quote || span[^1] != quote)
        {
            return false;
        }
        span = span[1..^1];
        var builder = new StringBuilder(span.Length);
        for(int i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if(c == quote)
            {
                return false;
            }
            if(c != '\\')
            {
                builder.Append(c);
                continue;
            }
            if(++i >= span.Length)
            {
                return false;
            }
            switch(span[i])
            {
                case '\'': builder.Append('\''); break;
                case '"': builder.Append('"'); break;
                case '\\': builder.Append('\\'); break;
                case '0': builder.Append('\0'); break;
                case 'n': builder.Append('\n'); break;
                case 'r': builder.Append('\r'); break;
                case 't': builder.Append('\t'); break;
                case 'u':
                case 'U':
                {
                    int length = span[i] == 'u' ? 4 : 8;
                    if(
                        i + length >= span.Length ||
                        !UInt32.TryParse(span.Slice(i + 1, length), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code)
                    )
                    {
                        return false;
                    }
                    if(length == 4)
                    {
                        builder.Append((char)code);
                    }
                    else if(Rune.TryCreate(code, out var rune))
                    {
                        builder.Append(rune.ToString());
                    }
                    else
                    {
                        return false;
                    }
                    i += length;
                    break;
                }
                default:
                    return false;
            }
        }
        value = builder.ToString();
        return true;
    }

    private static bool TryParseFractional(ReadOnlySpan<char> span, out Fractional value)
    {
        if(!span.StartsWith("0.", StringComparison.Ordinal))
        {
            value = default;
            return false;
        }
        span = span.Slice(2);
        if(!TryParseInteger(span, out var numerator))
        {
            value = default;
            return false;
        }
        value = new((ulong)((numerator << 64) / BigInteger.Pow(10, span.Length)));
        return true;
    }

    sealed class InstructionRegistry : List<(string pattern, OpCode opCode, bool reflexive)>
    {
        Regex? regex;
        public Regex Regex => regex ??= BuildRegex();

        readonly Dictionary<(OpCode opCode, bool reflexive), string> patterns = new();

        public void Add([StringSyntax("Regex")] string pattern, OpCode opCode, bool reflexive = false)
        {
            base.Add((pattern, opCode, reflexive));
            patterns.Add((opCode, reflexive), pattern);
        }

        private Regex BuildRegex()
        {
            var sb = new StringBuilder();
            sb.Append("^(");
            bool first = true;
            int index = 1;
            foreach(var (pattern, _, _) in this)
            {
                if(first)
                {
                    first = false;
                }
                else
                {
                    sb.Append('|');
                }

                sb.Append("(?<");
                sb.Append(index++);
                sb.Append('>');
                sb.Append(pattern);
                sb.Append(')');
            }
            sb.Append(")$");
            return new(sb.ToString(), regexOptions);
        }
    }
}
