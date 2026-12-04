using System;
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
    // Unspecified type must be captured as empty
    // lang=regex
    const string op = $@"{ws}(?<op>-?[\w.]+({ws}\[{group}\])*)({ws}:{ws}(?<type>[ifs]|m\d+)|(?<type>)){ws}";

    // lang=regex
    const string group = @"([^][]|(?<open>\[)|(?<-open>\]))*(?(open)(?!))";

    static readonly InstructionRegistry instructions = new() {
        { $@"{op}={op}", OpCode.Copy },
        { $@"{op}={op}(\+{op})+", OpCode.Add },
        { $@"{op}={op}(-{op})+", OpCode.Sub },
        { $@"{op}={op}(\*{op})+", OpCode.Mul },
        { $@"{op}={op}(/{op})+", OpCode.Div },
        { $@"{op}={op}(%{op})+", OpCode.Mod },
        { $@"{op}\+={op}(\+{op})*", OpCode.Add, true },
        { $@"{op}-={op}(\+{op})*", OpCode.Sub, true },
        { $@"{op}\*={op}(\*{op})*", OpCode.Mul, true },
        { $@"{op}/={op}(\*{op})*", OpCode.Div, true },
        { $@"{op}\({ws}\){ws}", OpCode.Call },
        { $@":{ws}{op}\({ws}\){ws}", OpCode.Jump },
        { $@"{op}\({op}\){ws}", OpCode.SysCall },
        { $@"{ws}:{ws}{op}\({op}\){ws}", OpCode.SysJump },
        { $@"{ws}:{ws}", OpCode.Ret }
    };

    static readonly Regex condRegex = new($@"^{op}\?{ws}", regexOptions);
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

        var anchor = activeAnchor!;
        var instructionSlot = anchorIndex.Symbolic++;

        var operands = new List<OperandDefinition>();
        if(condition is { } conditionOperand)
        {
            operands.Add(ParseOperandDefinition(conditionOperand.operand, conditionOperand.type));
        }
        var operandCaptures = instr.Groups["op"].Captures;
        var typeCaptures = instr.Groups["type"].Captures;
        for(int i = 0; i < operandCaptures.Count; i++)
        {
            operands.Add(ParseOperandDefinition(instruction.Slice(operandCaptures[i].ValueSpan), instruction.Slice(typeCaptures[i].ValueSpan)));
        }

        var definition = new Instruction(
            opCode ?? throw new InvalidOperationException("Instruction cannot be parsed."),
            new(CollectionsMarshal.AsSpan(operands)),
            flags
        );
        anchor.SymbolicBlock.Write(instructionSlot, new(definition));
    }

    private OperandDefinition ParseOperandDefinition(ReadOnlyMemory<char> operandText, ReadOnlyMemory<char> typeText)
    {
        var span = typeText.Span;
        PrimitiveType? type = null;
        BigInteger size = default;
        if(!span.IsEmpty)
        {
            type = ParseTypeName(typeText, out size);
        }
        var source = ParseOperandSource(operandText, ref type, ref size);
        return new(type ?? throw new ArgumentException($"The type of '{operandText}' cannot be determined.", nameof(typeText)), source, size);
    }

    private PrimitiveType ParseTypeName(ReadOnlyMemory<char> typeText, out BigInteger size)
    {
        var span = typeText.Span;
        var type = span[0] switch {
            'i' => PrimitiveType.Integer,
            'm' => PrimitiveType.Modular,
            'f' => PrimitiveType.Fractional,
            's' => PrimitiveType.Symbolic,
            _ => throw new ArgumentException($"'{span[0]}' does not indicate a recognized primitive type.", nameof(typeText))
        };
        size = default;
        if(type == PrimitiveType.Modular)
        {
            var sizeSpan = span.Slice(1);
            if(!BigInteger.TryParse(sizeSpan, NumberStyles.None, CultureInfo.InvariantCulture, out size) || size.Sign <= 0)
            {
                throw new ArgumentException($"'{sizeSpan}' is not a valid positive integer.", nameof(typeText));
            }
            Program.Memory.RegisterModulus(size);
        }
        else if(span.Length != 1)
        {
            throw new ArgumentException($"'{typeText}' is not a valid primitive type.", nameof(typeText));
        }
        return type;
    }

    // lang=regex
    const string expr = @"([^][+*]|(?(open)[+*]|(?!))|(?<open>\[)|(?<-open>\]))+(?(open)(?!))";
    static readonly Regex indexingOperand = new($@"^(?<anchor>{expr}){ws}\[{ws}(?<offset>{expr})({ws}\+{ws}(?<row>{expr})({ws}\*{ws}(?<stride>{expr}))?)?{ws}\]$", regexOptions);
    private OperandSource ParseOperandSource(ReadOnlyMemory<char> operand, PrimitiveType type, BigInteger size)
    {
        PrimitiveType? nullableType = type;
        return ParseOperandSource(operand, ref nullableType, ref size);
    }

    private OperandSource ParseOperandSource(ReadOnlyMemory<char> operand, ref PrimitiveType? type, ref BigInteger size)
    {
        operand = operand.Trim();
        if(indexingOperand.Match(operand) is not { Success: true } match)
        {
            Constant(operand, ref type, ref size);
            return OperandSource.Immediate;
        }
        var anchor = ParseOperandSource(operand.Slice(match.Groups["anchor"].ValueSpan), PrimitiveType.Symbolic, default);
        var offset = ParseOperandSource(operand.Slice(match.Groups["offset"].ValueSpan), PrimitiveType.Integer, default);
        var row = match.Groups["row"] is { Success: true } rowGroup ? ParseOperandSource(operand.Slice(rowGroup.ValueSpan), PrimitiveType.Integer, default) : null;
        var stride = match.Groups["stride"] is { Success: true } strideGroup ? ParseOperandSource(operand.Slice(strideGroup.ValueSpan), PrimitiveType.Integer, default) : null;
        return new(anchor, offset, row, stride);
    }

    static readonly Regex identifierRegex = new(@"^[^\W\d]\w*$", regexOptions);
    private void Constant(ReadOnlyMemory<char> literal, ref PrimitiveType? type, ref BigInteger size)
    {
        var span = literal.Span;
        var anchor = activeAnchor!;
        var actualType = type ??= DetectType(span);
        ref var index = ref anchorIndex[actualType];
        switch(actualType)
        {
            case PrimitiveType.Integer when TryParseInteger(span, out var integer, NumberStyles.AllowLeadingSign):
                anchor.IntegerBlock.Write(index++, integer);
                return;
            case PrimitiveType.Modular when TryParseModular(span, out var integer, ref size):
                Program.Memory.RegisterModulus(size);
                anchor.ModularBlock.Write(index++, integer);
                return;
            case PrimitiveType.Fractional when TryParseFractional(span, out var fractional):
                anchor.FractionalBlock.Write(index++, fractional);
                return;
            case PrimitiveType.Symbolic when identifierRegex.IsMatch(span):
                ResolveSymbol(literal, new(anchor.SymbolicBlock, index++));
                return;
        }
        throw new ArgumentException($"'{literal}' is not a valid {actualType} literal.", nameof(literal));
    }

    private static PrimitiveType DetectType(ReadOnlySpan<char> span)
    {
        if(identifierRegex.IsMatch(span))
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

    private static bool TryParseModular(ReadOnlySpan<char> span, out BigInteger value, ref BigInteger mod)
    {
        int separatorAt = span.IndexOf('_');
        if(separatorAt == -1)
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
        return
            TryParseInteger(span, out value)
            && value.Sign >= 0 && value < mod;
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
