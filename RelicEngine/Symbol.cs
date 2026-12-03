using System;
using System.Runtime.CompilerServices;

namespace RelicEngine;

public readonly struct Symbol : IEquatable<Symbol>
{
    public object? Value { get; }

    public Symbol(object? value)
    {
        Value = value;
    }

    public static readonly Symbol Null = default;

    public bool Equals(Symbol other)
    {
        return Object.ReferenceEquals(Value, other.Value);
    }

    public override int GetHashCode()
    {
        return RuntimeHelpers.GetHashCode(Value);
    }
}
