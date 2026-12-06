using System.Collections.Immutable;

namespace RelicEngine.Execution;

public enum OpCode
{
    Ret,
    Call,
    Jump,
    SysCall,
    SysJump,

    Add,
    Sub,
    Mul,
    Div,
    Mod,

    Copy,

    ReDim,
    ReDimAdd,
    ReDimSubtract,
    GetDim
}

public sealed class OpCodeInfo
{
    static readonly OpCodeInfo empty = new([], []);

    // Target is symbol, extent is integer
    static readonly OpCodeInfo redim = new([PrimitiveType.Symbolic], [null, PrimitiveType.Integer]);
    static readonly OpCodeInfo getDim = new([null, PrimitiveType.Symbolic], [PrimitiveType.Integer]);

    static readonly OpCodeInfo symbolicTarget = new([], [PrimitiveType.Symbolic]);

    public ImmutableArray<OperandType?> OperandOverrides { get; }
    public ImmutableArray<OperandType?> OperandDefaults { get; }

    private OpCodeInfo(ImmutableArray<OperandType?> overrides, ImmutableArray<OperandType?> defaults)
    {
        OperandOverrides = overrides;
        OperandDefaults = defaults;
    }

    public OperandType? GetOperandOverride(int operand)
    {
        return operand < OperandOverrides.Length ? OperandOverrides[operand] : null;
    }

    public OperandType? GetOperandDefault(int operand)
    {
        return operand < OperandDefaults.Length ? OperandDefaults[operand] : null;
    }

    public static OpCodeInfo Get(OpCode opCode, int operandCount)
    {
        // Operand count used for variadic instructions
        return opCode switch {
            OpCode.Call or OpCode.Jump or OpCode.SysCall or OpCode.SysJump => symbolicTarget,
            OpCode.ReDim or OpCode.ReDimAdd or OpCode.ReDimSubtract => redim,
            OpCode.GetDim => getDim,
            _ => empty
        };
    }
}
