using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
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

    static readonly Signature invalid = new([], false);

    Signature? _overload;
    public Signature? Overload {
        get {
            var cached = _overload ??= (Signature.IsValid(this, out var matching) ? matching : invalid);
            return Object.ReferenceEquals(cached, invalid) ? null : cached;
        }
    }

    [MemberNotNullWhen(true, nameof(Overload))]
    public bool IsValid => Overload is not null;

    private Instruction(Instruction original)
    {
        OpCode = original.OpCode;
        Operands = original.Operands;
        Flags = original.Flags;
    }

    public bool Equals(Instruction? other)
    {
        return other is not null && OpCode == other.OpCode && Operands == other.Operands && Flags == other.Flags;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(OpCode, Operands, Flags);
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

    public static bool operator ==(OperandDefinitions a, OperandDefinitions b) => a.Equals(b);
    public static bool operator !=(OperandDefinitions a, OperandDefinitions b) => !a.Equals(b);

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

    public OperandSource(OperandSource anchor, IndexSum sum = default)
    {
        data = new OperandIndex(anchor, sum);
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

public readonly record struct OperandIndex(OperandSource Anchor, IndexSum Sum);

public readonly struct IndexSum : IReadOnlyList<IndexProduct>, IEquatable<IndexSum>
{
    readonly ImmutableList<IndexProduct>? _terms;
    ImmutableList<IndexProduct> terms => _terms ?? ImmutableList<IndexProduct>.Empty;

    public int Count => terms.Count;

    public IndexProduct this[int index] => terms[index];

    public IndexSum(IEnumerable<IndexProduct> terms)
    {
        _terms = ImmutableList.CreateRange(terms);
    }

    IndexSum(ImmutableList<IndexProduct> terms)
    {
        _terms = terms;
    }

    public IndexSum Concat(IndexSum other)
    {
        return new(terms.AddRange(other.terms));
    }

    public readonly bool Equals(IndexSum other)
    {
        return terms.SequenceEqual(other.terms);
    }

    public override readonly bool Equals([NotNullWhen(true)] object? obj)
    {
        return obj is IndexSum other && Equals(other);
    }

    public static bool operator ==(IndexSum a, IndexSum b) => a.Equals(b);
    public static bool operator !=(IndexSum a, IndexSum b) => !a.Equals(b);

    public override readonly int GetHashCode()
    {
        var hash = new HashCode();
        foreach(var term in terms)
        {
            hash.Add(term);
        }
        return hash.ToHashCode();
    }

    public ImmutableList<IndexProduct>.Enumerator GetEnumerator()
    {
        return terms.GetEnumerator();
    }

    IEnumerator<IndexProduct> IEnumerable<IndexProduct>.GetEnumerator()
    {
        IReadOnlyList<IndexProduct> list = terms;
        return list.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        IReadOnlyList<IndexProduct> list = terms;
        return list.GetEnumerator();
    }
}

public readonly struct IndexProduct : IReadOnlyList<OperandSource>, IEquatable<IndexProduct>
{
    readonly OperandSource[]? _factors;
    OperandSource[] factors => _factors ?? Array.Empty<OperandSource>();

    public int Count => factors.Length;

    public OperandSource this[int index] => factors[index];

    public IndexProduct(ReadOnlySpan<OperandSource> factors)
    {
        _factors = factors.ToArray();
    }

    public readonly bool Equals(IndexProduct other)
    {
        return factors.AsSpan().SequenceEqual(other.factors.AsSpan());
    }

    public override readonly bool Equals([NotNullWhen(true)] object? obj)
    {
        return obj is IndexProduct other && Equals(other);
    }

    public static bool operator ==(IndexProduct a, IndexProduct b) => a.Equals(b);
    public static bool operator !=(IndexProduct a, IndexProduct b) => !a.Equals(b);

    public override readonly int GetHashCode()
    {
        var hash = new HashCode();
        foreach(var factor in factors)
        {
            hash.Add(factor);
        }
        return hash.ToHashCode();
    }

    public ArraySegment<OperandSource>.Enumerator GetEnumerator()
    {
        return new ArraySegment<OperandSource>(factors).GetEnumerator();
    }

    IEnumerator<OperandSource> IEnumerable<OperandSource>.GetEnumerator()
    {
        IReadOnlyList<OperandSource> list = factors;
        return list.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        IReadOnlyList<OperandSource> list = factors;
        return list.GetEnumerator();
    }
}
