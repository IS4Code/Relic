using System;
using System.ComponentModel;
using System.Numerics;

namespace RelicEngine.Memory;

public class Anchor
{
    public LogicalMemory Memory { get; }

    public Anchor Left { get; internal set; }
    public Anchor Right { get; internal set; }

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

    public void Clear()
    {
        (_integerBlock, _modularBlock, _fractionalBlock, _symbolicBlock) = (null, null, null, null);
    }

    public TBlock GetBlock<TBlock>(LogicalAddress address) where TBlock : Block
    {
        // TODO Fibers and typecheck
        return (TBlock)this[address.Type];
    }

    public void Resize(BigInteger extent)
    {
        IntegerBlock.Resize(extent);
        ModularBlock.Resize(extent);
        FractionalBlock.Resize(extent);
        SymbolicBlock.Resize(extent);
    }

    private Block this[PrimitiveType type] => type switch {
        PrimitiveType.Integer => IntegerBlock,
        PrimitiveType.Modular => ModularBlock,
        PrimitiveType.Fractional => FractionalBlock,
        PrimitiveType.Symbolic => SymbolicBlock,
        _ => throw new InvalidEnumArgumentException(nameof(type), (int)type, typeof(PrimitiveType))
    };

    public sealed override int GetHashCode() => base.GetHashCode();
}
