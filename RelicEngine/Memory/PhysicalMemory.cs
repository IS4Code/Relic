using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace RelicEngine.Memory;

public abstract class PhysicalMemory
{
    internal abstract int PagesCount { get; }
}

public class PhysicalMemory<TElement>(Anchor anchor) : PhysicalMemory where TElement : struct, IEquatable<TElement>
{
    const int pageSize = PageSource.PageSize;
    static readonly BigInteger pageSizeBig = pageSize;
    static readonly TElement[] defaultPage = new TElement[pageSize];

    readonly Dictionary<BigInteger, TElement[]> pages = new();

    internal override int PagesCount => pages.Count;

    public PageSource<TElement>? Source { get; private set; }

    public void Attach(PageSource<TElement>? newSource)
    {
        if(Source is { } oldSource)
        {
            foreach(var (pageId, page) in pages)
            {
                oldSource.Drop(anchor, pageId, page);
            }
        }
        pages.Clear();
        Source = newSource;
    }

    public TElement Read(BigInteger index)
    {
        var pageId = PageIndex(index, out var offset);
        if(GetPage(pageId, false) is not { } page)
        {
            return default;
        }
        Source?.Sync(anchor, pageId, page, offset, 1);
        return page[offset];
    }

    public void Write(BigInteger index, TElement value)
    {
        var pageId = PageIndex(index, out var offset);
        if(GetPage(pageId, !value.Equals(default)) is not { } page)
        {
            // No-op
            return;
        }
        page[offset] = value;
        Source?.Flush(anchor, pageId, page, offset, 1);
    }

    public void Sync(BigInteger index, int length)
    {
        if(Source is not { } source)
        {
            return;
        }
        var pageId = PageIndex(index, out var offset);
        source.Sync(anchor, pageId, GetPage(pageId, true)!, offset, length);
    }

    public void Flush(BigInteger index, int length)
    {
        if(Source is not { } source)
        {
            return;
        }
        var pageId = PageIndex(index, out var offset);
        source.Flush(anchor, pageId, GetPage(pageId, true)!, offset, length);
    }

    public int GetPageOffset(BigInteger index)
    {
        PageIndex(index, out var offset);
        return offset;
    }

    public int GetPageRemainder(BigInteger index) => pageSize - GetPageOffset(index);

    public Span<TElement> GetSpan(BigInteger index, int length, bool create)
    {
        // Manual sync/flush necessary
        var pageId = PageIndex(index, out var offset);
        if(GetPage(pageId, create) is not { } page)
        {
            return default;
        }
        return page.AsSpan(offset, length);
    }

    public ReadOnlyMemory<TElement> GetMemory(BigInteger index, int length)
    {
        // Manual sync/flush necessary
        var pageId = PageIndex(index, out var offset);
        return (GetPage(pageId, false) ?? defaultPage).AsMemory(offset, length);
    }

    public IEnumerable<KeyValuePair<BigInteger, Memory<TElement>>> GetPages()
    {
        foreach(var (key, page) in pages)
        {
            yield return new(key, page.AsMemory());
        }
    }

    internal ReadOnlySpan<TElement> ReadPage(BigInteger pageId)
    {
        var page = GetPage(pageId, true)!;
        Source?.Sync(anchor, pageId, page, 0, pageSize);
        return page;
    }

    internal void RestorePage(BigInteger pageId, ReadOnlySpan<TElement> elements)
    {
        var page = GetPage(pageId, true)!;
        elements.CopyTo(page);
        Source?.Flush(anchor, pageId, page, 0, pageSize);
    }

    private TElement[]? GetPage(BigInteger pageId, bool createNew)
    {
        if(pages.TryGetValue(pageId, out var page))
        {
            return page;
        }
        if(Source is { } source)
        {
            page = source.Create(anchor, pageId);
            if(page.Length != pageSize)
            {
                throw new InvalidOperationException($"The page source must create pages of {pageSize} elements.");
            }
        }
        else if(createNew)
        {
            page = new TElement[pageSize];
        }
        else
        {
            return null;
        }
        pages[pageId] = page;
        return page;
    }

    private static BigInteger PageIndex(BigInteger index, out int pageIndex)
    {
        var pageId = BigInteger.DivRem(index, pageSizeBig, out var remainder);
        if(remainder.Sign < 0)
        {
            remainder += pageSizeBig;
            pageId--;
        }
        pageIndex = (int)remainder;
        return pageId;
    }
}
