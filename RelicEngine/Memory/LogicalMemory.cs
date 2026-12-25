using System;
using System.Collections.Generic;
using System.Numerics;
using RelicEngine.Resources;

namespace RelicEngine.Memory;

public class LogicalMemory : ResourceManager
{
    internal Anchor Origin { get; }

    // TODO Fibers
    Typed<BigInteger> size;
    Typed<BigInteger> boundSize;
    // In binding order
    readonly LinkedList<Anchor> boundAnchors = new();

    public Typed<BigInteger> Size => size;
    public Typed<BigInteger> BoundSize => boundSize;
    internal IEnumerable<Anchor> BoundAnchors => boundAnchors;

    public LogicalMemory()
    {
        Origin = new Anchor(this);
    }

    public BigInteger CommonModulus { get; internal set; } = 1;

    public void RegisterModulus(BigInteger mod)
    {
        CommonModulus = CommonModulus / BigInteger.GreatestCommonDivisor(CommonModulus, mod) * mod;
    }

    public void Clear()
    {
        while(boundAnchors.First is { } node)
        {
            Unbind(node.Value);
        }
        ClearResources();
        Origin.Left = Origin.Right = Origin;
        Origin.Clear();
        size = default;
        boundSize = default;
    }

    internal void RefreshSize()
    {
        size = default;
        for(var anchor = Origin.Right; anchor != Origin; anchor = anchor.Right)
        {
            foreach(var (type, length) in anchor.Length)
            {
                size[type] += length;
            }
        }
        boundSize = default;
        foreach(var anchor in boundAnchors)
        {
            foreach(var (type, length) in anchor.Length)
            {
                boundSize[type] += length;
            }
        }
    }

    internal void Link(Anchor anchor)
    {
        if(anchor.Memory != this || anchor == Origin || anchor.Left != anchor || anchor.Right != anchor)
        {
            throw new ArgumentException("The anchor must be a detached anchor of this memory.", nameof(anchor));
        }
        // Appended like a new anchor
        var previous = Origin.Left;
        anchor.Left = previous;
        anchor.Right = Origin;
        previous.Right = anchor;
        Origin.Left = anchor;
        foreach(var (type, length) in anchor.Length)
        {
            size[type] += length;
        }
    }

