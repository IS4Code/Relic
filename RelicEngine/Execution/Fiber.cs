using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

public class Fiber(Anchor entryPoint) : Executor(entryPoint.Memory)
{
    // TODO Limit size
    readonly List<TypedAddress> callStack = new();

    readonly List<LogicalAddress> operandsBuffer = new(4);

    Anchor? code;
    Typed<BigInteger> codeIndex;

    public void Run()
    {
        if(code is null)
        {
            // First execution - start at entry point
            Enter(entryPoint);
        }
        while(code is { } current)
        {
            if(Memory.Read<Symbol>(new(current, PrimitiveType.Symbolic, codeIndex.Symbolic++)) is not { } instructionSymbol)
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

            Execute(instruction.OpCode, CollectionsMarshal.AsSpan(operandsBuffer));
        }
    }

    protected override void Call(Anchor target)
    {
        if(code is { } current)
        {
            callStack.Add(new(current, codeIndex));
        }
        Enter(target);
    }

    protected override void Jump(Anchor target)
    {
        Enter(target);
    }

    protected override void SystemCall(Symbol target, Span<LogicalAddress> arguments)
    {
        if(
            target.Value is Action<Anchor> action &&
            arguments.Length > 0 &&
            arguments[0].PrimitiveType == PrimitiveType.Symbolic &&
            Memory.Read<Symbol>(arguments[0])?.Value is Anchor anchor
        )
        {
            action(anchor);
        }
    }

    private void Enter(Anchor target)
    {
        code = target;
        codeIndex = default;
    }

    protected override void Return()
    {
        if(callStack.Count == 0)
        {
            // Finished, restart at entry point
            code = null;
            return;
        }
        (code, codeIndex) = callStack[^1];
        callStack.RemoveAt(callStack.Count - 1);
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
        if(definition.Source.Data is not { } data)
        {
            // Immediate - address comes from constant block
            return new(code, type, codeIndex[type]++);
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
        if(definition.Source.Data is not { } data)
        {
            // Immediate - advance index
            codeIndex[type]++;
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
}
