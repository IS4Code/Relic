using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

public enum OpCode
{
    Nop,
    Call,

    Add,
    Sub,
    Mul,
    InvMul,
    Div,
    Mod,
    Min,
    Max,

    Incr,
    Decr,
    Neg,
    Inv,
    Abs,

    Gt,
    Gte,
    Lt,
    Lte,
    Eq,
    Neq,

    Copy,
    Swap,
    Block,

    ReDim,
    ReDimAdd,
    ReDimSub,
    GetDim,

    Lea
}

public sealed class OpCodeInfo
{
    static readonly OperandType anyModular = PrimitiveType.Modular;
    static readonly OperandType boolean = new(PrimitiveType.Modular, 2);

    static readonly OpCodeOperandInfo integer = new(PrimitiveType.Integer);
    static readonly OpCodeOperandInfo modular = new(anyModular);
    static readonly OpCodeOperandInfo numeric = new(anyModular, null, PrimitiveType.Integer, PrimitiveType.Fractional);
    static readonly OpCodeOperandInfo fractional = new(PrimitiveType.Fractional);
    static readonly OpCodeOperandInfo symbolic = new(PrimitiveType.Symbolic);
    static readonly OpCodeOperandInfo booleanResult = new(boolean);
    static readonly OpCodeOperandInfo any = new(null);
    static readonly OpCodeOperandInfo anchor = new(null, PrimitiveType.Symbolic);
    static readonly OpCodeOperandInfo address = new(null) { DefaultType = PrimitiveType.Symbolic };

    static readonly OpCodeInfo[] none = { new([], false) };
    // Target first
    static readonly OpCodeInfo[] call = { new([symbolic], false), new([symbolic, any], true) };
    static readonly OpCodeInfo[] block = { new([symbolic, integer], false), new([symbolic, integer, any], true) };
    static readonly OpCodeInfo[] toModular = [Converting(3, true, modular, integer), Converting(3, true, modular, fractional), new([modular, numeric, numeric], true, -3)];
    static readonly OpCodeInfo[] toInteger = [Converting(3, true, integer, modular), Converting(3, true, integer, fractional), new([integer, numeric, numeric], true, -3)];
    static readonly OpCodeInfo[] toFractional = [Converting(3, true, fractional, integer, -2), Converting(3, true, fractional, modular, -2), new([fractional, numeric, numeric], true, -3)];
    static readonly OpCodeInfo integerToModular = Converting(2, false, modular, integer);
    static readonly OpCodeInfo modularToInteger = Converting(2, false, integer, modular);
    static readonly OpCodeInfo[] addition = [.. Uniform(3, true, integer, modular, fractional), .. toModular, .. toInteger, .. toFractional];
    static readonly OpCodeInfo[] multiplication = [.. Uniform(3, true, integer, modular, fractional), new([fractional, integer, fractional], false), new([fractional, fractional, integer], false), .. toModular, .. toInteger, .. toFractional];
    static readonly OpCodeInfo[] division = [.. Uniform(3, true, integer, fractional), .. toInteger, .. toFractional];
    static readonly OpCodeInfo[] extremum = [.. Uniform(3, true, integer, modular, fractional), .. toModular, .. toInteger, .. toFractional];
    static readonly OpCodeInfo[] unary = [.. Uniform(2, false, integer, modular), integerToModular, modularToInteger];
    static readonly OpCodeInfo[] negation = [.. Uniform(2, false, integer, modular, fractional), integerToModular, modularToInteger];
    static readonly OpCodeInfo[] absolute = [.. Uniform(2, false, integer), modularToInteger];
    static readonly OpCodeInfo[] inversion = [.. Uniform(2, false, integer, modular, fractional), integerToModular, modularToInteger];
    static readonly OpCodeInfo mixedRelation = new([booleanResult, numeric, numeric], true, -2);
    static readonly OpCodeInfo[] ordering = [.. Relational(integer, modular, fractional), mixedRelation];
    static readonly OpCodeInfo[] equality = [.. Relational(integer, modular, fractional, symbolic), mixedRelation];
    static readonly OpCodeInfo[] swap = Uniform(2, false, integer, modular, fractional, symbolic);
    static readonly OpCodeInfo[] copy = [.. swap, new([integer, modular], false, -1), new([modular, integer], false, -1)];
    
    // Target is symbol, extent is integer
    static readonly OpCodeInfo[] redim = { new([anchor, integer], false) };
    static readonly OpCodeInfo[] getDim = { new([integer, anchor], false) };

    static readonly OpCodeInfo[] lea = { new([symbolic, integer, address], false) };

    readonly OpCodeOperandInfo[] operands;

    public bool Variadic { get; }
    public int Priority { get; }
    public int OperandCount => operands.Length;

    public OpCodeOperandInfo this[int operandIndex] => operands.Length == 0 ? any : operands[Math.Min(operandIndex, operands.Length - 1)];

