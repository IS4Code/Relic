using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

public class Fiber(Anchor entryPoint) : Executor(entryPoint.Memory)
{
    // TODO Limit size
    readonly List<Frame> callStack = new();
    Frame frame;
    // Count of entered functions
    long entered;

    readonly List<LogicalAddress> operandsBuffer = new(4);
    public void Run()
    {
        if(frame.Code is null)
        {
            // First execution - start at entry point
            Enter(entryPoint, null);
        }
        while(frame.Code is { } current)
        {
            if(frame.Repetition is not null)
            {
                // Returned from a repeated call
                Resume();
                continue;
            }
            if(Memory.Read<Symbol>(new(current, PrimitiveType.Symbolic, frame.CodeIndex.Symbolic++)) is not { } instructionSymbol)
            {
                // TODO Singularity
                return;
            }
            if(instructionSymbol.Value is not Instruction instruction)
            {
                // Unrecognized
                continue;
            }

            operandsBuffer.Clear();
            var operandDefinitions = instruction.Operands;
            int operandsStart = instruction.Conditional ? 1 : 0;
            if(instruction.Overload is not { } info)
            {
                // Invalid - skip all operands
                SkipOperands(instruction, 0, null);
                continue;
            }
            if(instruction.Conditional)
            {
                var conditionAddress = ReadOperand(operandDefinitions[0]);
                if(Memory.Read<BigInteger>(conditionAddress) is not { } condition || condition.IsEven)
                {
                    // Disabled - skip remaining operands
                    SkipOperands(instruction, 1, info);
                    continue;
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
            Execute(instruction.OpCode, CollectionsMarshal.AsSpan(operandsBuffer));
            if(entered == before)
            {
                // Still the same function
                Resume();
            }
        }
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
        // Ignore returning frames (from tail call)
        if(frame is not ({ Code: null } or { Returning: true, Arguments: null, Repetition: null }))
        {
            callStack.Add(frame);
        }
        Enter(target, PushArguments(target, arguments));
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

    private void ResizeStack(Arguments arguments, PrimitiveType type, BigInteger size)
    {
        if(size.IsZero)
        {
            return;
        }
        var stack = arguments.Stack;
        // Stack top is in the extent's direction
        var sign = stack[type].Extent.Sign > 0 ? 1 : -1;
        if(Memory.ResizeBy(new(stack, type, sign * size)))
        {
            arguments.PushedSize[type] += size;
        }
    }

    private void Enter(Anchor target, Arguments? arguments)
    {
        frame = new() { Code = target, Arguments = arguments };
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

    private Arguments? PushArguments(Anchor target, ReadOnlySpan<LogicalAddress> values)
    {
        if(values.IsEmpty)
        {
            return null;
        }
        // Resolve before changing the memory
        var sources = new PhysicalAddress?[values.Length];
        Typed<BigInteger> counts = default;
        for(int i = 0; i < values.Length; i++)
        {
            sources[i] = Memory.Resolve(values[i]);
            counts[values[i].PrimitiveType]++;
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
            if(pushed[type].IsZero || Memory.Resolve(new LogicalAddress(stack, type, index)) is not { } slot)
            {
                continue;
            }
            if(sources[i] is { } source)
            {
                source.CopyTo(slot);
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
            // Same as pop
            ResizeStack(current, type, -count);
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
                product *= ReadInteger(factor, ref invalid) ?? BigInteger.Zero;
            }
            index += product;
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

    readonly record struct Argument(PhysicalAddress? Source, PhysicalAddress Slot);
    sealed record Arguments(Anchor Stack, Argument[] Values)
    {
        public Typed<BigInteger> PushedSize;
    }

    sealed class Repetition(Symbol target, BigInteger count, LogicalAddress[] operands, Repetition? outer)
    {
        readonly LogicalAddress[] current = new LogicalAddress[operands.Length];
        BigInteger index;

        public Symbol Target => target;
        public Repetition? Outer => outer;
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
                current[i] = operands[i] with { Index = operands[i].Index + offset };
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
