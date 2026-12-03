using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace RelicEngine;

static class Extensions
{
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
        if(source.Span.Overlaps(sourceSpan, out int offset))
        {
            return source.Slice(offset, sourceSpan.Length);
        }
        throw new ArgumentException("Span does not point within the source.", nameof(sourceSpan));
        //return sourceSpan.ToArray().AsMemory();
    }
}
