using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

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

    public bool Returning {
        get => (Flags & InstructionFlags.Returning) != 0;
        init => Flags = value ? (Flags | InstructionFlags.Returning) : (Flags & ~InstructionFlags.Returning);
    }
}

[Flags]
public enum InstructionFlags
{
    None,
    Conditional = 1,
    Reflexive = 2,
    Returning = 4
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

[StructLayout(LayoutKind.Auto)]
public readonly record struct OperandDefinition(OperandType Type, OperandSource Source);

[StructLayout(LayoutKind.Auto)]
public readonly record struct OperandType(PrimitiveType PrimitiveType, BigInteger Size = default)
{
    public static implicit operator OperandType(PrimitiveType type) => new(type);
    public static implicit operator PrimitiveType(OperandType type) => type.PrimitiveType;
}

public sealed record OperandSource
{
    public static readonly OperandSource SingleImmediate = new(1);

    readonly OperandIndex? data;
    readonly int count;

    public OperandSource(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        this.count = count;
    }

    public OperandSource(OperandSource anchor, OperandSource? offset = null, OperandSource? row = null, OperandSource? stride = null)
    {
        data = new OperandIndex(anchor, offset, row, stride);
    }

    public bool TryGetImmediate(out int count)
    {
        count = this.count;
        return data == null;
    }

    public bool TryGetIndex(out OperandIndex index)
    {
        index = data.GetValueOrDefault();
        return data != null;
    }
}

public readonly record struct OperandIndex(OperandSource Anchor, OperandSource? Offset, OperandSource? Row, OperandSource? Stride);
