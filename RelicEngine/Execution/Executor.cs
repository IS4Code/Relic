using System;
using System.Numerics;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

public abstract class Executor(LogicalMemory memory)
{
    public LogicalMemory Memory => memory;

    public void Execute(OpCode opcode, ReadOnlySpan<LogicalAddress> operands)
    {
        switch(opcode)
        {
            case OpCode.Call:
                Invoke(operands);
                break;
            case OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.Div or OpCode.Mod or OpCode.Min or OpCode.Max:
                Binary(opcode, operands);
                break;
            case OpCode.Incr or OpCode.Decr or OpCode.Neg or OpCode.Inv or OpCode.Abs:
                Unary(opcode, operands);
                break;
            case OpCode.Gt or OpCode.Gte or OpCode.Lt or OpCode.Lte or OpCode.Eq or OpCode.Neq:
                Relational(opcode, operands);
                break;
            case OpCode.Copy:
                Copy(operands);
                break;
            case OpCode.Swap:
                Swap(operands);
                break;
            case OpCode.ReDim or OpCode.ReDimAdd or OpCode.ReDimSub:
                ReDim(opcode, operands);
                break;
            case OpCode.GetDim:
                GetDim(operands);
                break;
        }
    }

    protected abstract void Call(Anchor target, ReadOnlySpan<LogicalAddress> arguments);

    protected virtual void SystemCall(Symbol target, ReadOnlySpan<LogicalAddress> arguments)
    {
        if(target.Value is SystemFunction function)
        {
            function(arguments, this);
        }
    }

