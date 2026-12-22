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

    internal abstract PhysicalMemory Memory { get; }

    BigInteger _extent;
    public BigInteger Extent => Source?.Extent ?? _extent;
    public BigInteger Length => BigInteger.Abs(Extent);

    public bool Resize(BigInteger extent)
    {
        _extent = extent;
        return true;
    }

    public bool ResizeBy(BigInteger relative)
    {
        return Resize(Extent + relative);
    }

    public PageSource? Source => GetSource();

    internal void Bind(PageSource? source)
    {
        if(source is null)
        {
            Detach();
        }
        else
        {
            source.BindTo(this);
        }
        _extent = BigInteger.Zero;
    }

    protected abstract PageSource? GetSource();
    protected abstract void Detach();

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
    readonly PhysicalMemory<TElement> memory = new(anchor);
    internal override PhysicalMemory Memory => memory;

    public TElement Read(BigInteger index) => memory.Read(index);
    public void Write(BigInteger index, TElement value) => memory.Write(index, value);

    public ReadOnlyMemory<TElement> GetMemory(BigInteger index, BigInteger count)
    {
        // Up to the page end
        var length = RunLength(count, memory.GetPageRemainder(index), Int32.MaxValue);
        memory.Sync(index, length);
        return memory.GetMemory(index, length);
    }

    internal void Attach(PageSource<TElement> source)
    {
        memory.Attach(source);
    }

    protected override PageSource? GetSource() => memory.Source;

    protected override void Detach()
    {
        memory.Attach(null);
    }

    protected override void CopyTo(BigInteger sourceIndex, Block destination, BigInteger destinationIndex, BigInteger count)
    {
        var target = (Block<TElement>)destination;
        bool backward = target == this && destinationIndex > sourceIndex && destinationIndex - sourceIndex < count;
        while(count.Sign > 0)
        {
            int length;
            if(backward)
            {
                // Runs ending at the last element
                var last = count - 1;
                length = RunLength(count, memory.GetPageOffset(sourceIndex + last) + 1, target.memory.GetPageOffset(destinationIndex + last) + 1);
                CopyRun(sourceIndex + count - length, target, destinationIndex + count - length, length);
            }
            else
            {
                length = RunLength(count, memory.GetPageRemainder(sourceIndex), target.memory.GetPageRemainder(destinationIndex));
                CopyRun(sourceIndex, target, destinationIndex, length);
                sourceIndex += length;
                destinationIndex += length;
            }
            count -= length;
        }
    }

    private void CopyRun(BigInteger sourceIndex, Block<TElement> target, BigInteger destinationIndex, int length)
    {
        memory.Sync(sourceIndex, length);
        var source = memory.GetSpan(sourceIndex, length, false);
        if(source.IsEmpty)
        {
            // Missing page - set defaults
            target.memory.GetSpan(destinationIndex, length, false).Clear();
        }
        else
        {
            source.CopyTo(target.memory.GetSpan(destinationIndex, length, true));
        }
        target.memory.Flush(destinationIndex, length);
    }

    protected override void SwapWith(BigInteger index, Block other, BigInteger otherIndex, BigInteger count)
    {
        var target = (Block<TElement>)other;
        while(count.Sign > 0)
        {
            var length = RunLength(count, memory.GetPageRemainder(index), target.memory.GetPageRemainder(otherIndex));
            memory.Sync(index, length);
            target.memory.Sync(otherIndex, length);
            var first = memory.GetSpan(index, length, false);
            var second = target.memory.GetSpan(otherIndex, length, false);
            if(!first.IsEmpty || !second.IsEmpty)
            {
                if(first.IsEmpty)
                {
                    first = memory.GetSpan(index, length, true);
                }
                if(second.IsEmpty)
                {
                    second = target.memory.GetSpan(otherIndex, length, true);
                }
                for(int i = 0; i < length; i++)
                {
                    (first[i], second[i]) = (second[i], first[i]);
                }
                memory.Flush(index, length);
                target.memory.Flush(otherIndex, length);
            }
            index += length;
            otherIndex += length;
            count -= length;
        }
    }

    private static int RunLength(BigInteger count, int first, int second)
    {
        return (int)BigInteger.Min(count, Math.Min(first, second));
    }
}
