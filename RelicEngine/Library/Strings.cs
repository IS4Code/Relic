using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using RelicEngine.Assembler;
using RelicEngine.Execution;
using RelicEngine.Memory;

namespace RelicEngine.Library;

public static class Strings
{
    public const string Namespace = "str";

    static readonly Signature.Parameter integer = Signature.Parameter.Integer;
    static readonly Signature.Parameter modular = Signature.Parameter.Modular;
    static readonly Signature.Parameter fractional = Signature.Parameter.Fractional;
    static readonly Signature.Parameter symbolic = Signature.Parameter.Symbolic;
    static readonly Signature.Parameter boolean = new(new OperandType(PrimitiveType.Modular, 2));

    public static void Register(IDictionary<string, Symbol> registry)
    {
        // n = length(s)
        Add(registry, "length", [new([integer, symbolic], false)], Length);
        // r = compare(a, b), -1/0/1 by rune value
        Add(registry, "compare", [new([integer, symbolic, symbolic], false)], Compare);
        // r = equals(a, b)
        Add(registry, "equals", [new([boolean, symbolic, symbolic], false)], EqualTo);
        // i = find(s, part), -1 if absent
        Add(registry, "find", [new([integer, symbolic, symbolic], false)], Find);
        // copy(dest, src[, n]), at most n runes
        Add(registry, "copy", [new([symbolic, symbolic], false), new([symbolic, symbolic, integer], false)], Copy);
        // append(dest, src)
        Add(registry, "append", [new([symbolic, symbolic], false)], Append);
        // write(dest, x), text as printed
        Add(registry, "write", [new([symbolic, integer], false), new([symbolic, modular], false), new([symbolic, fractional], false), new([symbolic, symbolic], false)], Write);
        // x = parse(s), whole string as literal or symbol name
        Add(registry, "parse", [new([integer, symbolic], false), new([modular, symbolic], false), new([fractional, symbolic], false), new([symbolic, symbolic], false)], Parse);
    }

    private static void Add(IDictionary<string, Symbol> registry, string name, ReadOnlySpan<Signature> signatures, SystemFunction.Handler handler)
    {
        registry[$"{Namespace}.{name}"] = new(SystemFunction.Create(signatures, handler));
    }

    private static void CopyRunes(LogicalMemory memory, LogicalAddress destination, LogicalAddress source, BigInteger count)
    {
        // Overlap copies old contents
        if(memory.GetDistance(source, destination) is { } ahead && !ahead.IsZero && ahead < count)
        {
            var last = count - 1;
            memory.CopyBlock(destination with { Index = destination.Index + last }, source with { Index = source.Index + last }, -count);
        }
        else
        {
            memory.CopyBlock(destination, source, count);
        }
        if(memory.Resolve<Symbol>(destination with { Index = destination.Index + count }) is { } end)
        {
            end.Value = Symbol.Null;
        }
    }

    private static void Length(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        memory.WriteNumber(arguments[0], memory.ReadRunes(arguments[1]).Length);
    }

    private static int CompareRunes(ReadOnlySequence<Symbol> a, ReadOnlySequence<Symbol> b)
    {
        var (first, second) = (new RuneReader(a), new RuneReader(b));
        while(true)
        {
            bool hasFirst = first.TryRead(out var x);
            bool hasSecond = second.TryRead(out var y);
            if(!hasFirst || !hasSecond)
            {
                // Prefix first
                return hasFirst.CompareTo(hasSecond);
            }
            if(x != y)
            {
                return x.Value < y.Value ? -1 : 1;
            }
        }
    }

    private static bool StartsWith(ReadOnlySequence<Symbol> text, ReadOnlySequence<Symbol> part)
    {
        var (textReader, partReader) = (new RuneReader(text), new RuneReader(part));
        while(partReader.TryRead(out var expected))
        {
            if(!textReader.TryRead(out var rune) || rune != expected)
            {
                return false;
            }
        }
        return true;
    }

    private static void Compare(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        memory.WriteNumber(arguments[0], CompareRunes(memory.ReadRunes(arguments[1]), memory.ReadRunes(arguments[2])));
    }

    private static void EqualTo(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        var (a, b) = (memory.ReadRunes(arguments[1]), memory.ReadRunes(arguments[2]));
        memory.WriteNumber(arguments[0], a.Length == b.Length && CompareRunes(a, b) == 0 ? 1 : 0);
    }

    private static void Find(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        var text = memory.ReadRunes(arguments[1]);
        var part = memory.ReadRunes(arguments[2]);
        for(long i = 0; i + part.Length <= text.Length; i++)
        {
            if(StartsWith(text.Slice(i), part))
            {
                memory.WriteNumber(arguments[0], i);
                return;
            }
        }
        memory.WriteNumber(arguments[0], -1);
    }

    private static void Copy(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        BigInteger count = memory.ReadRunes(arguments[1]).Length;
        if(overload == 1)
        {
            if(memory.ReadNumber(arguments[2], PrimitiveType.Integer) is not { Sign: >= 0 } limit)
            {
                return;
            }
            count = BigInteger.Min(count, limit);
        }
        CopyRunes(memory, arguments[0], arguments[1], count);
    }

    private static void Append(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        var destination = arguments[0];
        var end = memory.ReadRunes(destination).Length;
        CopyRunes(memory, destination with { Index = destination.Index + end }, arguments[1], memory.ReadRunes(arguments[1]).Length);
    }

    private static void Write(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        var source = arguments[1];
        string? text = source.PrimitiveType switch {
            PrimitiveType.Fractional => memory.Read<Fractional>(source)?.ToString(),
            PrimitiveType.Symbolic => memory.ReadTextOrName(source),
            _ => memory.ReadNumber(source, PrimitiveType.Integer)?.ToString(CultureInfo.InvariantCulture)
        };
        if(text is not null)
        {
            memory.WriteText(arguments[0], text);
        }
    }

    private static void Parse(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        var destination = arguments[0];
        var text = memory.ReadText(arguments[1]).AsSpan();
        if(destination.PrimitiveType == PrimitiveType.Symbolic)
        {
            if(!text.IsEmpty && memory.Resolve<Symbol>(destination) is { } symbol)
            {
                symbol.Value = SymbolFormatter.Parse(text);
            }
            return;
        }
        if(destination.PrimitiveType == PrimitiveType.Fractional)
        {
            if(Fractional.TryParse(text, out var fraction) && memory.Resolve<Fractional>(destination) is { } slot)
            {
                slot.Value = fraction;
            }
            return;
        }
        bool negative = text.StartsWith("-", StringComparison.Ordinal);
        if(BigInteger.TryParse(negative ? text[1..] : text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
        {
            memory.WriteNumber(destination, negative ? -value : value);
        }
    }
}
