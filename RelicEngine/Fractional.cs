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

    public static Fractional Add(Fractional a, Fractional b, out bool carry)
    {
        var sum = a + b;
        carry = sum.Value < a.Value;
        return sum;
    }

    public static Fractional Subtract(Fractional a, Fractional b, out bool borrow)
    {
        borrow = a.Value < b.Value;
        return a - b;
    }

    public static Fractional Multiply(Fractional a, BigInteger n, out BigInteger whole)
    {
        if(n >= Int64.MinValue && n <= Int64.MaxValue)
        {
            long k = (long)n;
            ulong high = Math.BigMul(a.Value, unchecked((ulong)(k < 0 ? -k : k)), out ulong low);
            if(k >= 0)
            {
                whole = high;
                return new(low);
            }
            // Negated, floored
            whole = low == 0 ? -(BigInteger)high : -(BigInteger)high - 1;
            return new(unchecked(0 - low));
        }
        var product = n * a.Value;
        whole = product >> 64;
        return new((ulong)(product & UInt64.MaxValue));
    }

    public static Fractional Divide(BigInteger remainder, Fractional a, BigInteger divisor)
    {
        if(divisor <= UInt64.MaxValue)
        {
            return new((ulong)((((UInt128)(ulong)remainder << 64) | a.Value) / (ulong)divisor));
        }
        return new((ulong)(((remainder << 64) | a.Value) / divisor));
    }

    public static BigInteger DivRem(BigInteger whole, Fractional a, Fractional divisor, out Fractional quotient, out Fractional remainder)
    {
        BigInteger result;
        ulong rest;
        if(whole >= Int64.MinValue && whole <= Int64.MaxValue)
        {
            var numerator = ((Int128)(long)whole << 64) | a.Value;
            var (q, r) = Int128.DivRem(numerator, divisor.Value);
            if(r < 0)
            {
                r += divisor.Value;
                q--;
            }
            result = q;
            rest = (ulong)r;
        }
        else
        {
            var q = BigInteger.DivRem((whole << 64) | a.Value, divisor.Value, out var r);
            if(r.Sign < 0)
            {
                r += divisor.Value;
                q--;
            }
            result = q;
            rest = (ulong)r;
        }
        quotient = new((ulong)(((UInt128)rest << 64) / divisor.Value));
        remainder = new(rest);
        return result;
    }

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
