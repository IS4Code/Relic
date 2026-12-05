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

    public static void Copy(Block source, BigInteger sourceIndex, Block destination, BigInteger destinationIndex, BigInteger count)
    {
        source.CopyTo(sourceIndex, destination, destinationIndex, count);
    }

    protected abstract void CopyTo(BigInteger sourceIndex, Block destination, BigInteger destinationIndex, BigInteger count);

    public sealed override int GetHashCode() => base.GetHashCode();
}

public sealed class Block<TElement>(Anchor anchor) : Block(anchor) where TElement : struct, IEquatable<TElement>
{
    readonly PhysicalMemory<TElement> memory = new();

    public ref TElement this[BigInteger index] => ref memory[AdjustIndex(index)];
    public TElement Read(BigInteger index) => memory.Read(AdjustIndex(index));
    public void Write(BigInteger index, TElement value) => memory.Write(AdjustIndex(index), value);

    protected override void CopyTo(BigInteger sourceIndex, Block destination, BigInteger destinationIndex, BigInteger count)
    {
        var target = (Block<TElement>)destination;
        for(BigInteger i = 0; i < count; i++)
        {
            target.Write(destinationIndex + i, Read(sourceIndex + i));
        }
    }

    private BigInteger AdjustIndex(BigInteger index)
    {
        if(Extent.Sign >= 0)
        {
            return index;
        }
        // Negative extent moves the first index to the lowest element
        return Extent + index;
    }
}

/*
public abstract class Block<TElement, TBlock>(Anchor anchor) : Block<TElement>(anchor) where TElement : struct, IEquatable<TElement> where TBlock : Block<TElement>
{
    public void Copy(BigInteger index, PhysicalAddress<TBlock> source)
    {
        this[index] = Read(source);
    }
}

public sealed class IntegerBlock(Anchor anchor) : Block<BigInteger>(anchor)
{
    private void Set(BigInteger index, BigInteger value)
    {
        if(Anchor.Memory.IntegerInBounds(value))
        {
            this[index] = value;
        }
    }

    public void SetAdd(BigInteger index, PhysicalAddress<IntegerBlock> a, PhysicalAddress<IntegerBlock> b)
    {
        Set(index, Read(a) + Read(b));
    }

    public void SetSubtract(BigInteger index, PhysicalAddress<IntegerBlock> a, PhysicalAddress<IntegerBlock> b)
    {
        Set(index, Read(a) - Read(b));
    }

    public void SetMultiply(BigInteger index, PhysicalAddress<IntegerBlock> a, PhysicalAddress<IntegerBlock> b)
    {
        Set(index, Read(a) * Read(b));
    }

    public void SetDivide(BigInteger index, PhysicalAddress<IntegerBlock> a, PhysicalAddress<IntegerBlock> b)
    {
        var bValue = Read(b);
        if(bValue.IsZero)
        {
            return;
        }
        Set(index, Read(a) / bValue);
    }

    public void SetModulo(BigInteger index, PhysicalAddress<IntegerBlock> a, PhysicalAddress<IntegerBlock> b)
    {
        var bValue = Read(b);
        if(bValue.IsZero)
        {
            return;
        }
        Set(index, Read(a) % bValue);
    }

    public void Increment(BigInteger index)
    {
        var value = this[index];
        Set(index, ++value);
    }

    public void Decrement(BigInteger index)
    {
        var value = this[index];
        Set(index, --value);
    }
}

public sealed class ModularBlock(Anchor anchor) : Block<BigInteger>(anchor)
{
    private void Set(BigInteger index, BigInteger value)
    {
        var modulus = Anchor.Memory.CommonModulus;
        value %= modulus;
        if(value.Sign < 0)
        {
            value += modulus;
        }
        this[index] = value;
    }

    public void SetAdd(BigInteger index, PhysicalAddress<ModularBlock> a, PhysicalAddress<ModularBlock> b)
    {
        Set(index, Read(a) + Read(b));
    }

    public void SetSubtract(BigInteger index, PhysicalAddress<ModularBlock> a, PhysicalAddress<ModularBlock> b)
    {
        Set(index, Read(a) - Read(b));
    }

    public void Increment(BigInteger index)
    {
        var value = this[index];
        Set(index, ++value);
    }

    public void Decrement(BigInteger index)
    {
        var value = this[index];
        Set(index, --value);
    }

    public void SetEquals<TBlock, TElement>(BigInteger index, PhysicalAddress<TBlock> a, PhysicalAddress<TBlock> b) where TBlock : Block<TElement> where TElement : struct, IEquatable<TElement>
    {
        var equals = a.Block[a.Index].Equals(b.Block[b.Index]);
        this[index] = equals ? BigInteger.One : BigInteger.Zero;
    }

    public void SetNotEquals<TBlock, TElement>(BigInteger index, PhysicalAddress<TBlock> a, PhysicalAddress<TBlock> b) where TBlock : Block<TElement> where TElement : struct, IEquatable<TElement>
    {
        var equals = a.Block[a.Index].Equals(b.Block[b.Index]);
        this[index] = equals ? BigInteger.Zero : BigInteger.One;
    }

    public void SetCongruent(BigInteger index, PhysicalAddress<ModularBlock> a, PhysicalAddress<ModularBlock> b, BigInteger modulus)
    {
        var equals = ((a.Block[a.Index] - b.Block[b.Index]) % modulus).IsZero;
        this[index] = equals ? BigInteger.One : BigInteger.Zero;
    }

    public void SetNotCongruent(BigInteger index, PhysicalAddress<ModularBlock> a, PhysicalAddress<ModularBlock> b, BigInteger modulus)
    {
        var equals = ((a.Block[a.Index] - b.Block[b.Index]) % modulus).IsZero;
        this[index] = equals ? BigInteger.Zero : BigInteger.One;
    }
}

public sealed class FractionalBlock(Anchor anchor) : Block<Fractional>(anchor)
{
}

public sealed class SymbolicBlock(Anchor anchor) : Block<Symbol>(anchor)
{
}
*/
