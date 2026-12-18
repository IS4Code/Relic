using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

public sealed class Signature
{
    static readonly OperandType anyModular = PrimitiveType.Modular;
    static readonly OperandType boolean = new(PrimitiveType.Modular, 2);

    static readonly Parameter integer = Parameter.Integer;
    static readonly Parameter modular = Parameter.Modular;
    static readonly Parameter numeric = new(anyModular, null, PrimitiveType.Integer, PrimitiveType.Fractional);
    static readonly Parameter fractional = Parameter.Fractional;
    static readonly Parameter symbolic = Parameter.Symbolic;
    static readonly Parameter booleanResult = new(boolean);
    static readonly Parameter any = Parameter.Any;
    static readonly Parameter anchor = new(null, PrimitiveType.Symbolic);
    static readonly Parameter address = new(null) { DefaultType = PrimitiveType.Symbolic };
    static readonly Parameter size = new(null, PrimitiveType.Integer);

    static readonly Signature[] none = { new([], false) };
    static readonly Signature[] unrestricted = { new([], false), new([any], true) };
    // Target first
    static readonly Signature[] call = { new([symbolic], false), new([symbolic, any], true) };
    static readonly Signature[] block = { new([symbolic, integer], false), new([symbolic, integer, any], true) };
    static readonly Signature[] toModular = [Converting(3, true, modular, integer), Converting(3, true, modular, fractional), new([modular, numeric, numeric], true, -3)];
    static readonly Signature[] toInteger = [Converting(3, true, integer, modular), Converting(3, true, integer, fractional), new([integer, numeric, numeric], true, -3)];
    static readonly Signature[] toFractional = [Converting(3, true, fractional, integer, -2), Converting(3, true, fractional, modular, -2), new([fractional, numeric, numeric], true, -3)];
    static readonly Signature integerToModular = Converting(2, false, modular, integer);
    static readonly Signature modularToInteger = Converting(2, false, integer, modular);
    static readonly Signature[] addition = [.. Uniform(3, true, integer, modular, fractional), .. toModular, .. toInteger, .. toFractional];
    static readonly Signature[] multiplication = [.. Uniform(3, true, integer, modular, fractional), new([fractional, integer, fractional], false), new([fractional, fractional, integer], false), .. toModular, .. toInteger, .. toFractional];
    static readonly Signature[] division = [.. Uniform(3, true, integer, fractional), .. toInteger, .. toFractional];
    static readonly Signature[] extremum = [.. Uniform(3, true, integer, modular, fractional), .. toModular, .. toInteger, .. toFractional];
    static readonly Signature[] unary = [.. Uniform(2, false, integer, modular), integerToModular, modularToInteger];
    static readonly Signature[] negation = [.. Uniform(2, false, integer, modular, fractional), integerToModular, modularToInteger];
    static readonly Signature[] absolute = [.. Uniform(2, false, integer), modularToInteger];
    static readonly Signature[] inversion = [.. Uniform(2, false, integer, modular, fractional), integerToModular, modularToInteger];
    static readonly Signature mixedRelation = new([booleanResult, numeric, numeric], true, -2);
    static readonly Signature[] ordering = [.. Relational(integer, modular, fractional), mixedRelation];
    static readonly Signature[] equality = [.. Relational(integer, modular, fractional, symbolic), mixedRelation];
    static readonly Signature[] swap = Uniform(2, false, integer, modular, fractional, symbolic);
    static readonly Signature[] copy = [.. swap, new([integer, modular], false, -1), new([modular, integer], false, -1)];
    
    // Target is symbol, extent is integer
    static readonly Signature[] redim = { new([anchor, integer], false) };
    static readonly Signature[] getDim = { new([integer, anchor], false) };

    static readonly Signature[] lea = { new([symbolic, integer, address], false) };

    static readonly Signature[] bind = { new([symbolic, symbolic], false) };

    // Type selects the block
    static readonly Signature[] stack = { new([size], true) };

    readonly Parameter[] operands;

    public bool Variadic { get; }
    public int Priority { get; }
    public int OperandCount => operands.Length;

    public Parameter this[int operandIndex] => operands.Length == 0 ? any : operands[Math.Min(operandIndex, operands.Length - 1)];

    public static ReadOnlySpan<Signature> Any => unrestricted;

    public Signature(ReadOnlySpan<Parameter> operands, bool variadic, int priority = 0)
    {
        this.operands = operands.ToArray();
        Variadic = variadic;
        Priority = priority;
    }

    private static Signature[] Uniform(int count, bool variadic, params Parameter[] types)
    {
        var results = new Signature[types.Length];
        for(int i = 0; i < types.Length; i++)
        {
            var type = types[i];
            var operands = new Parameter[count];
            for(int j = 0; j < count; j++)
            {
                operands[j] = type;
            }
            results[i] = new(operands, variadic);
        }
        return results;
    }

    private static Signature Converting(int count, bool variadic, Parameter destination, Parameter source, int priority = -1)
    {
        var operands = new Parameter[count];
        operands[0] = destination;
        for(int i = 1; i < count; i++)
        {
            operands[i] = source;
        }
        return new(operands, variadic, priority);
    }

