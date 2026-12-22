using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.ExceptionServices;
using RelicEngine.Memory;
using RelicEngine.Resources;

namespace RelicEngine.Execution;

public abstract class Executor(LogicalMemory memory) : Environment(memory)
{
    List<ExceptionDispatchInfo>? deferredExceptions;
    volatile bool interrupted;

    public void Interrupt()
    {
        interrupted = true;
    }

    protected bool Interrupted {
        get => interrupted;
        set => interrupted = value;
    }

    public void Execute(OpCode opcode, ReadOnlySpan<LogicalAddress> operands)
    {
        try
        {
            Dispatch(opcode, operands);
        }
        catch(InstructionAbortedException)
        {
            // Aborted by a resource constraint
        }
        ThrowDeferred();
    }

    protected void Dispatch(OpCode opcode, ReadOnlySpan<LogicalAddress> operands)
    {
        switch(opcode)
        {
            case OpCode.Call:
                Invoke(operands);
                break;
            case OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.InvMul or OpCode.Div or OpCode.Mod or OpCode.Min or OpCode.Max:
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
            case OpCode.Block:
                Block(operands);
                break;
            case OpCode.ReDim or OpCode.ReDimAdd or OpCode.ReDimSub:
                ReDim(opcode, operands);
                break;
            case OpCode.GetDim:
                GetDim(operands);
                break;
            case OpCode.Lea:
                Lea(operands);
                break;
            case OpCode.Push or OpCode.Pop:
                Push(opcode, operands);
                break;
            case OpCode.Bind:
                Bind(operands);
                break;
        }
    }

    protected override void Defer(Exception exception)
    {
        (deferredExceptions ??= new()).Add(ExceptionDispatchInfo.Capture(exception));
    }

    protected void ThrowDeferred()
    {
        if(deferredExceptions is not { } list)
        {
            return;
        }
        deferredExceptions = null;
        if(list.Count == 1)
        {
            list[0].Throw();
        }
        var exceptions = new Exception[list.Count];
        for(int i = 0; i < list.Count; i++)
        {
            exceptions[i] = list[i].SourceException;
        }
        throw new AggregateException(exceptions);
    }

    protected abstract void ResizeFrame(Typed<BigInteger> sizes);

    protected abstract void Call(Anchor target, ReadOnlySpan<LogicalAddress> arguments);

    protected abstract void Repeat(Symbol target, BigInteger count, ReadOnlySpan<LogicalAddress> operands);

    protected virtual void SystemCall(Symbol target, SystemFunction function, int overload, ReadOnlySpan<LogicalAddress> arguments)
    {
        function.Invoke(arguments, overload, this);
    }

