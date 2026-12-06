using System;
using System.Numerics;
using System.Runtime.InteropServices;
using RelicEngine.Execution;

namespace RelicEngine.Memory;

[StructLayout(LayoutKind.Auto)]
public readonly record struct LogicalAddress(Anchor? Anchor, OperandType Type, BigInteger Index)
{
    public static readonly LogicalAddress Null = default;

    public PrimitiveType PrimitiveType => Type.PrimitiveType;

    public bool IsNull => Anchor is null;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct TypedAddress(Anchor? Anchor, Typed<BigInteger> Index)
{
    public bool IsNull => Anchor is null;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PhysicalAddress<TElement>(Block<TElement> Block, BigInteger Index) where TElement : struct, IEquatable<TElement>
{
    public TElement Value {
        get => Block.Read(Index);
        set => Block.Write(Index, value);
    }

    public ref TElement Address() => ref Block[Index];
}
