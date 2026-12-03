using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

public class Executor(LogicalMemory memory)
{
    protected LogicalMemory Memory => memory;

    public void Execute(OpCode opcode, Span<LogicalAddress> operands)
    {
        switch(opcode)
        {
            #region Arithmetic
            case OpCode.Add when ParseArithmeticOperation(ref operands, out var destination):
            {
                var value =
                    Memory.Read<BigInteger>(operands[0]) is { } argument1 &&
                    Memory.Read<BigInteger>(operands[1]) is { } argument2 ?
                    argument1 + argument2 : destination.Value;
                foreach(var operand in operands[2..])
                {
                    if(Memory.Read<BigInteger>(operand) is { } argument)
                    {
                        value += argument;
                    }
                }
                destination.Value = value;
            }
            break;
            case OpCode.Sub when ParseArithmeticOperation(ref operands, out var destination):
            {
                var value =
                    Memory.Read<BigInteger>(operands[0]) is { } argument1 &&
                    Memory.Read<BigInteger>(operands[1]) is { } argument2 ?
                    argument1 - argument2 : destination.Value;
                foreach(var operand in operands[2..])
                {
                    if(Memory.Read<BigInteger>(operand) is { } argument)
                    {
                        value -= argument;
                    }
                }
                destination.Value = value;
            }
            break;
            case OpCode.Mul when ParseArithmeticOperation(ref operands, out var destination):
            {
                var value =
                    Memory.Read<BigInteger>(operands[0]) is { } argument1 &&
                    Memory.Read<BigInteger>(operands[1]) is { } argument2 ?
                    argument1 * argument2 : destination.Value;
                foreach(var operand in operands[2..])
                {
                    if(Memory.Read<BigInteger>(operand) is { } argument)
                    {
                        value *= argument;
                    }
                }
                destination.Value = value;
            }
            break;
            case OpCode.Div when ParseArithmeticOperation(ref operands, out var destination):
            {
                var value =
                    Memory.Read<BigInteger>(operands[0]) is { } argument1 &&
                    Memory.Read<BigInteger>(operands[1]) is { IsZero: false } argument2 ?
                    argument1 / argument2 : destination.Value;
                foreach(var operand in operands[2..])
                {
                    if(Memory.Read<BigInteger>(operand) is { IsZero: false } argument)
                    {
                        value /= argument;
                    }
                }
                destination.Value = value;
            }
            break;
            case OpCode.Mod when ParseArithmeticOperation(ref operands, out var destination):
            {
                var value =
                    Memory.Read<BigInteger>(operands[0]) is { } argument1 &&
                    Memory.Read<BigInteger>(operands[1]) is { IsZero: false } argument2 ?
                    argument1 % argument2 : destination.Value;
                foreach(var operand in operands[2..])
                {
                    if(Memory.Read<BigInteger>(operand) is { IsZero: false } argument)
                    {
                        value %= argument;
                    }
                }
                destination.Value = value;
            }
            break;
            #endregion
        }
    }

    private bool ParseArithmeticOperation(ref Span<LogicalAddress> operands, out PhysicalAddress<BigInteger> destination)
    {
        if(operands.Length <= 2)
        {
            Unsafe.SkipInit(out destination);
            return false;
        }
        if(Memory.Resolve<BigInteger>(operands[0]) is not { } dest)
        {
            Unsafe.SkipInit(out destination);
            return false;
        }
        operands = operands[1..];
        destination = dest;
        return true;
    }
}
