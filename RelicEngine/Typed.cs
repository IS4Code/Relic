using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace RelicEngine;

public struct Typed<T>
{
    Elements elements;

    [UnscopedRef]
    public ref T this[PrimitiveType type] => ref elements[(int)type];

    [UnscopedRef] public ref T Integer => ref this[PrimitiveType.Integer];
    [UnscopedRef] public ref T Modular => ref this[PrimitiveType.Modular];
    [UnscopedRef] public ref T Fractional => ref this[PrimitiveType.Fractional];
    [UnscopedRef] public ref T Symbolic => ref this[PrimitiveType.Symbolic];

    public void Set(T value)
    {
        ((Span<T>)elements).Fill(value);
    }

    [InlineArray((int)PrimitiveType.Symbolic + 1)]
    struct Elements
    {
        T element;
    }
}
