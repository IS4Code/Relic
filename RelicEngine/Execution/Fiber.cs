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

    public void RunFunction()
    {
        if(callStack.Count == 0)
        {
            // First execution - start at entry point
            callStack.Add(new(entryPoint, default));
        }
        var top = callStack[^1];
        var index = top.Index;
        try
        {
            while(true)
            {
                if(Memory.Read<Symbol>(new(top.Anchor, PrimitiveType.Symbolic, index.Symbolic++)) is not { } instructionSymbol)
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
                int operandsStart;
                if(instruction.Conditional)
                {
                    if(
                        Memory.Read<BigInteger>(ReadOperand(operandDefinitions[0])) is not { } condition ||
                        condition.IsEven
                    )
                    {
                        // Disabled - skip remaining operands
                        for(int i = 1; i < operandDefinitions.Count; i++)
                        {
                            SkipOperand(operandDefinitions[i]);
                        }
                        continue;
                    }
                    operandsStart = 1;
                }
                else
                {
                    operandsStart = 0;
                }

                for(int i = operandsStart; i < operandDefinitions.Count; i++)
                {
                    var address = ReadOperand(operandDefinitions[i]);
                    operandsBuffer.Add(address);
                    if(i == operandsStart && instruction.Reflexive)
                    {
                        // Duplicate first operand
                        operandsBuffer.Add(address);
                    }
                }

                // Execute the instruction
                Execute(instruction.OpCode, CollectionsMarshal.AsSpan(operandsBuffer));
            }
        }
        finally
        {
            callStack[^1] = top with { Index = index };
        }

        BigInteger? ReadInteger(OperandSource? source, ref bool invalid)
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

        LogicalAddress ReadOperand(OperandDefinition definition)
        {
            var type = definition.Type;
            if(definition.Source.Data is not { } data)
            {
                // Immediate - address comes from constant block
                return new(top.Anchor, type, index[type]++);
            }

            // Read all operands fully first
            var anchorSymbol = Memory.Read<Symbol>(ReadOperand(new(PrimitiveType.Symbolic, data.Anchor)));

            bool invalid = false;
            var offset = ReadInteger(data.Offset, ref invalid) ?? BigInteger.Zero;
            var row = ReadInteger(data.Row, ref invalid) ?? BigInteger.Zero;
            var stride = ReadInteger(data.Stride, ref invalid) ?? BigInteger.One;

            if(invalid || anchorSymbol?.Value is not Anchor anchor)
            {
                return LogicalAddress.Null;
            }

            return new(anchor, type, offset + row * stride);
        }

        void SkipOperand(OperandDefinition definition)
        {
            var type = definition.Type;
            if(definition.Source.Data is not { } data)
            {
                // Immediate - advance index
                index[type]++;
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
}
