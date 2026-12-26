using System;
using System.Collections.Generic;
using System.Numerics;
using RelicEngine.Memory;

namespace RelicEngine.Resources.Sources;

public abstract class SharedPageSource<TElement> : PageSource<TElement> where TElement : struct, IEquatable<TElement>
{
    readonly Dictionary<BigInteger, (TElement[] Page, int References)> pages = new();
    readonly HashSet<BigInteger> modified = new();

    protected abstract void Load(BigInteger pageId, Span<TElement> page);

    public sealed override TElement[] Create(Anchor anchor, BigInteger pageId)
    {
        lock(pages)
        {
            if(pages.TryGetValue(pageId, out var entry))
            {
                pages[pageId] = (entry.Page, entry.References + 1);
                return entry.Page;
            }
            var page = new TElement[PageSize];
            Load(pageId, page);
            pages[pageId] = (page, 1);
            return page;
        }
    }

    public override void Flush(Anchor anchor, BigInteger pageId, TElement[] page, int start, int length)
    {
        lock(pages)
        {
            modified.Add(pageId);
        }
    }

    public override IEnumerable<BigInteger> GetModifiedPages()
    {
        lock(pages)
        {
            return [.. modified];
        }
    }

    protected void Clear(BigInteger? start = null)
    {
        lock(pages)
        {
            foreach(var (pageId, (page, references)) in pages)
            {
                int offset = start is { } first ? (int)BigInteger.Clamp(first - pageId * PageSize, 0, PageSize) : 0;
                if(offset == PageSize)
                {
                    continue;
                }
                Array.Clear(page, offset, PageSize - offset);
                if(offset == 0)
                {
                    modified.Remove(pageId);
                    if(references == 0)
                    {
                        pages.Remove(pageId);
                    }
                }
            }
        }
    }

    public sealed override void Drop(Anchor anchor, BigInteger pageId, TElement[] page)
    {
        lock(pages)
        {
            if(!pages.TryGetValue(pageId, out var entry) || entry.Page != page)
            {
                throw new ArgumentException("The page was not created by this source.", nameof(page));
            }
            if(entry.References == 1 && !modified.Contains(pageId))
            {
                pages.Remove(pageId);
            }
            else
            {
                pages[pageId] = (page, entry.References - 1);
            }
        }
    }
}
