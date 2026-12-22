using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Numerics;
using RelicEngine.Resources;

namespace RelicEngine.Memory;

public class Anchor
{
    public LogicalMemory Memory { get; }

    public Anchor Left { get; internal set; }
    public Anchor Right { get; internal set; }

    public AnchorFlags Flags =>
        (Resource != null) ? AnchorFlags.BoundToResource : 0;

    public Resource? Resource { get; internal set; }
    internal LinkedListNode<Anchor>? BoundNode { get; set; }

    public Anchor(LogicalMemory memory)
    {
        Left = Right = this;
        Memory = memory;
    }

    IntegerBlock? _integerBlock;
    ModularBlock? _modularBlock;
    FractionalBlock? _fractionalBlock;
    SymbolicBlock? _symbolicBlock;

    public IntegerBlock IntegerBlock => _integerBlock ??= new(this);
    public ModularBlock ModularBlock => _modularBlock ??= new(this);
    public FractionalBlock FractionalBlock => _fractionalBlock ??= new(this);
    public SymbolicBlock SymbolicBlock => _symbolicBlock ??= new(this);

    public Typed<BigInteger> Length => new(
        _integerBlock?.Length ?? BigInteger.Zero,
        _modularBlock?.Length ?? BigInteger.Zero,
        _fractionalBlock?.Length ?? BigInteger.Zero,
        _symbolicBlock?.Length ?? BigInteger.Zero
    );

    public Typed<BigInteger> Extent => new(
        _integerBlock?.Extent ?? BigInteger.Zero,
        _modularBlock?.Extent ?? BigInteger.Zero,
        _fractionalBlock?.Extent ?? BigInteger.Zero,
        _symbolicBlock?.Extent ?? BigInteger.Zero
    );

    public Typed<Block?> Blocks => new(
        _integerBlock,
        _modularBlock,
        _fractionalBlock,
        _symbolicBlock
    );

    public void Clear()
    {
        (_integerBlock, _modularBlock, _fractionalBlock, _symbolicBlock) = (null, null, null, null);
    }

    public Block GetBlock(LogicalAddress address)
    {
        // TODO Fibers
        return this[address.PrimitiveType];
    }

    internal Block this[PrimitiveType type] => type switch {
        PrimitiveType.Integer => IntegerBlock,
        PrimitiveType.Modular => ModularBlock,
        PrimitiveType.Fractional => FractionalBlock,
        PrimitiveType.Symbolic => SymbolicBlock,
        _ => throw new InvalidEnumArgumentException(nameof(type), (int)type, typeof(PrimitiveType))
    };

    public sealed override int GetHashCode() => base.GetHashCode();
}

[Flags]
public enum AnchorFlags
{
    None = 0,
    BoundToResource = 1
}
