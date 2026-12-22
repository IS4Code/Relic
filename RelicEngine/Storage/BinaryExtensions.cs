using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace RelicEngine.Storage;

internal static class BinaryExtensions
{
    // Throws on invalid text
    public static readonly Encoding Encoding = new UTF8Encoding(false, true);

    public static bool CanBeEncoded(this string text)
    {
        try
        {
            Encoding.GetByteCount(text);
            return true;
        }
        catch(EncoderFallbackException)
        {
            return false;
        }
    }

    public static BinaryWriter CreateWriter(this Stream stream, bool leaveOpen = false)
    {
        return new(stream, Encoding, leaveOpen);
    }

    public static BinaryReader CreateReader(this Stream stream, bool leaveOpen = false)
    {
        return new(stream, Encoding, leaveOpen);
    }

    public static byte[] ReadExactly(this BinaryReader reader, int count)
    {
        var stream = reader.BaseStream;
        if(stream.CanSeek && count > stream.Length - stream.Position)
        {
            throw new EndOfStreamException("The data ends unexpectedly.");
        }
        var bytes = reader.ReadBytes(count);
        if(bytes.Length < count)
        {
            throw new EndOfStreamException("The data ends unexpectedly.");
        }
        return bytes;
    }

    public static int ReadCount(this BinaryReader reader)
    {
        int value = reader.Read7BitEncodedInt();
        if(value < 0)
        {
            throw new InvalidDataException("Count is out of range.");
        }
        return value;
    }

    public static void Write(this BinaryWriter writer, Fractional value)
    {
        writer.Write(value.Value);
    }

    public static Fractional ReadFractional(this BinaryReader reader)
    {
        return new(reader.ReadUInt64());
    }

    public static void Write(this BinaryWriter writer, Guid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes);
        writer.Write(bytes);
    }

    public static Guid ReadGuid(this BinaryReader reader)
    {
        return new(reader.ReadExactly(16));
    }

    // Zigzag LEB128
    public static void WriteVarInt(this BinaryWriter writer, long value)
    {
        ulong encoded = (ulong)((value << 1) ^ (value >> 63));
        while(encoded >= 0x80)
        {
            writer.Write((byte)(encoded | 0x80));
            encoded >>= 7;
        }
        writer.Write((byte)encoded);
    }

    public static void WriteVarInt(this BinaryWriter writer, BigInteger value)
    {
        if(value >= Int64.MinValue && value <= Int64.MaxValue)
        {
            writer.WriteVarInt((long)value);
            return;
        }
        int count = value.GetByteCount();
        // Sign bit followed by the bits of the value or its complement
        int groupCount = (1 + count * 8 + 6) / 7;
        var pool = ArrayPool<byte>.Shared;
        var bytes = pool.Rent(count);
        var groups = pool.Rent(groupCount);
        try
        {
            value.TryWriteBytes(bytes, out _);
            bool negative = value.Sign < 0;
            uint accumulator = negative ? 1u : 0u;
            int bits = 1;
            int length = 0;
            for(int i = 0; i < count; i++)
            {
                accumulator |= (uint)(negative ? (byte)~bytes[i] : bytes[i]) << bits;
                bits += 8;
                while(bits >= 7)
                {
                    groups[length++] = (byte)(accumulator & 0x7F);
                    accumulator >>= 7;
                    bits -= 7;
                }
            }
            if(bits > 0)
            {
                groups[length++] = (byte)accumulator;
            }
            while(length > 1 && groups[length - 1] == 0)
            {
                length--;
            }
            for(int i = 0; i < length - 1; i++)
            {
                groups[i] |= 0x80;
            }
            writer.Write(groups.AsSpan(0, length));
        }
        finally
        {
            pool.Return(bytes);
            pool.Return(groups);
        }
    }

    public static long ReadVarInt64(this BinaryReader reader)
    {
        if(!TryReadSmall(reader, out long value, out var groups))
        {
            var big = Decode(groups!);
            if(big < Int64.MinValue || big > Int64.MaxValue)
            {
                throw new InvalidDataException("Number is out of range.");
            }
            value = (long)big;
        }
        return value;
    }

    public static BigInteger ReadVarInt(this BinaryReader reader)
    {
        return TryReadSmall(reader, out long value, out var groups) ? value : Decode(groups!);
    }

    private static bool TryReadSmall(BinaryReader reader, out long value, out List<byte>? groups)
    {
        // Up to 63 bits without a big integer
        ulong encoded = 0;
        for(int i = 0; i < 9; i++)
        {
            byte group = reader.ReadByte();
            encoded |= (ulong)(group & 0x7F) << (i * 7);
            if(group < 0x80)
            {
                value = (long)(encoded >> 1) ^ -(long)(encoded & 1);
                groups = null;
                return true;
            }
        }
        groups = new(16);
        for(int i = 0; i < 9; i++)
        {
            groups.Add((byte)((encoded >> (i * 7)) & 0x7F));
        }
        byte next;
        do
        {
            next = reader.ReadByte();
            groups.Add((byte)(next & 0x7F));
        }
        while(next >= 0x80);
        value = 0;
        return false;
    }

    private static BigInteger Decode(List<byte> groups)
    {
        // Sign bit, then the bits of the value or its complement
        bool negative = (groups[0] & 1) != 0;
        var bytes = new List<byte>(groups.Count * 7 / 8 + 2);
        uint accumulator = (uint)(groups[0] >> 1);
        int bits = 6;
        for(int i = 1; i < groups.Count; i++)
        {
            accumulator |= (uint)groups[i] << bits;
            bits += 7;
            while(bits >= 8)
            {
                bytes.Add((byte)accumulator);
                accumulator >>= 8;
                bits -= 8;
            }
        }
        if(bits > 0)
        {
            bytes.Add((byte)accumulator);
        }
        if(!negative)
        {
            return new(bytes.ToArray(), isUnsigned: true);
        }
        bytes.Add(0);
        var complement = bytes.ToArray();
        for(int i = 0; i < complement.Length; i++)
        {
            complement[i] = (byte)~complement[i];
        }
        return new(complement);
    }
}
