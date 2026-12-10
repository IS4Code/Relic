using System;
using System.Numerics;

namespace RelicEngine;

public readonly record struct Real(BigInteger Whole, Fractional Fraction) : IComparable<Real>
{
    public static implicit operator Real(BigInteger whole) => new(whole, default);
    public static implicit operator Real(Fractional fraction) => new(BigInteger.Zero, fraction);

    public BigInteger Truncate()
    {
        return Whole.Sign < 0 && !Fraction.IsZero ? Whole + 1 : Whole;
    }

    public static Real operator -(Real a)
    {
        return a.Fraction.IsZero ? new(-a.Whole, default) : new(-a.Whole - 1, -a.Fraction);
    }

    public static Real operator +(Real a, BigInteger b)
    {
        return new(a.Whole + b, a.Fraction);
    }

    public static Real operator -(Real a, BigInteger b)
    {
        return new(a.Whole - b, a.Fraction);
    }

    public static Real operator +(Real a, Fractional b)
    {
        var fraction = Fractional.Add(a.Fraction, b, out bool carry);
        return new(carry ? a.Whole + 1 : a.Whole, fraction);
    }

    public static Real operator -(Real a, Fractional b)
    {
        var fraction = Fractional.Subtract(a.Fraction, b, out bool borrow);
        return new(borrow ? a.Whole - 1 : a.Whole, fraction);
    }

    public static Real operator *(Real a, BigInteger b)
    {
        var fraction = Fractional.Multiply(a.Fraction, b, out var carry);
        return new(a.Whole * b + carry, fraction);
    }

    public static Real operator *(Real a, Fractional b)
    {
        // Whole·b is exact, Fraction·b floored
        var fraction = Fractional.Multiply(b, a.Whole, out var whole);
        return new Real(whole, fraction) + a.Fraction * b;
    }

    public static Real operator /(Real a, BigInteger b)
    {
        if(b.Sign < 0)
        {
            (a, b) = (-a, -b);
        }
        var whole = BigInteger.DivRem(a.Whole, b, out var remainder);
        if(remainder.Sign < 0)
        {
            remainder += b;
            whole--;
        }
        return new(whole, Fractional.Divide(remainder, a.Fraction, b));
    }

    public static Real operator /(Real a, Fractional b)
    {
        var whole = Fractional.DivRem(a.Whole, a.Fraction, b, out var quotient, out _);
        return new(whole, quotient);
    }

    public static Real operator %(Real a, BigInteger b)
    {
        b = BigInteger.Abs(b);
        Real remainder = new(a.Whole.PositiveModulo(b), a.Fraction);
        return a.Whole.Sign < 0 && remainder != default ? remainder - b : remainder;
    }

    public static Real operator %(Real a, Fractional b)
    {
        Fractional.DivRem(a.Whole, a.Fraction, b, out _, out var rest);
        Real remainder = rest;
        return a.Whole.Sign < 0 && !rest.IsZero ? remainder - b : remainder;
    }

    public static bool operator <(Real a, Real b) => a.CompareTo(b) < 0;

    public static bool operator >(Real a, Real b) => a.CompareTo(b) > 0;

    public static bool operator <=(Real a, Real b) => a.CompareTo(b) <= 0;

    public static bool operator >=(Real a, Real b) => a.CompareTo(b) >= 0;

    public static Real Min(Real a, Real b)
    {
        return a <= b ? a : b;
    }

    public static Real Max(Real a, Real b)
    {
        return a >= b ? a : b;
    }

    public int CompareTo(Real other)
    {
        int whole = Whole.CompareTo(other.Whole);
        return whole != 0 ? whole : Fraction.CompareTo(other.Fraction);
    }
}