    private OpCodeInfo(OpCodeOperandInfo[] operands, bool variadic, int priority = 0)
    {
        this.operands = operands;
        Variadic = variadic;
        Priority = priority;
    }

    private static OpCodeInfo[] Uniform(int count, bool variadic, params OpCodeOperandInfo[] types)
    {
        var results = new OpCodeInfo[types.Length];
        for(int i = 0; i < types.Length; i++)
        {
            var type = types[i];
            var operands = new OpCodeOperandInfo[count];
            for(int j = 0; j < count; j++)
            {
                operands[j] = type;
            }
            results[i] = new(operands, variadic);
        }
        return results;
    }

    private static OpCodeInfo Converting(int count, bool variadic, OpCodeOperandInfo destination, OpCodeOperandInfo source, int priority = -1)
    {
        var operands = new OpCodeOperandInfo[count];
        operands[0] = destination;
        for(int i = 1; i < count; i++)
        {
            operands[i] = source;
        }
        return new(operands, variadic, priority);
    }

    private static OpCodeInfo[] Relational(params OpCodeOperandInfo[] types)
    {
        var results = new OpCodeInfo[types.Length];
        for(int i = 0; i < types.Length; i++)
        {
            var type = types[i];
            results[i] = new([booleanResult, type, type], true);
        }
        return results;
    }

    public static ReadOnlySpan<OpCodeInfo> Get(OpCode opCode)
    {
        return (opCode switch {
            OpCode.Nop => none,
            OpCode.Call => call,
            OpCode.Block => block,
            OpCode.Add or OpCode.Sub => addition,
            OpCode.Mul or OpCode.InvMul => multiplication,
            OpCode.Div or OpCode.Mod => division,
            OpCode.Min or OpCode.Max => extremum,
            OpCode.Incr or OpCode.Decr => unary,
            OpCode.Neg => negation,
            OpCode.Inv => inversion,
            OpCode.Abs => absolute,
            OpCode.Gt or OpCode.Gte or OpCode.Lt or OpCode.Lte => ordering,
            OpCode.Eq or OpCode.Neq => equality,
            OpCode.Copy => copy,
            OpCode.Swap => swap,
            OpCode.ReDim or OpCode.ReDimAdd or OpCode.ReDimSub => redim,
            OpCode.GetDim => getDim,
            OpCode.Lea => lea,
            _ => Array.Empty<OpCodeInfo>()
        }).AsSpan();
    }

    public static PrimitiveType? GetOverrideType(OpCode opCode, int operandIndex)
    {
        return IfAllEqual(opCode, operandIndex, static info => info.OverrideType);
    }

    private static T? IfAllEqual<T>(OpCode opCode, int operandIndex, Func<OpCodeOperandInfo, T?> selector) where T : struct
    {
        T? result = null;
        foreach(var info in Get(opCode))
        {
            if(selector(info[operandIndex]) is not { } value || (result is { } previous && !previous.Equals(value)))
            {
                return null;
            }
            result = value;
        }
        return result;
    }

    public static bool IsValidCondition(OperandType type)
    {
        return type == boolean;
    }

    public static bool TryResolve(OpCode opCode, InstructionFlags flags, Span<OperandType?> types)
    {
        int start = 0;
        if((flags & InstructionFlags.Conditional) != 0)
        {
            if(types.Length == 0 || (types[0] is { } condition && !IsValidCondition(condition)))
            {
                return false;
            }
            types[0] = boolean;
            start = 1;
        }
        var operands = types[start..];
        bool reflexive = (flags & InstructionFlags.Reflexive) != 0;
        OperandType?[]? agreed = null;
        OperandType?[]? agreedDefaults = null;
        int priority = 0;
        foreach(var info in Get(opCode))
        {
            if((agreed is not null && info.Priority < priority) || !info.TryMatch(operands, reflexive, out var candidates, out var defaults))
            {
                continue;
            }
            if(agreed is null || info.Priority > priority)
            {
                agreed = candidates;
                agreedDefaults = defaults;
                priority = info.Priority;
                continue;
            }
            for(int i = 0; i < agreed.Length; i++)
            {
                if(!Equals(agreed[i], candidates[i]))
                {
                    agreed[i] = null;
                }
                if(!Equals(agreedDefaults![i], defaults[i]))
                {
                    agreedDefaults[i] = null;
                }
            }
        }
        if(agreed is null)
        {
            return false;
        }
        for(int i = 0; i < operands.Length; i++)
        {
            // Default only if nothing is implied
            operands[i] ??= agreed[i] ?? agreedDefaults![i];
        }
        return true;
    }

