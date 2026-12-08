using System;
using System.ComponentModel;
using System.Numerics;

namespace RelicEngine.Memory;

public class LogicalMemory
{
    readonly Anchor origin;

    // TODO Fibers
    Typed<BigInteger> size;

    public Typed<BigInteger> Size => size;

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
        if(logicalAddress.Anchor is not { } anchor || anchor.Memory != this)
        {
            return false;
        }
        var block = anchor.GetBlock(logicalAddress);
        var oldExtent = block.Extent;
        var oldLength = block.Length;
        return block.Resize(logicalAddress.Index) && ResizeMemory(logicalAddress, block, oldLength, oldExtent);
    }

    public bool ResizeBy(LogicalAddress logicalAddress)
    {
        if(logicalAddress.Anchor is not { } anchor || anchor.Memory != this)
        {
            return false;
        }
        var block = anchor.GetBlock(logicalAddress);
        var oldExtent = block.Extent;
        var oldLength = block.Length;
        return block.ResizeBy(logicalAddress.Index) && ResizeMemory(logicalAddress, block, oldLength, oldExtent);
    }

    public bool Append(Anchor target, Anchor source)
    {
        if(target.Memory != this)
        {
            return false;
        }
        foreach(var (type, length) in source.Length)
        {
            if(length.IsZero)
            {
                continue;
            }
            var from = source[type];
            var to = target[type];
            var oldLength = to.Length;
            bool negative = to.Extent.Sign < 0;
            if(!ResizeBy(new(target, type, negative ? -length : length)))
            {
                return false;
            }
            Block.Copy(from, from.GetPhysicalIndex(0), to, to.GetPhysicalIndex(negative ? 0 : oldLength), length);
        }
        return true;
    }

    public bool Swap(LogicalAddress a, LogicalAddress b)
    {
        EnsureSameType(a, b);
        return a.PrimitiveType switch {
            PrimitiveType.Integer or PrimitiveType.Modular => Swap<BigInteger>(a, b),
            PrimitiveType.Fractional => Swap<Fractional>(a, b),
            PrimitiveType.Symbolic => Swap<Symbol>(a, b),
            _ => throw new InvalidEnumArgumentException(nameof(a), (int)a.PrimitiveType, typeof(PrimitiveType))
        };
    }

    public bool Swap<TValue>(LogicalAddress a, LogicalAddress b) where TValue : struct, IEquatable<TValue>
    {
        EnsureSameType(a, b);
        if(Resolve<TValue>(a) is not { } first || Resolve<TValue>(b) is not { } second)
        {
            return false;
        }
        (first.Value, second.Value) = (second.Value, first.Value);
        return true;
    }

    private static void EnsureSameType(LogicalAddress a, LogicalAddress b)
    {
        if(a.PrimitiveType != b.PrimitiveType)
        {
            throw new ArgumentException("The addresses must be of the same primitive type.");
        }
    }

    private bool ResizeMemory(LogicalAddress logicalAddress, Block block, BigInteger oldLength, BigInteger oldExtent)
    {
        ref BigInteger size = ref this.size[logicalAddress.PrimitiveType];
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
        if(Resolve(logicalAddress) is not { } address)
        {
            return null;
        }
        // TODO Typecheck
        return new((Block<TValue>)address.Block, address.Index);
    }

    public PhysicalAddress? Resolve(LogicalAddress logicalAddress)
    {
        if(ResolveBlock(logicalAddress, out var index) is not { } block)
        {
            return null;
        }
        return new(block, block.GetPhysicalIndex(index));
    }

    private Block? ResolveBlock(LogicalAddress logicalAddress, out BigInteger blockIndex)
    {
        var (anchor, type, index) = logicalAddress;

        var size = this.size[type];
        if(size.IsZero || anchor is null || anchor.Memory != this)
        {
            // Indexing fails
            blockIndex = default;
            return null;
        }

        // Sanitize
        index %= size;

        var next = anchor;
        do
        {
            if(index.Sign >= 0)
            {
                var block = next.GetBlock(logicalAddress);
                var length = block.Length;
                if(index < length)
                {
                    blockIndex = index;
                    return block;
                }
                index -= length;
                next = next.Right;
            }
            else
            {
                next = next.Left;
                var block = next.GetBlock(logicalAddress);
                index += block.Length;
                if(index >= 0)
                {
                    blockIndex = index;
                    return block;
                }
            }
        }
        while(next != anchor);

        // Not found within memory
        blockIndex = default;
        return null;
    }
}
