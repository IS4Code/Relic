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

    public LogicalAddress Offset(BigInteger offset)
    {
        try
        {
            return this with { Index = Index + offset };
        }
        catch(OverflowException)
        {
            return Null with { Type = Type };
        }
    }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PhysicalAddress(Block Block, BigInteger Index)
{
    public void CopyTo(PhysicalAddress destination)
    {
        Block.Copy(Block, Index, destination.Block, destination.Index, 1);
    }

    public void SwapWith(PhysicalAddress other)
    {
        Block.Swap(Block, Index, other.Block, other.Index, 1);
    }
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct PhysicalAddress<TElement>(Block<TElement> Block, BigInteger Index) where TElement : struct, IEquatable<TElement>
{
    public TElement Value {
        get => Block.Read(Index);
        set => Block.Write(Index, value);
    }

    public static implicit operator PhysicalAddress(PhysicalAddress<TElement> address) => new(address.Block, address.Index);
}
