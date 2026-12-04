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
    // TODO Optional type
    // lang=regex
    const string op = $@"{ws}(?<op>[\s\w.+*\[\]-]+:([ifs]|m\d+)){ws}";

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

        ReadOnlyMemory<char>? condition = null;
        if(condRegex.Match(instruction) is { Success: true } cond)
        {
            condition = instruction.Slice(cond.Groups["op"].ValueSpan);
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
            operands.Add(ParseOperandDefinition(conditionOperand));
        }
        foreach(Capture capture in instr.Groups["op"].Captures)
        {
            operands.Add(ParseOperandDefinition(instruction.Slice(capture.ValueSpan)));
        }

        var definition = new Instruction(
            opCode ?? throw new InvalidOperationException("Instruction cannot be parsed."),
            new(CollectionsMarshal.AsSpan(operands)),
            flags
        );
        anchor.SymbolicBlock.Write(instructionSlot, new(definition));
    }

    private OperandDefinition ParseOperandDefinition(ReadOnlyMemory<char> operand)
    {
        var span = operand.Span;
        int typeAt = span.LastIndexOf(':');
        if(typeAt == -1 || typeAt + 1 >= operand.Length)
        {
            throw new ArgumentException($"'{operand}' is not recognized as an operand.", nameof(operand));
        }
        var typeChar = span[typeAt + 1];
        var type = typeChar switch {
            'i' => PrimitiveType.Integer,
            'm' => PrimitiveType.Modular,
            'f' => PrimitiveType.Fractional,
            's' => PrimitiveType.Symbolic,
            _ => throw new ArgumentException($"'{typeChar}' does not indicate a recognized primitive type.", nameof(operand))
        };
        BigInteger size = default;
        if(type == PrimitiveType.Modular)
        {
            var sizeSpan = span.Slice(typeAt + 2);
            if(!BigInteger.TryParse(sizeSpan, NumberStyles.None, CultureInfo.InvariantCulture, out size) || size.Sign <= 0)
            {
                throw new ArgumentException($"'{sizeSpan}' is not a valid positive integer.", nameof(operand));
            }
            Program.Memory.RegisterModulus(size);
        }
        else if(typeAt + 2 != operand.Length)
        {
            throw new ArgumentException($"'{span.Slice(typeAt + 1)}' is not a valid primitive type.", nameof(operand));
        }
        operand = operand.Slice(0, typeAt);
        return new(type, ParseOperandSource(operand, type, size), size);
    }

    // lang=regex
    const string expr = @"([^][+*]+|(?(open)[+*]|(?!))|(?<open>\[)|(?<-open>\]))+(?(open)(?!))";
    static readonly Regex indexingOperand = new($@"^(?<anchor>{expr}){ws}\[{ws}(?<offset>{expr})({ws}\+{ws}(?<row>{expr})({ws}\*{ws}(?<stride>{expr}))?)?{ws}\]$", regexOptions);
    private OperandSource ParseOperandSource(ReadOnlyMemory<char> operand, PrimitiveType type, BigInteger size)
    {
        operand = operand.Trim();
        if(indexingOperand.Match(operand) is not { Success: true } match)
        {
            Constant(operand, type, size);
            return OperandSource.Immediate;
        }
        var anchor = ParseOperandSource(operand.Slice(match.Groups["anchor"].ValueSpan), PrimitiveType.Symbolic, default);
        var offset = ParseOperandSource(operand.Slice(match.Groups["offset"].ValueSpan), PrimitiveType.Integer, default);
        var row = match.Groups["row"] is { Success: true } rowGroup ? ParseOperandSource(operand.Slice(rowGroup.ValueSpan), PrimitiveType.Integer, default) : null;
        var stride = match.Groups["stride"] is { Success: true } strideGroup ? ParseOperandSource(operand.Slice(strideGroup.ValueSpan), PrimitiveType.Integer, default) : null;
        return new(anchor, offset, row, stride);
    }

    static readonly Regex identifierRegex = new(@"^[^\W\d]\w*$", regexOptions);
    private void Constant(ReadOnlyMemory<char> literal, PrimitiveType type, BigInteger size)
    {
        var span = literal.Span;
        var anchor = activeAnchor!;
        ref var index = ref anchorIndex[type];
        switch(type)
        {
            case PrimitiveType.Integer when TryParseInteger(span, out var integer, NumberStyles.AllowLeadingSign):
                anchor.IntegerBlock.Write(index++, integer);
                return;
            case PrimitiveType.Modular when TryParseModular(span, out var integer, size):
                anchor.ModularBlock.Write(index++, integer);
                return;
            case PrimitiveType.Fractional when TryParseFractional(span, out var fractional):
                anchor.FractionalBlock.Write(index++, fractional);
                return;
            case PrimitiveType.Symbolic when identifierRegex.IsMatch(span):
                ResolveSymbol(literal, new(anchor.SymbolicBlock, index++));
                return;
        }
        throw new ArgumentException($"'{literal}' is not a valid {type} literal.", nameof(literal));
    }

    private static bool TryParseInteger(ReadOnlySpan<char> span, out BigInteger value, NumberStyles numberStyles = NumberStyles.None)
    {
        return
            BigInteger.TryParse(span, numberStyles, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseModular(ReadOnlySpan<char> span, out BigInteger value, BigInteger mod)
    {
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
