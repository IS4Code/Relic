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
    const string op = @"\s*(?<op>[\s\w.+*\[\]]+:([ifs]|m\d+))\s*";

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
        { @"ret", OpCode.Ret }
    };

    static readonly Regex condRegex = new($@"^{op}\?", regexOptions);
    static readonly Regex instructionRegex = instructions.Regex;

    private void Instruction(ReadOnlyMemory<char> instruction)
    {
        var flags = InstructionFlags.None;

        var operands = new List<OperandDefinition>();
        if(condRegex.Match(instruction) is { Success: true } cond)
        {
            instruction = instruction.Slice(cond.Length);
            operands.Add(ParseOperandDefinition(instruction.Slice(cond.Groups[1].ValueSpan)));
            flags |= InstructionFlags.Conditional;
        }

        if(instructionRegex.Match(instruction) is not { Success: true } instr)
        {
            throw new ArgumentException($"'{instruction}' is not recognized as an instruction.", nameof(instruction));
        }

        foreach(Capture capture in instr.Groups["op"].Captures)
        {
            operands.Add(ParseOperandDefinition(instruction.Slice(capture.ValueSpan)));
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

        var definition = new Instruction(
            opCode ?? throw new InvalidOperationException("Instruction cannot be parsed."),
            new(CollectionsMarshal.AsSpan(operands)),
            flags
        );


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
        }
        else if(typeAt + 2 != operand.Length)
        {
            throw new ArgumentException($"'{span.Slice(typeAt + 1)}' is not a valid primitive type.", nameof(operand));
        }
        operand = operand.Slice(0, typeAt);
        return new(type, ParseOperandSource(operand, type), size);
    }

    // lang=regex
    const string expr = @"([^][]+|(?<open>\[)|(?<-open>\]))+(?(open)(?!))";
    static readonly Regex indexingOperand = new($@"^(?<anchor>{expr})\s*\[\s*(?<offset>{expr})(\s*\+\s*(?<row>{expr})(\s*\*\s*(?<stride>{expr}))?)?\s*\]$", regexOptions);
    private OperandSource ParseOperandSource(ReadOnlyMemory<char> operand, PrimitiveType type)
    {
        if(indexingOperand.Match(operand) is { Success: true } match)
        {
            var anchor = ParseOperandSource(operand.Slice(match.Groups["anchor"].ValueSpan), PrimitiveType.Symbolic);
            var offset = ParseOperandSource(operand.Slice(match.Groups["offset"].ValueSpan), PrimitiveType.Integer);
            var row = match.Groups["row"] is { Success: true } rowGroup ? ParseOperandSource(operand.Slice(rowGroup.ValueSpan), PrimitiveType.Integer) : null;
            var stride = match.Groups["stride"] is { Success: true } strideGroup ? ParseOperandSource(operand.Slice(strideGroup.ValueSpan), PrimitiveType.Integer) : null;
            return new(anchor, offset, row, stride);
        }
        var span = operand.Span;
        if(BigInteger.TryParse(span, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            // TODO Write to constants
            return OperandSource.Immediate;
        }
        if(Double.TryParse(span, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var fraction) && fraction >= 0 && fraction < 1)
        {
            // TODO Write to constants
            return OperandSource.Immediate;
        }
        throw new ArgumentException($"'{operand}' is not a recognized operand expression.", nameof(operand));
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
