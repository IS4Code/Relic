using System;
using System.Numerics;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

public abstract class Executor(LogicalMemory memory)
{
    protected LogicalMemory Memory => memory;

    public void Execute(OpCode opcode, Span<LogicalAddress> operands)
    {
        switch(opcode)
        {
            case OpCode.Ret:
                Return();
                break;
            case OpCode.Call:
                if(ReadTarget(operands) is { } callee)
                {
                    Call(callee);
                }
                break;
            case OpCode.Jump:
                if(ReadTarget(operands) is { } target)
                {
                    Jump(target);
                }
                break;
            case OpCode.SysCall or OpCode.SysJump:
                if(operands.Length > 0 && operands[0].Type == PrimitiveType.Symbolic && Memory.Read<Symbol>(operands[0]) is { } system)
                {
                    SystemCall(system, operands[1..]);
                }
                if(opcode == OpCode.SysJump)
                {
                    Return();
                }
                break;
            case OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.Div or OpCode.Mod:
                Arithmetic(opcode, operands);
                break;
            case OpCode.Copy:
                Copy(operands);
                break;
            case OpCode.ReDim or OpCode.ReDimAdd or OpCode.ReDimSubtract:
                ReDim(opcode, operands);
                break;
            case OpCode.GetDim:
                GetDim(operands);
                break;
        }
    }

    protected abstract void Return();

    protected abstract void Call(Anchor target);

    protected abstract void Jump(Anchor target);

    protected abstract void SystemCall(Symbol target, Span<LogicalAddress> arguments);

    private Anchor? ReadTarget(Span<LogicalAddress> operands)
    {
        return operands.Length > 0 && operands[0].Type == PrimitiveType.Symbolic && Memory.Read<Symbol>(operands[0])?.Value is Anchor target ? target : null;
    }

    private Anchor? ReadAnchor(LogicalAddress address)
    {
        return Memory.Read<Symbol>(address with { Type = PrimitiveType.Symbolic })?.Value is Anchor anchor && anchor.Memory == Memory ? anchor : null;
    }

    protected virtual void GetDim(Span<LogicalAddress> operands)
    {
        if(operands.Length < 2)
        {
            return;
        }
        var (destination, target) = (operands[0], operands[1]);
        if(!IsInteger(destination.Type) || ReadAnchor(target) is not { } anchor)
        {
            return;
        }
        WriteNumber(destination, anchor.Extent[target.Type]);
    }

    protected virtual void ReDim(OpCode opcode, Span<LogicalAddress> operands)
    {
        if(operands.Length < 2)
        {
            return;
        }
        var (target, source) = (operands[0], operands[1]);
        if(
            ReadAnchor(target) is not { } anchor ||
            !IsInteger(source.Type) ||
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
            case OpCode.ReDimSubtract:
                Memory.ResizeBy(new(anchor, target.Type, -value));
                break;
        }
    }

    protected virtual void Arithmetic(OpCode opcode, Span<LogicalAddress> operands)
    {
        if(operands.Length <= 2)
        {
            return;
        }
        var destination = operands[0];
        var type = destination.Type;
        if(!IsSupported(opcode, type) || ReadNumber(destination, type) is not { } value)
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

    protected virtual void Copy(Span<LogicalAddress> operands)
    {
        if(operands.Length < 2)
        {
            return;
        }
        var (destination, source) = (operands[0], operands[1]);
        if(destination.Type == PrimitiveType.Symbolic)
        {
            if(source.Type == PrimitiveType.Symbolic && Memory.Read<Symbol>(source) is { } symbol && Memory.Resolve<Symbol>(destination) is { } target)
            {
                target.Value = symbol;
            }
        }
        else if(ReadNumber(source, destination.Type) is { } value)
        {
            WriteNumber(destination, value);
        }
    }

    private static bool IsSupported(OpCode opcode, PrimitiveType type)
    {
        // Only those with unambiguous definition
        return type switch {
            PrimitiveType.Integer => true,
            PrimitiveType.Modular => opcode is OpCode.Add or OpCode.Sub,
            PrimitiveType.Fractional => opcode is OpCode.Mul,
            _ => false
        };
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
            _ => null
        };
        return result is { } value ? Wrap(type, value) : null;
    }

    private BigInteger? ReadNumber(LogicalAddress address, PrimitiveType type)
    {
        if(type == PrimitiveType.Fractional)
        {
            return address.Type == PrimitiveType.Fractional && Memory.Read<Fractional>(address) is { } fractional ? fractional.Value : null;
        }
        return IsInteger(address.Type) ? Memory.Read<BigInteger>(address) : null;
    }

    protected static bool IsInteger(PrimitiveType type)
    {
        return type is PrimitiveType.Integer or PrimitiveType.Modular;
    }

    private void WriteNumber(LogicalAddress address, BigInteger value)
    {
        var type = address.Type;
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
