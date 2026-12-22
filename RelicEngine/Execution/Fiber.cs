using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

public class Fiber(Anchor entryPoint) : Executor(entryPoint.Memory)
{
    Anchor entryPoint = entryPoint;
    readonly List<Frame> callStack = new();
    Frame frame;
    // Count of entered functions
    long entered;
    // Dispatched instruction not finished yet
    bool completing;
    bool modulusChecked;

    public int CallDepth => callStack.Count;

    readonly List<LogicalAddress> operandsBuffer = new(4);
    public void Run()
    {
        Interrupted = false;
        if(!CheckModulus())
        {
            ThrowDeferred();
            return;
        }
        if(frame.Code is null)
        {
            // First execution - start at entry point
            Enter(entryPoint, null);
        }
        while(frame.Code is { } current)
        {
            try
            {
                if(!StepInstruction(current))
                {
                    break;
                }
            }
            catch(Exception e)
            {
                Abort();
                if(e is not InstructionAbortedException)
                {
                    Defer(e);
                    ThrowDeferred();
                }
            }
            if(Interrupted)
            {
                break;
            }
        }
        ThrowDeferred();
    }

    private bool CheckModulus()
    {
        if(modulusChecked)
        {
            return true;
        }
        try
        {
            Acquire(Resource.IntegerBits, (Memory.CommonModulus - 1).GetBitLength());
        }
        catch(InstructionAbortedException)
        {
            return false;
        }
        modulusChecked = true;
        return true;
    }

    private void Abort()
    {
        // Pending repetitions belong to the aborted instruction
        frame.Repetition = null;
        completing = false;
        if(frame.Returning)
        {
            Return();
        }
    }

    private bool StepInstruction(Anchor current)
    {
        if(completing || frame.Repetition is not null)
        {
            // Returned from a repeated call or restored
            completing = false;
            Resume();
            return true;
        }
        if(frame.CodeIndex.Symbolic >= current.SymbolicBlock.Length && !Memory.Size.Symbolic.IsZero)
        {
            FallThrough(current);
            return true;
        }
        if(Memory.Read<Symbol>(new(current, PrimitiveType.Symbolic, frame.CodeIndex.Symbolic++)) is not { } instructionSymbol)
        {
            // TODO Singularity
            return false;
        }
        if(instructionSymbol.Value is not Instruction instruction)
        {
            // Unrecognized
            return true;
        }

        operandsBuffer.Clear();
        var operandDefinitions = instruction.Operands;
        int operandsStart = instruction.Conditional ? 1 : 0;
        if(instruction.Overload is not { } info)
        {
            // Invalid - skip all operands
            SkipOperands(instruction, 0, null);
            return true;
        }
        if(instruction.Conditional)
        {
            var conditionAddress = ReadOperand(operandDefinitions[0]);
            if(Memory.Read<BigInteger>(conditionAddress) is not { } condition || condition.IsEven)
            {
                // Disabled - skip remaining operands
                SkipOperands(instruction, 1, info);
                return true;
            }
        }

        for(int i = operandsStart; i < operandDefinitions.Count; i++)
        {
            var definition = operandDefinitions[i];
            var address = info[Signature.GetOperandIndex(instruction, i - operandsStart)].OverrideType is { } overridden
                ? ReadOperand(definition with { Type = overridden }) with { Type = definition.Type }
                : ReadOperand(definition);
            operandsBuffer.Add(address);
            if(i == operandsStart && instruction.Reflexive)
            {
                // Duplicate first operand
                operandsBuffer.Add(address);
            }
        }

        frame.Returning = instruction.Returning;
        var before = entered;
        completing = true;
        Dispatch(instruction.OpCode, CollectionsMarshal.AsSpan(operandsBuffer));
        if(entered == before)
        {
            // Still the same function
            completing = false;
            Resume();
        }
        return true;
    }

    private void FallThrough(Anchor current)
    {
        // Enters the next anchor
        frame.Returning = true;
        if(!NextCycle())
        {
            Return();
            return;
        }
        frame.Returning = false;
        while(frame.CodeIndex.Symbolic >= current.SymbolicBlock.Length)
        {
            foreach(var (type, length) in current.Length)
            {
                frame.CodeIndex[type] -= length;
            }
            current = current.Right;
        }
        frame.Code = current;
    }

    protected override void Repeat(Symbol target, BigInteger count, ReadOnlySpan<LogicalAddress> operands)
    {
        frame.Repetition = new(target, count, operands.ToArray(), frame.Repetition);
    }