    private void Invoke(ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length == 0 || operands[0].PrimitiveType != PrimitiveType.Symbolic || Memory.Read<Symbol>(operands[0]) is not { } target)
        {
            return;
        }
        switch(target.Value)
        {
            case Anchor anchor:
                Call(anchor, operands[1..]);
                break;
            case OpCode intrinsic:
                Execute(intrinsic, operands[1..]);
                break;
            default:
                SystemCall(target, operands[1..]);
                break;
        }
    }

    private Anchor? ReadAnchor(LogicalAddress address)
    {
        return Memory.Read<Symbol>(address with { Type = PrimitiveType.Symbolic })?.Value is Anchor anchor && anchor.Memory == Memory ? anchor : null;
    }

    protected virtual void GetDim(ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length < 2)
        {
            return;
        }
        var (destination, target) = (operands[0], operands[1]);
        if(!IsInteger(destination.PrimitiveType) || ReadAnchor(target) is not { } anchor)
        {
            return;
        }
        WriteNumber(destination, anchor.Extent[target.PrimitiveType]);
    }

    protected virtual void ReDim(OpCode opcode, ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length < 2)
        {
            return;
        }
        var (target, source) = (operands[0], operands[1]);
        if(
            ReadAnchor(target) is not { } anchor ||
            !IsInteger(source.PrimitiveType) ||
            Memory.Read<BigInteger>(source) is not { } value
        )
        {
            return;
        }
        switch(opcode)
        {
            case OpCode.ReDim:
                Memory.Resize(new(anchor, target.Type, value));
                break;
            case OpCode.ReDimAdd:
                Memory.ResizeBy(new(anchor, target.Type, value));
                break;
            case OpCode.ReDimSub:
                Memory.ResizeBy(new(anchor, target.Type, -value));
                break;
        }
    }

    protected virtual void Binary(OpCode opcode, ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length <= 2)
        {
            return;
        }
        var destination = operands[0];
        var type = destination.PrimitiveType;
        if(ReadNumber(destination, type) is not { } value)
        {
            return;
        }
        if(
            ReadNumber(operands[1], type) is { } argument1 &&
            ReadNumber(operands[2], type) is { } argument2 &&
            Apply(opcode, type, argument1, argument2) is { } initial
        )
        {
            value = initial;
        }
        foreach(var operand in operands[3..])
        {
            if(ReadNumber(operand, type) is { } argument && Apply(opcode, type, value, argument) is { } result)
            {
                value = result;
            }
        }
        WriteNumber(destination, value);
    }

    protected virtual void Unary(OpCode opcode, ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length < 2)
        {
            return;
        }
        var (destination, source) = (operands[0], operands[1]);
        var type = destination.PrimitiveType;
        if(ReadNumber(source, type) is not { } value)
        {
            return;
        }
        BigInteger? result = opcode switch {
            OpCode.Incr => value + 1,
            OpCode.Decr => value - 1,
            OpCode.Neg => -value,
            OpCode.Abs => BigInteger.Abs(value),
            OpCode.Inv => (type == PrimitiveType.Fractional ? fractionalMask : BigInteger.One) - value,
            _ => null
        };
        if(result is { } written)
        {
            WriteNumber(destination, written);
        }
    }

    protected virtual void Relational(OpCode opcode, ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length <= 2)
        {
            return;
        }
        var destination = operands[0];
        if(!IsInteger(destination.PrimitiveType) || Memory.Read<BigInteger>(destination) is not { } value)
        {
            return;
        }
        Comparand? previous = null;
        for(int i = 1; i < operands.Length; i++)
        {
            if(ReadComparand(operands[i]) is not { } next)
            {
                continue;
            }
            if(previous is { } last)
            {
                if(!Compare(opcode, last, next))
                {
                    value = BigInteger.Zero;
                    break;
                }
                if(i == 2)
                {
                    value = BigInteger.One;
                }
            }
            previous = next;
        }
        WriteNumber(destination, value);
    }

    private readonly record struct Comparand(OperandType Type, BigInteger Number, Symbol Symbol);

    private Comparand? ReadComparand(LogicalAddress address)
    {
        switch(address.PrimitiveType)
        {
            case PrimitiveType.Integer or PrimitiveType.Modular:
                return Memory.Read<BigInteger>(address) is { } integer ? new(address.Type, integer, default) : null;
            case PrimitiveType.Fractional:
                return Memory.Read<Fractional>(address) is { } fractional ? new(address.Type, fractional.Value, default) : null;
            case PrimitiveType.Symbolic:
                return Memory.Read<Symbol>(address) is { } symbol ? new(address.Type, default, symbol) : null;
            default:
                return null;
        }
    }

    private bool Compare(OpCode opcode, Comparand a, Comparand b)
    {
        return opcode switch {
            OpCode.Gt => a.Number > b.Number,
            OpCode.Gte => a.Number >= b.Number,
            OpCode.Lt => a.Number < b.Number,
            OpCode.Lte => a.Number <= b.Number,
            OpCode.Eq => AreEqual(a, b),
            OpCode.Neq => !AreEqual(a, b),
            _ => false
        };
    }

    private bool AreEqual(Comparand a, Comparand b)
    {
        switch(a.Type.PrimitiveType)
        {
            case PrimitiveType.Symbolic:
                return a.Symbol.Equals(b.Symbol);
            case PrimitiveType.Modular:
                // Congruence
                var modulus = a.Type.Size.IsZero ? Memory.CommonModulus : a.Type.Size;
                return (a.Number - b.Number) % modulus == 0;
            default:
                return a.Number == b.Number;
        }
    }

    protected virtual void Copy(ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length < 2)
        {
            return;
        }
        var (destination, source) = (operands[0], operands[1]);
        if(destination.PrimitiveType == PrimitiveType.Symbolic)
        {
            if(source.PrimitiveType == PrimitiveType.Symbolic && Memory.Read<Symbol>(source) is { } symbol && Memory.Resolve<Symbol>(destination) is { } target)
            {
                target.Value = symbol;
            }
        }
        else if(ReadNumber(source, destination.PrimitiveType) is { } value)
        {
            WriteNumber(destination, value);
        }
    }

    protected virtual void Swap(ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length < 2)
        {
            return;
        }
        var (a, b) = (operands[0], operands[1]);
        if(a.PrimitiveType == b.PrimitiveType)
        {
            Memory.Swap(a, b);
        }
    }

    private BigInteger? Apply(OpCode opcode, PrimitiveType type, BigInteger a, BigInteger b)
    {
        if(opcode is OpCode.Div or OpCode.Mod && b.IsZero)
        {
            return null;
        }
        bool fractional = type == PrimitiveType.Fractional;
        BigInteger? result = opcode switch {
            OpCode.Add => a + b,
            OpCode.Sub => a - b,
            OpCode.Mul => fractional ? (a * b) >> 64 : a * b,
            OpCode.Div => fractional ? (a << 64) / b : a / b,
            OpCode.Mod => a % b,
            OpCode.Min => BigInteger.Min(a, b),
            OpCode.Max => BigInteger.Max(a, b),
            _ => null
        };
        return result is { } value ? Wrap(type, value) : null;
    }

    private BigInteger? ReadNumber(LogicalAddress address, PrimitiveType type)
    {
        if(type == PrimitiveType.Fractional)
        {
            return address.PrimitiveType == PrimitiveType.Fractional && Memory.Read<Fractional>(address) is { } fractional ? fractional.Value : null;
        }
        return IsInteger(address.PrimitiveType) ? Memory.Read<BigInteger>(address) : null;
    }

    protected static bool IsInteger(PrimitiveType type)
    {
        return type is PrimitiveType.Integer or PrimitiveType.Modular;
    }

    private void WriteNumber(LogicalAddress address, BigInteger value)
    {
        var type = address.PrimitiveType;
        value = Wrap(type, value);
        switch(type)
        {
            case PrimitiveType.Integer when Memory.IntegerInBounds(value):
            case PrimitiveType.Modular:
                if(Memory.Resolve<BigInteger>(address) is { } integer)
                {
                    integer.Value = value;
                }
                break;
            case PrimitiveType.Fractional:
                if(Memory.Resolve<Fractional>(address) is { } fractional)
                {
                    fractional.Value = new((ulong)value);
                }
                break;
        }
    }

    static readonly BigInteger fractionalMask = UInt64.MaxValue;
    private BigInteger Wrap(PrimitiveType type, BigInteger value)
    {
        switch(type)
        {
            case PrimitiveType.Modular:
                var modulus = Memory.CommonModulus;
                value %= modulus;
                if(value.Sign < 0)
                {
                    value += modulus;
                }
                return value;
            case PrimitiveType.Fractional:
                return value & fractionalMask;
            default:
                return value;
        }
    }
}
