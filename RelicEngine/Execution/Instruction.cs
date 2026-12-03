using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;

namespace RelicEngine.Execution;

public sealed record Instruction(
    OpCode OpCode,
    OperandDefinitions Operands,
    InstructionFlags Flags = 0
)
{
    public bool Conditional {
        get => (Flags & InstructionFlags.Conditional) != 0;
        init => Flags = value ? (Flags | InstructionFlags.Conditional) : (Flags & ~InstructionFlags.Conditional);
    }

    public bool Reflexive {
        get => (Flags & InstructionFlags.Reflexive) != 0;
        init => Flags = value ? (Flags | InstructionFlags.Reflexive) : (Flags & ~InstructionFlags.Reflexive);
    }
}

[Flags]
public enum InstructionFlags
{
    None,
    Conditional = 1,
    Reflexive = 2
}

public readonly struct OperandDefinitions : IReadOnlyList<OperandDefinition>, IEquatable<OperandDefinitions>
{
    readonly OperandDefinition[]? _elements;
    OperandDefinition[] elements => _elements ?? Array.Empty<OperandDefinition>();

    public int Count => elements.Length;

    public OperandDefinition this[int index] => elements[index];

    public OperandDefinitions(ReadOnlySpan<OperandDefinition> elements)
    {
        _elements = elements.ToArray();
    }

    public readonly bool Equals(OperandDefinitions other)
    {
        return elements.AsSpan().SequenceEqual(other.elements.AsSpan());
    }

    public override readonly bool Equals([NotNullWhen(true)] object? obj)
    {
        return obj is OperandDefinitions other && Equals(other);
    }

    public override readonly int GetHashCode()
    {
        var hash = new HashCode();
        foreach(var operand in elements)
        {
            hash.Add(operand);
        }
        return hash.ToHashCode();
    }

    public IEnumerator<OperandDefinition> GetEnumerator()
    {
        return ((IReadOnlyList<OperandDefinition>)elements).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return elements.GetEnumerator();
    }
}

public readonly record struct OperandDefinition(PrimitiveType Type, OperandSource Source, BigInteger Size = default);

public sealed record OperandSource(OperandIndex? Data)
{
    public static readonly OperandSource Immediate = new(default(OperandIndex?));

    public OperandSource(OperandSource anchor, OperandSource? offset = null, OperandSource? row = null, OperandSource? stride = null) : this(new OperandIndex(anchor, offset, row, stride))
    {

    }
}

public readonly record struct OperandIndex(OperandSource Anchor, OperandSource? Offset, OperandSource? Row, OperandSource? Stride);
