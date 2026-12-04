using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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

    const int length = (int)PrimitiveType.Symbolic + 1;

    [InlineArray(length)]
    internal struct Elements
    {
        T element;
    }

    [UnscopedRef]
    public Enumerator GetEnumerator() => new(ref elements);

    [StructLayout(LayoutKind.Auto)]
    public ref struct Enumerator
    {
        readonly ref Elements elements;
        int index;

        internal Enumerator(ref Elements elements)
        {
            this.elements = ref elements;
            index = -1;
        }

        public bool MoveNext() => !Unsafe.IsNullRef(ref elements) && ++index < length;
        public KeyValuePair<PrimitiveType, T> Current => (Unsafe.IsNullRef(ref elements) || index < 0 || index >= length)
            ? throw new InvalidOperationException("The enumerator does not point to an element.")
            : new((PrimitiveType)index, elements[index]);
    }
}
