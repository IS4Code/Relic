using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RelicEngine;

public struct Typed<T> : IEquatable<Typed<T>>
{
    internal const int Length = (int)PrimitiveType.Symbolic + 1;

    Elements _elements;
    [UnscopedRef] Span<T> elements => _elements;

    [UnscopedRef]
    public ref T this[PrimitiveType type] => ref _elements[(int)type];

    [UnscopedRef] public ref T Integer => ref this[PrimitiveType.Integer];
    [UnscopedRef] public ref T Modular => ref this[PrimitiveType.Modular];
    [UnscopedRef] public ref T Fractional => ref this[PrimitiveType.Fractional];
    [UnscopedRef] public ref T Symbolic => ref this[PrimitiveType.Symbolic];

    internal Typed(T integer, T modular, T fractional, T symbolic)
    {
        ((ReadOnlySpan<T>)[integer, modular, fractional, symbolic]).CopyTo(elements);
    }

    public static Typed<T> One(PrimitiveType type, T value)
    {
        var typed = new Typed<T>();
        typed[type] = value;
        return typed;
    }

    public void SetAll(T value)
    {
        elements.Fill(value);
    }

    public bool Equals(Typed<T> other) => elements.SequenceEqual(other.elements);
    public override bool Equals([NotNullWhen(true)] object? obj) => obj is Typed<T> other && Equals(other);

    public override int GetHashCode()
    {
        var hashCode = new HashCode();
        foreach(var value in _elements)
        {
            hashCode.Add(value);
        }
        return hashCode.ToHashCode();
    }

    public static bool operator ==(Typed<T> a, Typed<T> b) => a.Equals(b);
    public static bool operator !=(Typed<T> a, Typed<T> b) => !a.Equals(b);

    [InlineArray(Length)]
    internal struct Elements
    {
        T element;
    }

    [UnscopedRef]
    public Enumerator GetEnumerator() => new(elements);

    [StructLayout(LayoutKind.Auto)]
    public ref struct Enumerator
    {
        readonly ReadOnlySpan<T> elements;
        int index;

        internal Enumerator(ReadOnlySpan<T> elements)
        {
            this.elements = elements;
            index = -1;
        }

        public bool MoveNext() => ++index < Length;
        public readonly KeyValuePair<PrimitiveType, T> Current => new((PrimitiveType)index, elements[index]);
    }
}