    private static Signature[] Relational(params Parameter[] types)
    {
        var results = new Signature[types.Length];
        for(int i = 0; i < types.Length; i++)
        {
            var type = types[i];
            results[i] = new([booleanResult, type, type], true);
        }
        return results;
    }

    public static ReadOnlySpan<Signature> ForOpCode(OpCode opCode)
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
            OpCode.Bind => bind,
            OpCode.Push or OpCode.Pop => stack,
            _ => Array.Empty<Signature>()
        }).AsSpan();
    }

    public static PrimitiveType? GetOverrideType(OpCode opCode, int operandIndex)
    {
        return IfAllEqual(opCode, operandIndex, static info => info.OverrideType);
    }

    private static T? IfAllEqual<T>(OpCode opCode, int operandIndex, Func<Parameter, T?> selector) where T : struct
    {
        T? result = null;
        foreach(var info in ForOpCode(opCode))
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
        return TryResolve(ForOpCode(opCode), flags, types, true);
    }

    public static bool TryResolve(ReadOnlySpan<Signature> overloads, InstructionFlags flags, Span<OperandType?> types, bool detached)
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
        foreach(var info in overloads)
        {
            if((agreed is not null && info.Priority < priority) || !info.TryMatch(operands, reflexive, detached, out var candidates, out var defaults))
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

    public static bool IsValid(Instruction instruction, [MaybeNullWhen(false)] out Signature matchingInfo)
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
        foreach(var info in ForOpCode(instruction.OpCode))
        {
            if(info.Matches(types, instruction.Reflexive, true, out _))
            {
                matchingInfo = info;
                return true;
            }
        }
        return false;
    }

    public static bool IsValid(OpCode opCode, ReadOnlySpan<LogicalAddress> operands)
    {
        return Match(ForOpCode(opCode), operands) >= 0;
    }

    public static int Match(ReadOnlySpan<Signature> overloads, ReadOnlySpan<LogicalAddress> operands)
    {
        TypeBuffer buffer = default;
        Span<OperandType?> types = operands.Length <= TypeBuffer.Length ? buffer[..operands.Length] : new OperandType?[operands.Length];
        for(int i = 0; i < types.Length; i++)
        {
            types[i] = operands[i].Type;
        }
        for(int i = 0; i < overloads.Length; i++)
        {
            if(overloads[i].Matches(types, false, false, out _))
            {
                return i;
            }
        }
        return -1;
    }

    public static int GetOperandIndex(Instruction instruction, int operand)
    {
        return instruction.Reflexive && operand > 0 ? operand + 1 : operand;
    }

    private bool TryGetValidType(int slot, bool detached, out OperandType? valid)
    {
        var parameter = this[slot];
        valid = parameter.ValidType;
        if(detached || parameter.OverrideType is not { } overridden)
        {
            return true;
        }
        // Attached - the operand must have the override type
        if(valid is { } declared && declared.PrimitiveType != overridden)
        {
            return false;
        }
        valid ??= new OperandType(overridden);
        return true;
    }

    private bool Matches(ReadOnlySpan<OperandType?> types, bool reflexive, bool detached, out BigInteger modulus)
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
            if(!TryGetValidType(slot, detached, out var validType))
            {
                return false;
            }
            if(types[reflexive && slot > 0 ? slot - 1 : slot] is not { } type)
            {
                continue;
            }
            if(type.PrimitiveType == PrimitiveType.Modular && type.Size.Sign <= 0)
            {
                // Invalid modulus
                return false;
            }
            if(validType is not { } valid || this[slot].IsAlternative(type.PrimitiveType))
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

    private bool TryMatch(ReadOnlySpan<OperandType?> types, bool reflexive, bool detached, out OperandType?[] candidates, out OperandType?[] defaults)
    {
        candidates = new OperandType?[types.Length];
        defaults = new OperandType?[types.Length];
        if(!Matches(types, reflexive, detached, out var modulus))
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
            TryGetValidType(slot, detached, out var validType);
            OperandType? candidate = !this[slot].AlternativeTypes.IsEmpty ? null
                : validType is { } valid && !(valid.PrimitiveType == PrimitiveType.Modular && valid.Size.IsZero) ? valid
                : validType is not null && !modulus.IsZero ? new OperandType(PrimitiveType.Modular, modulus) : null;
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

    public sealed class Parameter(OperandType? validType, PrimitiveType? overrideType = null, params PrimitiveType[] alternativeTypes)
    {
        public PrimitiveType? OverrideType => overrideType;
        public OperandType? ValidType => validType;
        public ReadOnlySpan<PrimitiveType> AlternativeTypes => alternativeTypes;
        public OperandType? DefaultType { get; init; }

        public static Parameter Any { get; } = new(null);
        public static Parameter Integer { get; } = new(PrimitiveType.Integer);
        public static Parameter Modular { get; } = new(PrimitiveType.Modular);
        public static Parameter Fractional { get; } = new(PrimitiveType.Fractional);
        public static Parameter Symbolic { get; } = new(PrimitiveType.Symbolic);

        public bool IsAlternative(PrimitiveType type)
        {
            return Array.IndexOf(alternativeTypes, type) >= 0;
        }
    }
}
