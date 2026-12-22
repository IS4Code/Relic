using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace RelicEngine;

public sealed class Xoshiro256Random : Random
{
    StateData state;
    ref ulong s0 => ref state[0];
    ref ulong s1 => ref state[1];
    ref ulong s2 => ref state[2];
    ref ulong s3 => ref state[3];

    public Xoshiro256Random(ulong seed)
    {
        s0 = SplitMix64(ref seed);
        s1 = SplitMix64(ref seed);
        s2 = SplitMix64(ref seed);
        s3 = SplitMix64(ref seed);
    }

    public StateData State {
        get => state;
        set {
            if(((ReadOnlySpan<ulong>)value).SequenceEqual(StateData.Default))
            {
                throw new ArgumentException("The state must not be all zeros.", nameof(value));
            }
            state = value;
        }
    }

    private static ulong SplitMix64(ref ulong state)
    {
        ulong z = state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public ulong NextUInt64()
    {
        ulong result = BitOperations.RotateLeft(s1 * 5, 7) * 9;
        ulong t = s1 << 17;
        s2 ^= s0;
        s3 ^= s1;
        s1 ^= s2;
        s0 ^= s3;
        s2 ^= t;
        s3 = BitOperations.RotateLeft(s3, 45);
        return result;
    }

    public ulong NextUInt64(ulong bound)
    {
        ulong high = Math.BigMul(NextUInt64(), bound, out ulong low);
        if(low < bound)
        {
            ulong threshold = (0 - bound) % bound;
            while(low < threshold)
            {
                high = Math.BigMul(NextUInt64(), bound, out low);
            }
        }
        return high;
    }

    public override int Next()
    {
        while(true)
        {
            ulong result = NextUInt64() >> 33;
            if(result != Int32.MaxValue)
            {
                return (int)result;
            }
        }
    }

    public override int Next(int maxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxValue);
        return (int)NextUInt64((ulong)maxValue);
    }

    public override int Next(int minValue, int maxValue)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minValue, maxValue);
        return (int)((long)minValue + (long)NextUInt64((ulong)((long)maxValue - minValue)));
    }

    public override long NextInt64()
    {
        while(true)
        {
            ulong result = NextUInt64() >> 1;
            if(result != Int64.MaxValue)
            {
                return (long)result;
            }
        }
    }

    public override long NextInt64(long maxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxValue);
        return (long)NextUInt64((ulong)maxValue);
    }

    public override long NextInt64(long minValue, long maxValue)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minValue, maxValue);
        return unchecked(minValue + (long)NextUInt64((ulong)(maxValue - minValue)));
    }

    public override double NextDouble()
    {
        return (NextUInt64() >> 11) * (1.0 / (1UL << 53));
    }

    public override float NextSingle()
    {
        return (NextUInt64() >> 40) * (1.0f / (1 << 24));
    }

    protected override double Sample()
    {
        return NextDouble();
    }

    public override void NextBytes(byte[] buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        NextBytes(buffer.AsSpan());
    }

    public override void NextBytes(Span<byte> buffer)
    {
        while(buffer.Length >= sizeof(ulong))
        {
            BinaryPrimitives.WriteUInt64LittleEndian(buffer, NextUInt64());
            buffer = buffer.Slice(sizeof(ulong));
        }
        if(!buffer.IsEmpty)
        {
            Span<byte> last = stackalloc byte[sizeof(ulong)];
            BinaryPrimitives.WriteUInt64LittleEndian(last, NextUInt64());
            last.Slice(0, buffer.Length).CopyTo(buffer);
        }
    }

    [InlineArray(Length)]
    public struct StateData
    {
        public const int Length = 4;

        public static readonly StateData Default = default;

        ulong element;
    }
}