    private void Resume()
    {
        var before = entered;
        while(frame.Repetition is { } repetition)
        {
            // Run pending repetition
            if(!repetition.MoveNext())
            {
                frame.Repetition = repetition.Outer;
                continue;
            }
            Invoke(repetition.Target, repetition.Operands);
            if(entered != before)
            {
                // Continues when the function returns
                return;
            }
        }
        if(frame.Returning)
        {
            Return();
        }
    }

    protected override void Call(Anchor target, ReadOnlySpan<LogicalAddress> arguments)
    {
        // Resolve before changing the memory
        var sources = new PhysicalAddress?[arguments.Length];
        for(int i = 0; i < arguments.Length; i++)
        {
            sources[i] = Memory.Resolve(arguments[i]);
        }
        if(frame is { Code: not null, Returning: true, Repetition: null } && (frame.Arguments is null || arguments.Length > 0))
        {
            // Tail call replaces the frame
            if(frame.Arguments is { } current)
            {
                // Swap/forward arguments
                var values = Snapshot(arguments, sources);
                Forward(current, sources);
                PopArguments();
                DropPopped(current, arguments, sources);
                Enter(target, PushArguments(target, arguments, sources, values));
                return;
            }
        }
        else if(frame.Code is not null)
        {
            if(!Acquire(Resource.Calls, callStack.Count + 1))
            {
                return;
            }
            var pushed = PushArguments(target, arguments, sources, sources);
            callStack.Add(frame);
            Enter(target, pushed);
            return;
        }
        Enter(target, PushArguments(target, arguments, sources, sources));
    }

    readonly Anchor argumentsSnapshot = new LogicalMemory().AddAnchor();
    private PhysicalAddress?[] Snapshot(ReadOnlySpan<LogicalAddress> arguments, PhysicalAddress?[] sources)
    {
        var values = new PhysicalAddress?[sources.Length];
        for(int i = 0; i < sources.Length; i++)
        {
            if(sources[i] is { } source)
            {
                var copy = new PhysicalAddress(argumentsSnapshot[arguments[i].PrimitiveType], i);
                source.CopyTo(copy);
                values[i] = copy;
            }
        }
        return values;
    }

    private static void Forward(Arguments current, PhysicalAddress?[] sources)
    {
        for(int i = 0; i < sources.Length; i++)
        {
            if(sources[i] is not { } source)
            {
                continue;
            }
            foreach(var argument in current.Values)
            {
                if(argument.Slot == source)
                {
                    // Results go to the caller's source
                    sources[i] = argument.Source;
                    break;
                }
            }
        }
    }

    private static void DropPopped(Arguments current, ReadOnlySpan<LogicalAddress> arguments, PhysicalAddress?[] sources)
    {
        for(int i = 0; i < sources.Length; i++)
        {
            if(sources[i] is not { } source)
            {
                continue;
            }
            var block = current.Stack[arguments[i].PrimitiveType];
            var extent = block.Extent;
            if(source.Block == block && (source.Index < BigInteger.Min(extent, 0) || source.Index >= BigInteger.Max(extent, 0)))
            {
                // Was in the dropped frame
                sources[i] = null;
            }
        }
    }

    protected override void ResizeFrame(Typed<BigInteger> sizes)
    {
        if(frame.Code is not { } code)
        {
            return;
        }
        var arguments = frame.Arguments ??= new(code.Left, []);
        foreach(var (type, size) in sizes)
        {
            ResizeStack(arguments, type, size);
        }
    }

    private void ResizeStack(Arguments arguments, PrimitiveType type, BigInteger size, bool limited = true)
    {
        if(size.IsZero)
        {
            return;
        }
        var stack = arguments.Stack;
        // Stack top is in the extent's direction
        var sign = stack[type].Extent.Sign > 0 ? 1 : -1;
        BigInteger pushed;
        try
        {
            pushed = arguments.PushedSize[type] + size;
        }
        catch(OverflowException)
        {
            return;
        }
        var address = new LogicalAddress(stack, type, sign * size);
        if(limited ? ResizeBlock(address, true) : Memory.ResizeBy(address))
        {
            arguments.PushedSize[type] = pushed;
        }
    }

    private void Enter(Anchor target, Arguments? arguments)
    {
        frame = new() { Code = target, Arguments = arguments };
        completing = false;
        entered++;
    }

    private void Return()
    {
        do
        {
            PopArguments();
            if(callStack.Count == 0)
            {
                // Finished, restart at entry point
                frame = default;
                return;
            }
            frame = callStack[^1];
            callStack.RemoveAt(callStack.Count - 1);
        }
        while(frame is { Returning: true, Repetition: null });
    }