    public Anchor AddAnchor()
    {
        return AddAnchor(Origin.Left);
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

    public bool Unbind(Anchor anchor)
    {
        if(anchor.Memory != this)
        {
            return false;
        }
        foreach(var (type, length) in anchor.Length)
        {
            var block = anchor[type];
            if(block.Source is not null)
            {
                boundSize[type] -= length;
            }
            block.Bind(null);
            size[type] += block.Length - length;
        }
        var unbound = anchor.Resource;
        unbound?.Close();
        anchor.Resource = null;
        if(anchor.BoundNode is { } node)
        {
            boundAnchors.Remove(node);
            anchor.BoundNode = null;
        }
        if(unbound is not null)
        {
            UnregisterResource(unbound);
        }
        return true;
    }

    public bool Bind(Anchor anchor, string path, Resource resource)
    {
        if(anchor.Memory != this)
        {
            return false;
        }
        var sources = resource.Source;
        foreach(var (type, source) in sources)
        {
            if(!source.CanBindTo(anchor[type]))
            {
                throw new InvalidCastException($"The resource's {type} source has a wrong element type.");
            }
        }
        RegisterResource(path, resource);
        foreach(var (type, length) in anchor.Length)
        {
            var block = anchor[type];
            if(block.Source is not null)
            {
                boundSize[type] -= length;
            }
            var source = sources[type];
            block.Bind(source);
            size[type] += block.Length - length;
            boundSize[type] += block.Length;
        }
        var replaced = anchor.Resource;
        replaced?.Close();
        anchor.Resource = resource;
        // Newest binding last
        if(anchor.BoundNode is { } previous)
        {
            boundAnchors.Remove(previous);
        }
        anchor.BoundNode = boundAnchors.AddLast(anchor);
        if(replaced is not null)
        {
            UnregisterResource(replaced);
        }
        return true;
    }

    public bool Resize(LogicalAddress logicalAddress)
    {
        if(logicalAddress.Anchor is not { } anchor || anchor.Memory != this || anchor.Resource is not null)
        {
            return false;
        }
        var block = anchor.GetBlock(logicalAddress);
        var oldLength = block.Length;
        return block.Resize(logicalAddress.Index) && ResizeMemory(logicalAddress, block, oldLength);
    }

    public bool ResizeBy(LogicalAddress logicalAddress)
    {
        if(logicalAddress.Anchor is not { } anchor || anchor.Memory != this || anchor.Resource is not null)
        {
            return false;
        }
        var block = anchor.GetBlock(logicalAddress);
        var oldLength = block.Length;
        return block.ResizeBy(logicalAddress.Index) && ResizeMemory(logicalAddress, block, oldLength);
    }

    public bool Append(Anchor target, Anchor source)
    {
        if(target.Memory != this || target.Resource is not null)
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
        if(Resolve(a) is not { } first || Resolve(b) is not { } second)
        {
            return false;
        }
        first.SwapWith(second);
        return true;
    }

    public bool CopyBlock(LogicalAddress destination, LogicalAddress source, BigInteger count)
    {
        EnsureSameType(destination, source);
        return ForEachRun(source, destination, count, static (source, destination, length) => Block.Copy(source.Block, source.Index, destination.Block, destination.Index, length));
    }

    public bool SwapBlock(LogicalAddress a, LogicalAddress b, BigInteger count)
    {
        EnsureSameType(a, b);
        return ForEachRun(a, b, count, static (a, b, length) => Block.Swap(a.Block, a.Index, b.Block, b.Index, length));
    }

    public BigInteger? GetDistance(LogicalAddress from, LogicalAddress to)
    {
        EnsureSameType(from, to);
        if(ResolveBlock(from, out var fromIndex) is not { } fromBlock || ResolveBlock(to, out var toIndex) is not { } toBlock)
        {
            return null;
        }
        var distance = toIndex - fromIndex;
        for(var anchor = fromBlock.Anchor; anchor != toBlock.Anchor; anchor = anchor.Right)
        {
            distance += anchor.GetBlock(from).Length;
        }
        return distance.PositiveModulo(size[from.PrimitiveType]);
    }

    public IEnumerable<ReadOnlyMemory<TValue>> ReadRuns<TValue>(LogicalAddress start) where TValue : struct, IEquatable<TValue>
    {
        // At most once around memory
        var remaining = size[start.PrimitiveType];
        while(remaining.Sign > 0 && ResolveRun(start, 1, out var index, out var length) is { } block)
        {
            var run = ((Block<TValue>)block).GetMemory(index, BigInteger.Min(remaining, length));
            yield return run;
            start = start.Offset(run.Length);
            remaining -= run.Length;
        }
    }

    private bool ForEachRun(LogicalAddress a, LogicalAddress b, BigInteger count, Action<PhysicalAddress, PhysicalAddress, BigInteger> action)
    {
        var step = count.Sign;
        var remaining = BigInteger.Abs(count);
        while(!remaining.IsZero)
        {
            if(ResolveRun(a, step, out var first, out var firstLength) is not { } firstBlock || ResolveRun(b, step, out var second, out var secondLength) is not { } secondBlock)
            {
                return false;
            }
            var length = BigInteger.Min(remaining, BigInteger.Min(firstLength, secondLength));
            if(firstBlock == secondBlock)
            {
                var distance = BigInteger.Abs(first - second);
                if(!distance.IsZero && distance < length)
                {
                    length = distance;
                }
            }
            if(step < 0)
            {
                // Runs are copied from their lowest index
                first -= length - 1;
                second -= length - 1;
            }
            action(new(firstBlock, first), new(secondBlock, second), length);
            a = a.Offset(step * length);
            b = b.Offset(step * length);
            remaining -= length;
        }
        return true;
    }

    private Block? ResolveRun(LogicalAddress address, int step, out BigInteger physicalIndex, out BigInteger length)
    {
        if(ResolveBlock(address, out var index) is not { } block)
        {
            (physicalIndex, length) = (default, default);
            return null;
        }
        physicalIndex = block.GetPhysicalIndex(index);
        length = step < 0 ? index + 1 : block.Length - index;
        return block;
    }

    private static void EnsureSameType(LogicalAddress a, LogicalAddress b)
    {
        if(a.PrimitiveType != b.PrimitiveType)
        {
            throw new ArgumentException("The addresses must be of the same primitive type.");
        }
    }

    private bool ResizeMemory(LogicalAddress logicalAddress, Block block, BigInteger oldLength)
    {
        this.size[logicalAddress.PrimitiveType] += block.Length - oldLength;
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
