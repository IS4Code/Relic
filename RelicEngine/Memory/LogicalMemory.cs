using System;
using System.Numerics;

namespace RelicEngine.Memory;

public class LogicalMemory
{
    readonly Anchor origin;

    // TODO Fibers
    Typed<BigInteger> size;

    public LogicalMemory()
    {
        origin = new Anchor(this);
    }

    public BigInteger CommonModulus { get; private set; } = 1;

    internal void RegisterModulus(BigInteger mod)
    {
        CommonModulus = CommonModulus / BigInteger.GreatestCommonDivisor(CommonModulus, mod) * mod;
    }

    public bool IntegerInBounds(BigInteger value)
    {
        // TODO Custom bounds
        return true;
    }

    public void Clear()
    {
        origin.Left = origin.Right = origin;
        origin.Clear();
    }

    public Anchor AddAnchor()
    {
        return AddAnchor(origin.Left);
    }

    public Anchor AddAnchor(Anchor previous)
    {
        var next = previous.Right;
        var anchor = new Anchor(this) {
            Left = previous,
            Right = next
        };
        previous.Right = anchor;
        next.Left = anchor;
        return anchor;
    }

    public bool Resize(LogicalAddress logicalAddress)
    {
        if(logicalAddress.Anchor is not { } anchor)
        {
            return false;
        }
        var block = anchor.GetBlock<Block>(logicalAddress);
        var oldExtent = block.Extent;
        var oldLength = block.Length;
        return block.Resize(logicalAddress.Index) && ResizeMemory(logicalAddress, block, oldLength, oldExtent);
    }

    public bool ResizeBy(LogicalAddress logicalAddress)
    {
        if(logicalAddress.Anchor is not { } anchor)
        {
            return false;
        }
        var block = anchor.GetBlock<Block>(logicalAddress);
        var oldExtent = block.Extent;
        var oldLength = block.Length;
        return block.ResizeBy(logicalAddress.Index) && ResizeMemory(logicalAddress, block, oldLength, oldExtent);
    }

    private bool ResizeMemory(LogicalAddress logicalAddress, Block block, BigInteger oldLength, BigInteger oldExtent)
    {
        ref BigInteger size = ref this.size[logicalAddress.Type];
        var newSize = size + (block.Length - oldLength);
        if(!IntegerInBounds(newSize))
        {
            block.Resize(oldExtent);
            return false;
        }
        size = newSize;
        return true;
    }

    public TValue? Read<TValue>(LogicalAddress logicalAddress) where TValue : struct, IEquatable<TValue>
    {
        return Resolve<TValue>(logicalAddress)?.Value;
    }

    public PhysicalAddress<TValue>? Resolve<TValue>(LogicalAddress logicalAddress) where TValue : struct, IEquatable<TValue>
    {
        var (anchor, type, index) = logicalAddress;

        var size = this.size[type];
        if(size.IsZero || anchor is null)
        {
            // Indexing fails
            return null;
        }

        // Sanitize
        index %= size;

        var next = anchor;
        do
        {
            if(index.Sign >= 0)
            {
                var block = next.GetBlock<Block<TValue>>(logicalAddress);
                var length = block.Length;
                if(index < length)
                {
                    return new(block, index);
                }
                index -= length;
                next = next.Right;
            }
            else
            {
                next = next.Left;
                var block = next.GetBlock<Block<TValue>>(logicalAddress);
                index += block.Length;
                if(index >= 0)
                {
                    return new(block, index);
                }
            }
        }
        while(next != anchor);

        // Not found within memory
        return null;
    }
}
