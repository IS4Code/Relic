using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace RelicEngine.Execution;

public enum OpCode
{
    Nop,
    Call,

    Add,
    Sub,
    Mul,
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

    ReDim,
    ReDimAdd,
    ReDimSub,
    GetDim
}

public sealed class OpCodeInfo
{
    static readonly OperandType anyModular = PrimitiveType.Modular;
    static readonly OperandType boolean = new(PrimitiveType.Modular, 2);

    static readonly OpCodeOperandInfo integer = new(PrimitiveType.Integer);
    static readonly OpCodeOperandInfo modular = new(anyModular);
    static readonly OpCodeOperandInfo fractional = new(PrimitiveType.Fractional);
    static readonly OpCodeOperandInfo symbolic = new(PrimitiveType.Symbolic);
    static readonly OpCodeOperandInfo booleanResult = new(boolean);
    static readonly OpCodeOperandInfo any = new(null);
    static readonly OpCodeOperandInfo anchor = new(null, PrimitiveType.Symbolic);

    static readonly OpCodeInfo[] none = { new([], false) };
    // Target first
    static readonly OpCodeInfo[] call = { new([symbolic], false), new([symbolic, any], true) };
    static readonly OpCodeInfo[] ring = Uniform(3, true, integer, modular);
    static readonly OpCodeInfo[] multiplication = Uniform(3, true, integer, modular, fractional);
    static readonly OpCodeInfo[] division = Uniform(3, true, integer);
    static readonly OpCodeInfo[] extremum = Uniform(3, true, integer, fractional);
    static readonly OpCodeInfo[] unary = Uniform(2, false, integer, modular);
    static readonly OpCodeInfo[] absolute = Uniform(2, false, integer);
    static readonly OpCodeInfo[] inversion = Uniform(2, false, integer, modular, fractional);
    static readonly OpCodeInfo[] ordering = Relational(integer, fractional);
    static readonly OpCodeInfo[] equality = Relational(integer, modular, fractional, symbolic);
    static readonly OpCodeInfo[] copy = Uniform(2, false, integer, modular, fractional, symbolic);
    
    // Target is symbol, extent is integer
    static readonly OpCodeInfo[] redim = { new([anchor, integer], false) };
    static readonly OpCodeInfo[] getDim = { new([integer, anchor], false) };

    readonly OpCodeOperandInfo[] operands;

    public bool Variadic { get; }
    public int OperandCount => operands.Length;

    public OpCodeOperandInfo this[int operandIndex] => operands.Length == 0 ? any : operands[Math.Min(operandIndex, operands.Length - 1)];

    private OpCodeInfo(OpCodeOperandInfo[] operands, bool variadic)
    {
        this.operands = operands;
        Variadic = variadic;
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
            OpCode.Add or OpCode.Sub => ring,
            OpCode.Mul => multiplication,
            OpCode.Div or OpCode.Mod => division,
            OpCode.Min or OpCode.Max => extremum,
            OpCode.Incr or OpCode.Decr or OpCode.Neg => unary,
            OpCode.Inv => inversion,
            OpCode.Abs => absolute,
            OpCode.Gt or OpCode.Gte or OpCode.Lt or OpCode.Lte => ordering,
            OpCode.Eq or OpCode.Neq => equality,
            OpCode.Copy or OpCode.Swap => copy,
            OpCode.ReDim or OpCode.ReDimAdd or OpCode.ReDimSub => redim,
            OpCode.GetDim => getDim,
            _ => Array.Empty<OpCodeInfo>()
        }).AsSpan();
    }

    public static PrimitiveType? GetOverrideType(OpCode opCode, int operandIndex)
    {
        return IfAllEqual(opCode, operandIndex, static info => info.OverrideType);
    }

    public static OperandType? GetInferredType(OpCode opCode, int operandIndex)
    {
        return IfAllEqual(opCode, operandIndex, static info => info.ValidType);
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

    public static bool IsValid(Instruction instruction, [MaybeNullWhen(false)] out OpCodeInfo matchingInfo)
    {
        if(instruction.Conditional && (instruction.Operands.Count == 0 || !IsValidCondition(instruction.Operands[0].Type)))
        {
            matchingInfo = null;
            return false;
        }
        foreach(var info in Get(instruction.OpCode))
        {
            if(info.IsValidCore(instruction))
            {
                matchingInfo = info;
                return true;
            }
        }
        matchingInfo = null;
        return false;
    }

    public static int GetOperandIndex(Instruction instruction, int operand)
    {
        return instruction.Reflexive && operand > 0 ? operand + 1 : operand;
    }

    private bool IsValidCore(Instruction instruction)
    {
        var operands = instruction.Operands;
        int start = instruction.Conditional ? 1 : 0;
        int count = operands.Count - start;
        if(instruction.Reflexive)
        {
            if(count == 0)
            {
                return false;
            }
            count++;
        }
        if(Variadic ? count < OperandCount : count != OperandCount)
        {
            return false;
        }
        // Modulars of unspecified size must all agree
        var modulus = BigInteger.Zero;
        for(int slot = 0; slot < count; slot++)
        {
            // Duplicate the first operand if reflexive
            var type = operands[start + (instruction.Reflexive && slot > 0 ? slot - 1 : slot)].Type;
            if(this[slot].ValidType is not { } valid)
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
}

public sealed class OpCodeOperandInfo(OperandType? validType, PrimitiveType? overrideType = null)
{
    public PrimitiveType? OverrideType => overrideType;
    public OperandType? ValidType => validType;
}
