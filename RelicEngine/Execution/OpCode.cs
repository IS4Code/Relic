namespace RelicEngine.Execution;

public enum OpCode
{
    Nop,
    Call,
    Push,
    Pop,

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

    Lea,

    Bind
}
