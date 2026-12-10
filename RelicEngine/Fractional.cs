using System;
using System.Numerics;

namespace RelicEngine;

public readonly struct Fractional : IEquatable<Fractional>, IComparable<Fractional>
{
    public ulong Value { get; }

    public Fractional(ulong value)
    {
        Value = value;
    }

    public static Fractional operator +(Fractional a, Fractional b)
    {
        return new(unchecked(a.Value + b.Value));
    }

    public static Fractional operator -(Fractional a, Fractional b)
    {
        return new(unchecked(a.Value - b.Value));
    }

    public static Fractional operator -(Fractional a)
    {
        return new(unchecked(0 - a.Value));
    }

    public static Fractional operator ~(Fractional a)
    {
        return new(~a.Value);
    }

    public static Fractional operator *(Fractional a, Fractional b)
    {
        return new(Math.BigMul(a.Value, b.Value, out _));
    }

    public static Fractional operator *(Fractional a, BigInteger n)
    {
        return new(unchecked(a.Value * UInt64.CreateTruncating(n)));
    }

    public static Fractional operator *(BigInteger n, Fractional a)
    {
        return a * n;
    }

    public static bool operator ==(Fractional a, Fractional b)
    {
        return a.Value == b.Value;
    }

    public static bool operator !=(Fractional a, Fractional b)
    {
        return a.Value != b.Value;
    }

    public static bool operator <(Fractional a, Fractional b)
    {
        return a.Value < b.Value;
    }

    public static bool operator >(Fractional a, Fractional b)
    {
        return a.Value > b.Value;
    }

    public static bool operator <=(Fractional a, Fractional b)
    {
        return a.Value <= b.Value;
    }

    public static bool operator >=(Fractional a, Fractional b)
    {
        return a.Value >= b.Value;
    }

    public static Fractional Min(Fractional a, Fractional b)
    {
        return a <= b ? a : b;
    }

    public static Fractional Max(Fractional a, Fractional b)
    {
        return a >= b ? a : b;
    }

    public bool IsZero => Value == 0;

    public int CompareTo(Fractional other)
    {
        return Value.CompareTo(other.Value);
    }

    public bool Equals(Fractional other)
    {
        return Value == other.Value;
    }

    public override bool Equals(object? obj)
    {
        return obj is Fractional other && Equals(other);
    }

    public override int GetHashCode()
    {
        return Value.GetHashCode();
    }
}
