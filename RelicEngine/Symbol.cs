using System;
using System.Diagnostics.CodeAnalysis;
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

    public override bool Equals([NotNullWhen(true)] object? obj)
    {
        return obj is Symbol other && Equals(other);
    }

    public static bool operator ==(Symbol a, Symbol b) => a.Equals(b);
    public static bool operator !=(Symbol a, Symbol b) => !a.Equals(b);

    public override int GetHashCode()
    {
        return RuntimeHelpers.GetHashCode(Value);
    }
}
