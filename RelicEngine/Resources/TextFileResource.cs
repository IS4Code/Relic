using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using RelicEngine.Memory;
using RelicEngine.Resources.Sources;

namespace RelicEngine.Resources;

public abstract class TextFileResource : FileResource
{
    const int bufferSize = 4 * PageSource.PageSize;

    // Byte offset of each page's first rune
    readonly List<long> checkpoints = new();

    public BigInteger RuneCount { get; private set; }

    protected TextFileResource(string path) : base(path)
    {
        Source = PageSource.Empty with {
            Symbolic = new RuneSource(this)
        };
    }

    public sealed override Typed<PageSource> Source { get; }

    protected abstract int MaxRuneLength { get; }

    protected abstract OperationStatus Decode(ReadOnlySpan<byte> bytes, out Rune rune, out int consumed);

    protected virtual int GetPreambleLength(ReadOnlySpan<byte> start)
    {
        return 0;
    }

    protected override void Acquire()
    {
        base.Acquire();
        checkpoints.Clear();
        RuneCount = 0;

        Span<byte> start = stackalloc byte[16];
        long offset = GetPreambleLength(start.Slice(0, Read(0, start)));
        var runes = ArrayPool<Rune>.Shared.Rent(PageSource.PageSize);
        try
        {
            int count;
            do
            {
                var pageStart = offset;
                count = DecodeRunes(ref offset, runes.AsSpan(0, PageSource.PageSize));
                if(count > 0)
                {
                    checkpoints.Add(pageStart);
                    RuneCount += count;
                }
            }
            while(count == PageSource.PageSize);
        }
        finally
        {
            ArrayPool<Rune>.Shared.Return(runes);
        }
    }

    private int DecodeRunes(ref long offset, Span<Rune> output)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            int count = 0, start = 0, filled = 0;
            bool end = false;
            while(count < output.Length)
            {
                if(filled - start < MaxRuneLength && !end)
                {
                    // Keep the unread rest and refill
                    buffer.AsSpan(start, filled - start).CopyTo(buffer);
                    offset += start;
                    filled -= start;
                    start = 0;
                    var space = buffer.AsSpan(filled, bufferSize - filled);
                    var read = Read(offset + filled, space);
                    end = read < space.Length;
                    filled += read;
                }
                if(start == filled)
                {
                    break;
                }
                var status = Decode(buffer.AsSpan(start, filled - start), out var rune, out var consumed);
                // Incomplete sequence only at the end
                output[count++] = status == OperationStatus.Done ? rune : Rune.ReplacementChar;
                start += Math.Max(consumed, 1);
            }
            offset += start;
            return count;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    sealed class RuneSource(TextFileResource resource) : SharedPageSource<Symbol>
    {
        public override BigInteger Extent => resource.RuneCount;

        protected override void Load(BigInteger pageId, Span<Symbol> page)
        {
            if(pageId.Sign < 0 || pageId >= resource.checkpoints.Count)
            {
                return;
            }
            var offset = resource.checkpoints[(int)pageId];
            var runes = ArrayPool<Rune>.Shared.Rent(PageSize);
            try
            {
                var count = resource.DecodeRunes(ref offset, runes.AsSpan(0, PageSize));
                ((ReadOnlySpan<Rune>)runes.AsSpan(0, count)).ConvertTo(page);
            }
            finally
            {
                ArrayPool<Rune>.Shared.Return(runes);
            }
        }
    }
}
