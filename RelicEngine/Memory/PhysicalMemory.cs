using System;
using System.Collections.Generic;
using System.Numerics;

namespace RelicEngine.Memory;

public class PhysicalMemory<TElement> where TElement : struct, IEquatable<TElement>
{
    static readonly TElement defaultElement = default;
    static readonly TElement[] defaultPage = new TElement[pageSize];

    readonly Dictionary<BigInteger, Page> pages = new();

    public ref TElement this[BigInteger index] {
        get {
            var pageId = PageIndex(index, out var pageIndex);
            if(!pages.TryGetValue(pageId, out var page))
            {
                pages[pageId] = page = new();
            }
            return ref page[pageIndex];
        }
    }

    public TElement Read(BigInteger index)
    {
        var pageId = PageIndex(index, out var pageIndex);
        if(!pages.TryGetValue(pageId, out var page))
        {
            return defaultElement;
        }
        return page[pageIndex];
    }

    public void Write(BigInteger index, TElement value)
    {
        var pageId = PageIndex(index, out var pageIndex);
        if(!pages.TryGetValue(pageId, out var page))
        {
            if(defaultElement.Equals(value))
            {
                // No-op
                return;
            }
            pages[pageId] = page = new();
        }
        page[pageIndex] = value;
    }

    const int pageSize = 4096;
    static readonly BigInteger pageSizeBig = pageSize;

    public int GetPageOffset(BigInteger index)
    {
        PageIndex(index, out var offset);
        return offset;
    }

    public int GetPageRemainder(BigInteger index) => pageSize - GetPageOffset(index);

    public Span<TElement> GetSpan(BigInteger index, int length, bool create)
    {
        var pageId = PageIndex(index, out var offset);
        if(!pages.TryGetValue(pageId, out var page))
        {
            if(!create)
            {
                return default;
            }
            pages[pageId] = page = new();
        }
        return page.Slice(offset, length);
    }

    public ReadOnlyMemory<TElement> GetMemory(BigInteger index, int length)
    {
        var pageId = PageIndex(index, out var offset);
        if(!pages.TryGetValue(pageId, out var page))
        {
            return defaultPage.AsMemory(offset, length);
        }
        return page.AsMemory(offset, length);
    }

    private BigInteger PageIndex(BigInteger index, out int pageIndex)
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

    sealed class Page
    {
        readonly TElement[] storage = new TElement[pageSize];

        public ref TElement this[int index] => ref storage[index];

        public Span<TElement> Slice(int start, int length) => storage.AsSpan(start, length);

        public ReadOnlyMemory<TElement> AsMemory(int start, int length) => storage.AsMemory(start, length);
    }
}
