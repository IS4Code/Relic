using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using RelicEngine.Assembler;

namespace RelicEngine.Memory;

public static class MemoryExtensions
{
    public static BigInteger? ReadNumber(this LogicalMemory memory, LogicalAddress address, PrimitiveType type)
    {
        if(!IsInteger(type) || !IsInteger(address.PrimitiveType) || memory.Read<BigInteger>(address) is not { } value)
        {
            return null;
        }
        return type == PrimitiveType.Integer && address.PrimitiveType == PrimitiveType.Modular ? value.PositiveModulo(address.Type.Size) : value;
    }

    public static void WriteNumber(this LogicalMemory memory, LogicalAddress address, BigInteger value)
    {
        var type = address.PrimitiveType;
        value = memory.Wrap(type, value);
        switch(type)
        {
            case PrimitiveType.Integer when memory.IntegerInBounds(value):
            case PrimitiveType.Modular:
                if(memory.Resolve<BigInteger>(address) is { } integer)
                {
                    integer.Value = value;
                }
                break;
        }
    }

    public static BigInteger Wrap(this LogicalMemory memory, PrimitiveType type, BigInteger value)
    {
        switch(type)
        {
            case PrimitiveType.Modular:
                return value.PositiveModulo(memory.CommonModulus);
            default:
                return value;
        }
    }

    private static bool IsInteger(PrimitiveType type)
    {
        return type is PrimitiveType.Integer or PrimitiveType.Modular;
    }

    public static Fractional? ReadFractional(this LogicalMemory memory, LogicalAddress address)
    {
        return address.PrimitiveType == PrimitiveType.Fractional ? memory.Read<Fractional>(address) : null;
    }

    public static void WriteFractional(this LogicalMemory memory, LogicalAddress address, Fractional value)
    {
        if(memory.Resolve<Fractional>(address) is { } fractional)
        {
            fractional.Value = value;
        }
    }

    public static ReadOnlySequence<Symbol> ReadRunes(this LogicalMemory memory, LogicalAddress start)
    {
        ReadOnlyMemory<Symbol> first = default;
        RunSegment? head = null, tail = null;
        foreach(var run in memory.ReadRuns<Symbol>(start))
        {
            var span = run.Span;
            int length = 0;
            while(length < span.Length && span[length].Value is Rune)
            {
                length++;
            }
            if(length == 0)
            {
                break;
            }
            if(first.IsEmpty)
            {
                first = run[..length];
            }
            else
            {
                // Spans pages or anchors
                head ??= tail = new(first, null);
                tail = new(run[..length], tail);
            }
            if(length < span.Length)
            {
                break;
            }
        }
        return head is null ? new(first) : new(head, 0, tail!, tail!.Memory.Length);
    }

    public static string ReadText(this LogicalMemory memory, LogicalAddress start)
    {
        var builder = new StringBuilder();
        var reader = new RuneReader(memory.ReadRunes(start));
        Span<char> buffer = stackalloc char[2];
        while(reader.TryRead(out var rune))
        {
            builder.Append(buffer[..rune.EncodeToUtf16(buffer)]);
        }
        return builder.ToString();
    }

    public static string? ReadTextOrName(this LogicalMemory memory, LogicalAddress start)
    {
        if(memory.Read<Symbol>(start) is not { } first)
        {
            return null;
        }
        // Rune or terminator starts a string
        return first.Value is null or Rune ? memory.ReadText(start) : SymbolFormatter.ToString(first);
    }

    public static void WriteRunes(this LogicalMemory memory, LogicalAddress start, IReadOnlyList<Rune> runes)
    {
        for(int i = 0; i <= runes.Count; i++)
        {
            if(memory.Resolve<Symbol>(start with { Index = start.Index + i }) is { } slot)
            {
                slot.Value = i < runes.Count ? SymbolCache.Runes[runes[i]] : Symbol.Null;
            }
        }
    }

    public static void WriteText(this LogicalMemory memory, LogicalAddress start, string text)
    {
        var runes = new List<Rune>(text.Length);
        foreach(var rune in text.EnumerateRunes())
        {
            runes.Add(rune);
        }
        memory.WriteRunes(start, runes);
    }

    sealed class RunSegment : ReadOnlySequenceSegment<Symbol>
    {
        public RunSegment(ReadOnlyMemory<Symbol> memory, RunSegment? previous)
        {
            Memory = memory;
            if(previous is not null)
            {
                RunningIndex = previous.RunningIndex + previous.Memory.Length;
                previous.Next = this;
            }
        }
    }
}

[StructLayout(LayoutKind.Auto)]
struct RuneReader(ReadOnlySequence<Symbol> sequence)
{
    ReadOnlySequence<Symbol>.Enumerator segments = sequence.GetEnumerator();
    ReadOnlyMemory<Symbol> current;
    int index;

    public bool TryRead(out Rune rune)
    {
        while(index >= current.Length)
        {
            if(!segments.MoveNext())
            {
                rune = default;
                return false;
            }
            (current, index) = (segments.Current, 0);
        }
        // Memory may have changed since
        if(current.Span[index++].Value is not Rune value)
        {
            rune = default;
            return false;
        }
        rune = value;
        return true;
    }
}
