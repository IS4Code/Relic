using System;
using System.Buffers;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using RelicEngine.Memory;

namespace RelicEngine.Resources;

public sealed class RandomResource(BigInteger extent, Xoshiro256Random random) : Resource
{
    public override Typed<PageSource> Source { get; } = PageSource.Empty with {
        Modular = new ModularSource(extent, random),
        Fractional = new FractionalSource(extent, random)
    };

    public override bool IsSingleton => false;

    protected internal override void Save(BinaryWriter writer)
    {
        foreach(var item in random.State)
        {
            writer.Write(item);
        }
    }

    protected internal override void Load(BinaryReader reader)
    {
        Xoshiro256Random.StateData state = default;
        for(int i = 0; i < Xoshiro256Random.StateData.Length; i++)
        {
            state[i] = reader.ReadUInt64();
        }
        random.State = state;
    }

    sealed class FractionalSource(BigInteger extent, Random random) : PageSource<Fractional>
    {
        public override BigInteger Extent => extent;

        public override void Sync(Anchor anchor, BigInteger pageId, Fractional[] page, int start, int length)
        {
            var span = MemoryMarshal.Cast<Fractional, byte>(page.AsSpan(start, length));
            random.NextBytes(span);
        }
    }

    sealed class ModularSource(BigInteger extent, Random random) : PageSource<BigInteger>
    {
        public override BigInteger Extent => extent;

        public override void Sync(Anchor anchor, BigInteger pageId, BigInteger[] page, int start, int length)
        {
            var span = page.AsSpan(start, length);
            var modulus = anchor.Memory.CommonModulus;
            if(modulus <= Int32.MaxValue)
            {
                var modulusInt = (int)modulus;
                for(int i = 0; i < span.Length; i++)
                {
                    span[i] = random.Next(0, modulusInt);
                }
            }
            else
            {
                var bitLength = modulus.GetBitLength();
                var size = (int)((bitLength + 7) / 8);
                var excessMask = (byte)(0xFF >> (size * 8 - (int)bitLength));
                byte[]? rented = null;
                Span<byte> buffer = (size <= 512 ? stackalloc byte[512] : (rented = ArrayPool<byte>.Shared.Rent(size))).Slice(0, size);
                try
                {
                    for(int i = 0; i < span.Length; i++)
                    {
                        BigInteger generated;
                        do
                        {
                            random.NextBytes(buffer);
                            buffer[^1] &= excessMask;
                            generated = new(buffer, isUnsigned: true, isBigEndian: false);
                            // Reject if not within the modulus
                        }
                        while(generated >= modulus);

                        span[i] = generated;
                    }
                }
                finally
                {
                    if(rented != null)
                    {
                        ArrayPool<byte>.Shared.Return(rented);
                    }
                }
            }
        }
    }
}
