using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace RelicEngine;

static class Extensions
{
    public static BigInteger PositiveModulo(this BigInteger value, BigInteger modulus)
    {
        var remainder = value % modulus;
        return remainder.Sign < 0 ? remainder + BigInteger.Abs(modulus) : remainder;
    }

    public static void ConvertTo(this ReadOnlySpan<byte> source, Span<BigInteger> destination)
    {
        destination = destination.Slice(0, source.Length);
        for(int i = 0; i < source.Length; i++)
        {
            destination[i] = source[i];
        }
    }

    static readonly Symbol[] runesCache = new Symbol[256];
    public static void ConvertTo(this ReadOnlySpan<Rune> source, Span<Symbol> destination)
    {
        destination = destination.Slice(0, source.Length);
        for(int i = 0; i < source.Length; i++)
        {
            var rune = source[i];
            if(rune.Value >= runesCache.Length)
            {
                destination[i] = SymbolCache.Runes[rune];
                continue;
            }
            ref var symbol = ref runesCache[rune.Value];
            if(symbol == Symbol.Null)
            {
                symbol = SymbolCache.Runes[rune];
            }
            destination[i] = symbol;
        }
    }

    public static Match Match(this Regex regex, ReadOnlyMemory<char> input)
    {
        if(MemoryMarshal.TryGetString(input, out var text, out int start, out int length))
        {
            return regex.Match(text, start, length);
        }
        return regex.Match(input.ToString());
    }

    public static ReadOnlyMemory<T> Slice<T>(this ReadOnlyMemory<T> source, ReadOnlySpan<T> sourceSpan)
    {
        if(sourceSpan.IsEmpty)
        {
            return ReadOnlyMemory<T>.Empty;
        }
        if(source.Span.Overlaps(sourceSpan, out int offset))
        {
            return source.Slice(offset, sourceSpan.Length);
        }
        throw new ArgumentException("Span does not point within the source.", nameof(sourceSpan));
        //return sourceSpan.ToArray().AsMemory();
    }

    public static string Add(this XmlNameTable nameTable, ReadOnlyMemory<char> array)
    {
        if(MemoryMarshal.TryGetArray(array, out var segment))
        {
            return nameTable.Add(segment.Array!, segment.Offset, segment.Count);
        }
        if(MemoryMarshal.TryGetString(array, out var str, out _, out int length) && length == str.Length)
        {
            return nameTable.Add(str);
        }
        var pool = ArrayPool<char>.Shared;
        var buffer = pool.Rent(array.Length);
        try
        {
            array.Span.CopyTo(buffer.AsSpan(0, array.Length));
            return nameTable.Add(buffer, 0, array.Length);
        }
        finally
        {
            pool.Return(buffer);
        }
    }

    public static string? Get(this XmlNameTable nameTable, ReadOnlyMemory<char> array)
    {
        if(MemoryMarshal.TryGetArray(array, out var segment))
        {
            return nameTable.Get(segment.Array!, segment.Offset, segment.Count);
        }
        if(MemoryMarshal.TryGetString(array, out var str, out _, out int length) && length == str.Length)
        {
            return nameTable.Get(str);
        }
        var pool = ArrayPool<char>.Shared;
        var buffer = pool.Rent(array.Length);
        try
        {
            array.Span.CopyTo(buffer.AsSpan(0, array.Length));
            return nameTable.Get(buffer, 0, array.Length);
        }
        finally
        {
            pool.Return(buffer);
        }
    }
}