    public static bool IsValid(Instruction instruction, [MaybeNullWhen(false)] out OpCodeInfo matchingInfo)
    {
        matchingInfo = null;
        var operands = instruction.Operands;
        int start = 0;
        if(instruction.Conditional)
        {
            if(operands.Count == 0 || !IsValidCondition(operands[0].Type))
            {
                return false;
            }
            start = 1;
        }
        var length = operands.Count - start;
        TypeBuffer buffer = default;
        Span<OperandType?> types = length <= TypeBuffer.Length ? buffer[..length] : new OperandType?[length];
        for(int i = 0; i < types.Length; i++)
        {
            types[i] = operands[start + i].Type;
        }
        foreach(var info in Get(instruction.OpCode))
        {
            if(info.Matches(types, instruction.Reflexive, out _))
            {
                matchingInfo = info;
                return true;
            }
        }
        return false;
    }

    public static bool IsValid(OpCode opCode, ReadOnlySpan<LogicalAddress> operands)
    {
        TypeBuffer buffer = default;
        Span<OperandType?> types = operands.Length <= TypeBuffer.Length ? buffer[..operands.Length] : new OperandType?[operands.Length];
        for(int i = 0; i < types.Length; i++)
        {
            types[i] = operands[i].Type;
        }
        foreach(var info in Get(opCode))
        {
            if(info.Matches(types, false, out _))
            {
                return true;
            }
        }
        return false;
    }

    public static int GetOperandIndex(Instruction instruction, int operand)
    {
        return instruction.Reflexive && operand > 0 ? operand + 1 : operand;
    }

    private bool Matches(ReadOnlySpan<OperandType?> types, bool reflexive, out BigInteger modulus)
    {
        modulus = BigInteger.Zero;
        int count = types.Length;
        if(reflexive)
        {
            if(count == 0)
            {
                return false;
            }
            // The first operand is used twice
            count++;
        }
        if(Variadic ? count < OperandCount : count != OperandCount)
        {
            return false;
        }
        // Modulars of unspecified size must all agree
        for(int slot = 0; slot < count; slot++)
        {
            if(types[reflexive && slot > 0 ? slot - 1 : slot] is not { } type)
            {
                continue;
            }
            if(type.PrimitiveType == PrimitiveType.Modular && type.Size.Sign <= 0)
            {
                // Invalid modulus
                return false;
            }
            if(this[slot].ValidType is not { } valid || this[slot].IsAlternative(type.PrimitiveType))
            {
                continue;
            }
            if(type.PrimitiveType != valid.PrimitiveType || (!valid.Size.IsZero && type.Size != valid.Size))
            {
                return false;
            }
            if(type.PrimitiveType == PrimitiveType.Modular && valid.Size.IsZero)
            {
                if(!modulus.IsZero && modulus != type.Size)
                {
                    return false;
                }
                modulus = type.Size;
            }
        }
        return true;
    }

    private bool TryMatch(ReadOnlySpan<OperandType?> types, bool reflexive, out OperandType?[] candidates, out OperandType?[] defaults)
    {
        candidates = new OperandType?[types.Length];
        defaults = new OperandType?[types.Length];
        if(!Matches(types, reflexive, out var modulus))
        {
            return false;
        }
        int count = reflexive ? types.Length + 1 : types.Length;
        var conflicting = new bool[types.Length];
        var defaulted = new bool[types.Length];
        for(int slot = 0; slot < count; slot++)
        {
            int operand = reflexive && slot > 0 ? slot - 1 : slot;
            if(types[operand] is not null)
            {
                continue;
            }
            // Every slot of the operand must have the same default
            var fallback = this[slot].DefaultType;
            defaults[operand] = defaulted[operand] && !Equals(defaults[operand], fallback) ? null : fallback;
            defaulted[operand] = true;
            if(conflicting[operand])
            {
                continue;
            }
            OperandType? candidate = !this[slot].AlternativeTypes.IsEmpty ? null
                : this[slot].ValidType is { } valid && !(valid.PrimitiveType == PrimitiveType.Modular && valid.Size.IsZero) ? valid
                : this[slot].ValidType is not null && !modulus.IsZero ? new OperandType(PrimitiveType.Modular, modulus) : null;
            if(candidates[operand] is { } previous && !previous.Equals(candidate))
            {
                // A reflexive operand needs the same type in both slots
                candidates[operand] = null;
                conflicting[operand] = true;
                continue;
            }
            candidates[operand] = candidate;
        }
        return true;
    }

    [InlineArray(Length)]
    struct TypeBuffer
    {
        public const int Length = 128;

        OperandType? element;
    }
}

public sealed class OpCodeOperandInfo(OperandType? validType, PrimitiveType? overrideType = null, params PrimitiveType[] alternativeTypes)
{
    public PrimitiveType? OverrideType => overrideType;
    public OperandType? ValidType => validType;
    public ReadOnlySpan<PrimitiveType> AlternativeTypes => alternativeTypes;
    public OperandType? DefaultType { get; init; }

    public bool IsAlternative(PrimitiveType type)
    {
        return Array.IndexOf(alternativeTypes, type) >= 0;
    }
}