    private void Invoke(ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length == 0 || ReadTarget(operands[0]) is not { } target)
        {
            return;
        }
        Invoke(target, operands[1..]);
    }

    protected void Invoke(Symbol target, ReadOnlySpan<LogicalAddress> arguments)
    {
        switch(target.Value)
        {
            case Anchor anchor:
                if(NextCycle())
                {
                    Call(anchor, arguments);
                }
                break;
            case OpCode intrinsic:
                if(Signature.IsValid(intrinsic, arguments) && NextCycle())
                {
                    Dispatch(intrinsic, arguments);
                }
                break;
            case SystemFunction function:
                if(Signature.Match(function.Signatures, arguments) is var overload and >= 0 && NextCycle())
                {
                    SystemCall(target, function, overload, arguments);
                }
                break;
        }
    }

    private Symbol? ReadTarget(LogicalAddress address)
    {
        return address.PrimitiveType == PrimitiveType.Symbolic ? Memory.Read<Symbol>(address) : null;
    }

    protected virtual void Block(ReadOnlySpan<LogicalAddress> operands)
    {
        if(
            operands.Length < 2 ||
            ReadTarget(operands[0]) is not { } target ||
            !IsInteger(operands[1].PrimitiveType) ||
            Memory.Read<BigInteger>(operands[1]) is not { } count ||
            count.IsZero
        )
        {
            return;
        }
        var rest = operands[2..];
        if(
            (target.Value is OpCode opCode && !Signature.IsValid(opCode, rest)) ||
            (target.Value is SystemFunction function && Signature.Match(function.Signatures, rest) < 0)
        )
        {
            // Invalid
            return;
        }
        if(OutputIsRight(rest, count))
        {
            // Start from the far end
            var reversed = new LogicalAddress[rest.Length];
            var shift = count - count.Sign;
            for(int i = 0; i < rest.Length; i++)
            {
                reversed[i] = rest[i].Offset(shift);
            }
            rest = reversed;
            count = -count;
        }
        switch(target.Value)
        {
            // Same as repetition
            case OpCode.Copy when rest[0].PrimitiveType == rest[1].PrimitiveType:
                Memory.CopyBlock(rest[0], rest[1], count);
                break;
            case OpCode.Swap:
                Memory.SwapBlock(rest[0], rest[1], count);
                break;
            default:
                Repeat(target, count, rest);
                break;
        }
    }

    private bool OutputIsRight(ReadOnlySpan<LogicalAddress> operands, BigInteger count)
    {
        if(operands.Length < 2 || operands[0].PrimitiveType != operands[1].PrimitiveType)
        {
            return false;
        }
        var (output, input) = (operands[0], operands[1]);
        var distance = count.Sign > 0 ? Memory.GetDistance(input, output) : Memory.GetDistance(output, input);
        return distance is { } ahead && !ahead.IsZero && ahead < BigInteger.Abs(count);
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

    protected virtual void Push(OpCode opcode, ReadOnlySpan<LogicalAddress> operands)
    {
        Typed<BigInteger> sizes = default;
        foreach(var operand in operands)
        {
            if(Memory.Read<BigInteger>(operand with { Type = PrimitiveType.Integer }) is { } size)
            {
                try
                {
                    sizes[operand.PrimitiveType] += opcode == OpCode.Pop ? -size : size;
                }
                catch(OverflowException)
                {
                    // Skipped
                }
            }
        }
        ResizeFrame(sizes);
    }

    protected virtual void Lea(ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length < 3)
        {
            return;
        }
        var (anchorDestination, indexDestination, source) = (operands[0], operands[1], operands[2]);
        if(source.Anchor is not { } anchor || anchorDestination.PrimitiveType != PrimitiveType.Symbolic || !IsInteger(indexDestination.PrimitiveType))
        {
            return;
        }
        // No need to resolve source
        if(Memory.Resolve<Symbol>(anchorDestination) is { } target)
        {
            target.Value = new(anchor);
        }
        WriteNumber(indexDestination, source.Index);
    }

    protected virtual void Bind(ReadOnlySpan<LogicalAddress> operands)
    {
        if(
            operands.Length < 2 ||
            operands[1].PrimitiveType != PrimitiveType.Symbolic ||
            ReadAnchor(operands[0]) is not { } anchor ||
            Memory.Read<Symbol>(operands[1]) is not { } symbol
        )
        {
            return;
        }
        if(symbol == Symbol.Null)
        {
            Memory.Unbind(anchor);
            return;
        }
        if(symbol.Value is not ResourcePath path || ResourceSystem is not { } system || !system.TryOpen(path, out var resource))
        {
            return;
        }
        bool bound = false;
        try
        {
            // Extents are readable as integers
            long bits = 0;
            foreach(var (_, source) in resource.Source)
            {
                bits = Math.Max(bits, source.Extent.GetBitLength());
            }
            bound = Acquire(Resource.IntegerBits, bits) && Memory.Bind(anchor, path.Path, resource);
        }
        finally
        {
            if(!bound)
            {
                resource.Close();
            }
        }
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
                ResizeBlock(new(anchor, target.Type, value), false);
                break;
            case OpCode.ReDimAdd:
                ResizeBlock(new(anchor, target.Type, value), true);
                break;
            case OpCode.ReDimSub:
                ResizeBlock(new(anchor, target.Type, -value), true);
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
        if(type == PrimitiveType.Fractional || HasFractional(operands[1..]))
        {
            MixedBinary(opcode, operands);
            return;
        }
        if(Memory.ReadNumber(destination, type) is not { } value)
        {
            return;
        }
        if(
            Memory.ReadNumber(operands[1], type) is { } argument1 &&
            Memory.ReadNumber(operands[2], type) is { } argument2 &&
            Apply(opcode, destination.Type, argument1, argument2) is { } initial
        )
        {
            value = initial;
        }
        foreach(var operand in operands[3..])
        {
            if(Memory.ReadNumber(operand, type) is { } argument && Apply(opcode, destination.Type, value, argument) is { } result)
            {
                value = result;
            }
        }
        WriteNumber(destination, value);
    }

    private static bool HasFractional(ReadOnlySpan<LogicalAddress> operands)
    {
        foreach(var operand in operands)
        {
            if(operand.PrimitiveType == PrimitiveType.Fractional)
            {
                return true;
            }
        }
        return false;
    }

    private void MixedBinary(OpCode opcode, ReadOnlySpan<LogicalAddress> operands)
    {
        var destination = operands[0];
        if(ReadMixed(destination, destination) is not { } value)
        {
            return;
        }
        if(ReadMixed(operands[1], destination) is { } argument && ApplyMixed(opcode, destination, argument, operands[2]) is { } initial)
        {
            value = initial;
        }
        foreach(var operand in operands[3..])
        {
            if(ApplyMixed(opcode, destination, value, operand) is { } result)
            {
                value = result;
            }
        }
        if(destination.PrimitiveType == PrimitiveType.Fractional)
        {
            Memory.WriteFractional(destination, value.Fraction);
        }
        else
        {
            WriteNumber(destination, value.Truncate());
        }
    }

    private Real? ReadMixed(LogicalAddress address, LogicalAddress destination)
    {
        if(address.PrimitiveType == PrimitiveType.Fractional)
        {
            return Memory.ReadFractional(address);
        }
        return Memory.ReadNumber(address, destination.PrimitiveType == PrimitiveType.Modular ? PrimitiveType.Modular : PrimitiveType.Integer);
    }

    private Real? ApplyMixed(OpCode opcode, LogicalAddress destination, Real a, LogicalAddress operand)
    {
        try
        {
            return ComputeMixed(opcode, destination, a, operand);
        }
        catch(OverflowException)
        {
            return null;
        }
    }

    private Real? ComputeMixed(OpCode opcode, LogicalAddress destination, Real a, LogicalAddress operand)
    {
        if(opcode is OpCode.Min or OpCode.Max)
        {
            return ReadMixed(operand, destination) is { } b ? Extremum(opcode, destination.Type, a, b) : null;
        }
        if(Memory.ReadFractional(operand) is { } fraction)
        {
            return opcode switch {
                OpCode.Add => a + fraction,
                OpCode.Sub => a - fraction,
                OpCode.Mul when destination.PrimitiveType == PrimitiveType.Modular => ScaleModular(a, fraction, destination.Type.Size),
                OpCode.Mul => a * fraction,
                OpCode.InvMul when fraction.IsZero => a,
                OpCode.InvMul when destination.PrimitiveType == PrimitiveType.Modular => ScaleModular(a - BigInteger.One, -fraction, destination.Type.Size) + BigInteger.One,
                OpCode.InvMul => (a - BigInteger.One) * -fraction + BigInteger.One,
                OpCode.Div when !fraction.IsZero => a / fraction,
                OpCode.Mod when !fraction.IsZero => a % fraction,
                _ => null
            };
        }
        if(ReadMixed(operand, destination) is not { Whole: var number })
        {
            return null;
        }
        return opcode switch {
            OpCode.Add => a + number,
            OpCode.Sub => a - number,
            OpCode.Mul => a * number,
            OpCode.InvMul => (a - BigInteger.One) * (BigInteger.One - number) + BigInteger.One,
            OpCode.Div when !number.IsZero => a / number,
            OpCode.Mod when !number.IsZero => a % number,
            _ => null
        };
    }

    private static Real ScaleModular(Real value, Fractional factor, BigInteger modulus)
    {
        var remainder = value.Whole.PositiveModulo(modulus);
        return new Real(remainder, value.Fraction) * factor + (value.Whole - remainder);
    }

    protected virtual void Unary(OpCode opcode, ReadOnlySpan<LogicalAddress> operands)
    {
        if(operands.Length < 2)
        {
            return;
        }
        var (destination, source) = (operands[0], operands[1]);
        var type = destination.PrimitiveType;
        if(type == PrimitiveType.Fractional)
        {
            Fractional? fractionalResult = Memory.ReadFractional(source) is not { } fraction ? null : opcode switch {
                OpCode.Neg => -fraction,
                OpCode.Inv => ~fraction,
                _ => null
            };
            if(fractionalResult is { } fractionalWritten)
            {
                Memory.WriteFractional(destination, fractionalWritten);
            }
            return;
        }
        if(Memory.ReadNumber(source, type) is not { } value)
        {
            return;
        }
        BigInteger? result;
        try
        {
            result = opcode switch {
                OpCode.Incr => value + 1,
                OpCode.Decr => value - 1,
                OpCode.Neg => -value,
                OpCode.Abs => BigInteger.Abs(value),
                OpCode.Inv => BigInteger.One - value,
                _ => null
            };
        }
        catch(OverflowException)
        {
            return;
        }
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
        bool ordered = opcode is not (OpCode.Eq or OpCode.Neq);
        Comparand? previous = null;
        for(int i = 1; i < operands.Length; i++)
        {
            if(ReadComparand(operands[i], ordered) is not { } next)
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

    private readonly record struct Comparand(PrimitiveType Type, BigInteger Number, BigInteger Modulus, Fractional Fraction, Symbol Symbol);

    private Comparand? ReadComparand(LogicalAddress address, bool ordered)
    {
        switch(address.PrimitiveType)
        {
            case PrimitiveType.Integer or PrimitiveType.Modular:
                if(ordered || address.PrimitiveType == PrimitiveType.Integer)
                {
                    return Memory.ReadNumber(address, PrimitiveType.Integer) is { } integer ? new(PrimitiveType.Integer, integer, default, default, default) : null;
                }
                return Memory.Read<BigInteger>(address) is { } stored ? new(PrimitiveType.Integer, stored, address.Type.Size, default, default) : null;
            case PrimitiveType.Fractional:
                return Memory.Read<Fractional>(address) is { } fractional ? new(PrimitiveType.Fractional, default, default, fractional, default) : null;
            case PrimitiveType.Symbolic:
                return Memory.Read<Symbol>(address) is { } symbol ? new(PrimitiveType.Symbolic, default, default, default, symbol) : null;
            default:
                return null;
        }
    }

    private bool Compare(OpCode opcode, Comparand a, Comparand b)
    {
        return opcode switch {
            OpCode.Gt => Order(a, b) > 0,
            OpCode.Gte => Order(a, b) >= 0,
            OpCode.Lt => Order(a, b) < 0,
            OpCode.Lte => Order(a, b) <= 0,
            OpCode.Eq => AreEqual(a, b),
            OpCode.Neq => !AreEqual(a, b),
            _ => false
        };
    }

    private static int Order(Comparand a, Comparand b)
    {
        return (a.Type, b.Type) switch {
            (PrimitiveType.Fractional, PrimitiveType.Fractional) => a.Fraction.CompareTo(b.Fraction),
            (PrimitiveType.Fractional, _) => Order(a.Fraction, b.Number),
            (_, PrimitiveType.Fractional) => -Order(b.Fraction, a.Number),
            _ => a.Number.CompareTo(b.Number)
        };
    }

    private static int Order(Fractional fraction, BigInteger number)
    {
        return number.Sign < 0 ? 1 : !number.IsZero ? -1 : fraction.IsZero ? 0 : 1;
    }

    private bool AreEqual(Comparand a, Comparand b)
    {
        if(a.Type != b.Type)
        {
            // Only 0 on both sides
            return a.Type == PrimitiveType.Fractional ? a.Fraction.IsZero && IsZero(b) : b.Fraction.IsZero && IsZero(a);
        }
        switch(a.Type)
        {
            case PrimitiveType.Symbolic:
                return a.Symbol.Equals(b.Symbol);
            case PrimitiveType.Fractional:
                return a.Fraction == b.Fraction;
            default:
                return (a.Modulus.IsZero, b.Modulus.IsZero) switch {
                    (true, true) => a.Number == b.Number,
                    // Congruence
                    (false, false) => (a.Number - b.Number) % a.Modulus == 0,
                    (true, false) => EqualsRemainder(a.Number, b.Number, b.Modulus),
                    (false, true) => EqualsRemainder(b.Number, a.Number, a.Modulus)
                };
        }
    }

    private static bool IsZero(Comparand number)
    {
        return number.Modulus.IsZero ? number.Number.IsZero : (number.Number % number.Modulus).IsZero;
    }

    private static bool EqualsRemainder(BigInteger integer, BigInteger stored, BigInteger modulus)
    {
        return integer.Sign >= 0 && integer < modulus && (integer - stored) % modulus == 0;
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
        else if(destination.PrimitiveType == PrimitiveType.Fractional)
        {
            if(Memory.ReadFractional(source) is { } fraction)
            {
                Memory.WriteFractional(destination, fraction);
            }
        }
        else if(Memory.ReadNumber(source, destination.PrimitiveType) is { } value)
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

    private static Real Extremum(OpCode opcode, OperandType type, Real a, Real b)
    {
        int order = type.PrimitiveType == PrimitiveType.Modular ? CompareModular(a, b, type.Size) : a.CompareTo(b);
        return (opcode == OpCode.Min ? order <= 0 : order >= 0) ? a : b;
    }

    private static int CompareModular(Real a, Real b, BigInteger modulus)
    {
        int order = new Real(a.Whole.PositiveModulo(modulus), a.Fraction).CompareTo(new Real(b.Whole.PositiveModulo(modulus), b.Fraction));
        return order != 0 ? order : a.CompareTo(b);
    }

    private BigInteger? Apply(OpCode opcode, OperandType type, BigInteger a, BigInteger b)
    {
        if(opcode is OpCode.Div or OpCode.Mod && b.IsZero)
        {
            return null;
        }
        BigInteger? result;
        try
        {
            result = opcode switch {
                OpCode.Add => a + b,
                OpCode.Sub => a - b,
                OpCode.Mul => a * b,
                OpCode.InvMul => a + b - a * b,
                OpCode.Div => a / b,
                OpCode.Mod => a % b,
                OpCode.Min or OpCode.Max => Extremum(opcode, type, a, b).Whole,
                _ => null
            };
        }
        catch(OverflowException)
        {
            return null;
        }
        return result is { } value ? Memory.Wrap(type.PrimitiveType, value) : null;
    }

    protected static bool IsInteger(PrimitiveType type)
    {
        return type is PrimitiveType.Integer or PrimitiveType.Modular;
    }
}
