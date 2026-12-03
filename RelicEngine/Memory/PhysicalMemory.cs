using System;
using System.Collections.Generic;
using System.Numerics;

namespace RelicEngine.Memory;

public class PhysicalMemory<TElement> where TElement : struct, IEquatable<TElement>
{
    static readonly TElement defaultElement = default;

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
    }
}
