global using IntegerBlock = RelicEngine.Memory.Block<System.Numerics.BigInteger>;
global using ModularBlock = RelicEngine.Memory.Block<System.Numerics.BigInteger>;
global using FractionalBlock = RelicEngine.Memory.Block<RelicEngine.Fractional>;
global using SymbolicBlock = RelicEngine.Memory.Block<RelicEngine.Symbol>;

using System;
using System.Numerics;

namespace RelicEngine.Memory;

public abstract class Block(Anchor anchor)
{
    public Anchor Anchor => anchor;

    public BigInteger Extent { get; private set; }
    public BigInteger Length => BigInteger.Abs(Extent);

    public bool Resize(BigInteger extent)
    {
        if(!anchor.Memory.IntegerInBounds(extent))
        {
            return false;
        }
        Extent = extent;
        return true;
    }

    public bool ResizeBy(BigInteger relative)
    {
        return Resize(Extent + relative);
    }

    internal BigInteger GetPhysicalIndex(BigInteger index)
    {
        if(Extent.Sign >= 0)
        {
            return index;
        }
        // Negative extent moves the first index to the lowest element
        return Extent + index;
    }

    public static void Copy(Block source, BigInteger sourceIndex, Block destination, BigInteger destinationIndex, BigInteger count)
    {
        source.CopyTo(sourceIndex, destination, destinationIndex, count);
    }

    public static void Swap(Block a, BigInteger aIndex, Block b, BigInteger bIndex, BigInteger count)
    {
        a.SwapWith(aIndex, b, bIndex, count);
    }

    protected abstract void CopyTo(BigInteger sourceIndex, Block destination, BigInteger destinationIndex, BigInteger count);
    protected abstract void SwapWith(BigInteger index, Block other, BigInteger otherIndex, BigInteger count);

    public sealed override int GetHashCode() => base.GetHashCode();
}

public sealed class Block<TElement>(Anchor anchor) : Block(anchor) where TElement : struct, IEquatable<TElement>
{
    readonly PhysicalMemory<TElement> memory = new();

    public ref TElement this[BigInteger index] => ref memory[index];
    public TElement Read(BigInteger index) => memory.Read(index);
    public void Write(BigInteger index, TElement value) => memory.Write(index, value);

    protected override void CopyTo(BigInteger sourceIndex, Block destination, BigInteger destinationIndex, BigInteger count)
    {
        var target = (Block<TElement>)destination;
        for(BigInteger i = 0; i < count; i++)
        {
            target.Write(destinationIndex + i, Read(sourceIndex + i));
        }
    }

    protected override void SwapWith(BigInteger index, Block other, BigInteger otherIndex, BigInteger count)
    {
        var target = (Block<TElement>)other;
        for(BigInteger i = 0; i < count; i++)
        {
            var value = Read(index + i);
            Write(index + i, target.Read(otherIndex + i));
            target.Write(otherIndex + i, value);
        }
    }
}
