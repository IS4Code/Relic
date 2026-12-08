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
            if(!OpCodeInfo.IsValid(instruction, out var info))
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
                var address = info[OpCodeInfo.GetOperandIndex(instruction, i - operandsStart)].OverrideType is { } overridden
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
            Execute(instruction.OpCode, CollectionsMarshal.AsSpan(operandsBuffer));
            if(frame.Returning)
            {
                // Still the same function (an anchor call enters a new frame)
                Return();
            }
        }
    }

    protected override void Call(Anchor target, ReadOnlySpan<LogicalAddress> arguments)
    {
        // Ignore returning frames (from tail call)
        if(frame is not ({ Code: null } or { Returning: true, Arguments: null }))
        {
            callStack.Add(frame);
        }
        Enter(target, PushArguments(target, arguments));
    }

    private void Enter(Anchor target, Arguments? arguments)
    {
        frame = new() { Code = target, Arguments = arguments };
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
        while(frame.Returning);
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
        Typed<BigInteger> pushed = default;
        foreach(var (type, count) in counts)
        {
            if(count.IsZero)
            {
                continue;
            }
            // Grow at the end
            var sign = stack[type].Extent.Sign < 0 ? -1 : 1;
            if(Memory.ResizeBy(new(stack, type, sign * count)))
            {
                pushed[type] = count;
            }
        }

        var slots = new List<Argument>(values.Length);
        Typed<BigInteger> positions = default;
        for(int i = 0; i < values.Length; i++)
        {
            var type = values[i].PrimitiveType;
            if(pushed[type].IsZero || Memory.Resolve(new LogicalAddress(target, type, -1 - positions[type]++)) is not { } slot)
            {
                continue;
            }
            if(sources[i] is { } source)
            {
                source.CopyTo(slot);
            }
            slots.Add(new(sources[i], slot));
        }
        return new(stack, pushed, slots.ToArray());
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
        var stack = current.Stack;
        foreach(var (type, count) in current.PushedSize)
        {
            var block = stack[type];
            var shrink = BigInteger.Min(count, block.Length);
            if(!shrink.IsZero)
            {
                Memory.ResizeBy(new(stack, type, block.Extent.Sign < 0 ? shrink : -shrink));
            }
        }
    }

    private void SkipOperands(Instruction instruction, int start, OpCodeInfo? info)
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
            int operandIndex = OpCodeInfo.GetOperandIndex(instruction, i - operandsStart);
            var overridden = info is not null ? info[operandIndex].OverrideType : OpCodeInfo.GetOverrideType(instruction.OpCode, operandIndex);
            SkipOperand(overridden is { } type ? definition with { Type = type } : definition);
        }
    }

    private BigInteger? ReadInteger(OperandSource? source, ref bool invalid)
    {
        if(source is null)
        {
            return null;
        }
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
            var index = frame.CodeIndex[type];
            frame.CodeIndex[type] += count;
            return new(frame.Code, type, index);
        }
        if(!definition.Source.TryGetIndex(out var data))
        {
            return LogicalAddress.Null with { Type = type };
        }

        // Read all operands fully first
        var anchorSymbol = Memory.Read<Symbol>(ReadOperand(new(PrimitiveType.Symbolic, data.Anchor)));

        bool invalid = false;
        var offset = ReadInteger(data.Offset, ref invalid) ?? BigInteger.Zero;
        var row = ReadInteger(data.Row, ref invalid) ?? BigInteger.Zero;
        var stride = ReadInteger(data.Stride, ref invalid) ?? BigInteger.One;

        if(invalid || anchorSymbol?.Value is not Anchor anchor)
        {
            return LogicalAddress.Null with { Type = type };
        }

        return new(anchor, type, offset + row * stride);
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

        if(data.Offset is { } offsetSource)
        {
            SkipOperand(new(PrimitiveType.Integer, offsetSource));
        }

        if(data.Row is { } rowSource)
        {
            SkipOperand(new(PrimitiveType.Integer, rowSource));
        }

        if(data.Stride is { } strideSource)
        {
            SkipOperand(new(PrimitiveType.Integer, strideSource));
        }
    }

    readonly record struct Argument(PhysicalAddress? Source, PhysicalAddress Slot);
    sealed record Arguments(Anchor Stack, Typed<BigInteger> PushedSize, Argument[] Values);

    record struct Frame
    {
        public Anchor? Code;
        public Typed<BigInteger> CodeIndex;
        public Arguments? Arguments;
        public bool Returning;
    }
}