    private Arguments? PushArguments(Anchor target, ReadOnlySpan<LogicalAddress> values, PhysicalAddress?[] sources, PhysicalAddress?[] copies)
    {
        if(values.IsEmpty)
        {
            return null;
        }
        Typed<BigInteger> counts = default;
        foreach(var value in values)
        {
            counts[value.PrimitiveType]++;
        }

        var stack = target.Left;
        var arguments = new Arguments(stack, []);
        foreach(var (type, count) in counts)
        {
            ResizeStack(arguments, type, count);
        }
        var pushed = arguments.PushedSize;

        var slots = new List<Argument>(values.Length);
        Typed<BigInteger> positions = default;
        for(int i = 0; i < values.Length; i++)
        {
            var type = values[i].PrimitiveType;
            var position = positions[type]++;
            var block = stack[type];
            // First argument is at the stack top
            var index = block.Extent.Sign < 0 ? position : block.Length - 1 - position;
            // TODO Partially pushed arguments?
            if(pushed[type].IsZero || Memory.Resolve(new LogicalAddress(stack, type, index)) is not { } slot)
            {
                continue;
            }
            if(copies[i] is { } copy)
            {
                copy.CopyTo(slot);
            }
            slots.Add(new(sources[i], slot));
        }
        return arguments with { Values = slots.ToArray() };
    }

    private void PopArguments()
    {
        if(frame.Arguments is not { } current)
        {
            return;
        }
        frame.Arguments = null;
        foreach(var (source, slot) in current.Values)
        {
            if(source is { } target)
            {
                slot.CopyTo(target);
            }
        }
        foreach(var (type, count) in current.PushedSize)
        {
            // Same as pop, without limits
            ResizeStack(current, type, -count, false);
        }
    }

    private void SkipOperands(Instruction instruction, int start, Signature? info)
    {
        var operandDefinitions = instruction.Operands;
        int operandsStart = instruction.Conditional ? 1 : 0;
        for(int i = start; i < operandDefinitions.Count; i++)
        {
            var definition = operandDefinitions[i];
            if(i < operandsStart)
            {
                SkipOperand(definition);
                continue;
            }
            int operandIndex = Signature.GetOperandIndex(instruction, i - operandsStart);
            var overridden = info is not null ? info[operandIndex].OverrideType : Signature.GetOverrideType(instruction.OpCode, operandIndex);
            SkipOperand(overridden is { } type ? definition with { Type = type } : definition);
        }
    }

    private BigInteger? ReadInteger(OperandSource source, ref bool invalid)
    {
        var result = Memory.Read<BigInteger>(ReadOperand(new(PrimitiveType.Integer, source)));
        if(result is null)
        {
            invalid = true;
        }
        return result;
    }

    private LogicalAddress ReadOperand(OperandDefinition definition)
    {
        var type = definition.Type;
        if(definition.Source.TryGetImmediate(out int count))
        {
            // Immediate - address comes from constant block
            var constantIndex = frame.CodeIndex[type];
            frame.CodeIndex[type] += count;
            return new(frame.Code, type, constantIndex);
        }
        if(!definition.Source.TryGetIndex(out var data))
        {
            return LogicalAddress.Null with { Type = type };
        }

        // Read all operands fully first
        var anchorSymbol = Memory.Read<Symbol>(ReadOperand(new(PrimitiveType.Symbolic, data.Anchor)));

        bool invalid = false;
        var index = BigInteger.Zero;
        foreach(var term in data.Sum)
        {
            var product = BigInteger.One;
            foreach(var factor in term)
            {
                var value = ReadInteger(factor, ref invalid) ?? BigInteger.Zero;
                try
                {
                    product *= value;
                }
                catch(OverflowException)
                {
                    // Out of range like an unreadable factor
                    invalid = true;
                }
            }
            try
            {
                index += product;
            }
            catch(OverflowException)
            {
                invalid = true;
            }
        }

        if(invalid || anchorSymbol?.Value is not Anchor anchor)
        {
            return LogicalAddress.Null with { Type = type };
        }

        return new(anchor, type, index);
    }

    private void SkipOperand(OperandDefinition definition)
    {
        PrimitiveType type = definition.Type;
        if(definition.Source.TryGetImmediate(out int count))
        {
            // Immediate - advance index
            frame.CodeIndex[type] += count;
            return;
        }
        if(!definition.Source.TryGetIndex(out var data))
        {
            return;
        }

        // Read all operands fully first
        SkipOperand(new(PrimitiveType.Symbolic, data.Anchor));

        foreach(var term in data.Sum)
        {
            foreach(var factor in term)
            {
                SkipOperand(new(PrimitiveType.Integer, factor));
            }
        }
    }

