using System;

namespace RelicEngine;

public readonly struct Fractional : IEquatable<Fractional>
{
    public ulong Value { get; }

    public Fractional(ulong value)
    {
        Value = value;
    }

    public bool Equals(Fractional other)
    {
        return Value == other.Value;
    }

    public override int GetHashCode()
    {
        return Value.GetHashCode();
    }
}