    internal FiberState Capture()
    {
        var calls = ImmutableArray.CreateBuilder<FrameState>(callStack.Count);
        foreach(var suspended in callStack)
        {
            calls.Add(Capture(suspended));
        }
        return new(entryPoint, Capture(frame), calls.MoveToImmutable(), completing);
    }

    private static FrameState Capture(Frame frame)
    {
        ArgumentsState? arguments = null;
        if(frame.Arguments is { } current)
        {
            var values = ImmutableArray.CreateBuilder<ArgumentState>(current.Values.Length);
            foreach(var (source, slot) in current.Values)
            {
                values.Add(new(source, slot));
            }
            arguments = new(current.Stack, current.PushedSize, values.MoveToImmutable());
        }
        return new(frame.Code, frame.CodeIndex, arguments, frame.Returning, Capture(frame.Repetition));
    }

    private static RepetitionState? Capture(Repetition? repetition)
    {
        if(repetition is null)
        {
            return null;
        }
        return new(repetition.Target, repetition.Count, repetition.Index, repetition.Original.ToImmutableArray(), Capture(repetition.Outer));
    }

    internal void Restore(FiberState state)
    {
        CheckAnchor(state.EntryPoint);
        var restored = Restore(state.Frame);
        var calls = new List<Frame>(state.CallStack.Length);
        foreach(var suspended in state.CallStack)
        {
            calls.Add(Restore(suspended));
        }
        entryPoint = state.EntryPoint;
        frame = restored;
        callStack.Clear();
        callStack.AddRange(calls);
        completing = state.Completing;
        modulusChecked = false;
        // Current instruction is over
        entered++;
    }

    private Frame Restore(FrameState state)
    {
        // Code and stack may be of another memory
        Arguments? arguments = null;
        if(state.Arguments is { } current)
        {
            var values = new Argument[current.Values.Length];
            for(int i = 0; i < values.Length; i++)
            {
                var (source, slot) = current.Values[i];
                if(source is { } address)
                {
                    CheckAnchor(address.Block.Anchor);
                }
                CheckAnchor(slot.Block.Anchor);
                values[i] = new(source, slot);
            }
            arguments = new(current.Stack, values) { PushedSize = current.PushedSize };
        }
        return new() {
            Code = state.Code,
            CodeIndex = state.CodeIndex,
            Arguments = arguments,
            Returning = state.Returning,
            Repetition = Restore(state.Repetition)
        };
    }

    private static Repetition? Restore(RepetitionState? state)
    {
        if(state is null)
        {
            return null;
        }
        if(state.Index.Sign < 0 || state.Index > BigInteger.Abs(state.Count))
        {
            throw new ArgumentException("The repetition index must be between 0 and the count.", nameof(state));
        }
        return new(state.Target, state.Count, state.Operands.AsSpan().ToArray(), Restore(state.Outer), state.Index);
    }

    private void CheckAnchor(Anchor anchor)
    {
        if(anchor.Memory != Memory)
        {
            throw new ArgumentException("The state must refer to anchors of the fiber's memory.", nameof(anchor));
        }
    }

    readonly record struct Argument(PhysicalAddress? Source, PhysicalAddress Slot);
    sealed record Arguments(Anchor Stack, Argument[] Values)
    {
        public Typed<BigInteger> PushedSize;
    }

    sealed class Repetition(Symbol target, BigInteger count, LogicalAddress[] operands, Repetition? outer, BigInteger index = default)
    {
        readonly LogicalAddress[] current = new LogicalAddress[operands.Length];

        public Symbol Target => target;
        public BigInteger Count => count;
        public BigInteger Index => index;
        public Repetition? Outer => outer;
        public ReadOnlySpan<LogicalAddress> Original => operands;
        public ReadOnlySpan<LogicalAddress> Operands => current;

        public bool MoveNext()
        {
            if(index == BigInteger.Abs(count))
            {
                return false;
            }
            var offset = count.Sign * index++;
            for(int i = 0; i < operands.Length; i++)
            {
                current[i] = operands[i].Offset(offset);
            }
            return true;
        }
    }

    record struct Frame
    {
        public Anchor? Code;
        public Typed<BigInteger> CodeIndex;
        public Arguments? Arguments;
        public bool Returning;
        public Repetition? Repetition;
    }
}
