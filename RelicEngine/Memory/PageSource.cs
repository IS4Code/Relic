using System;
using System.Collections.Generic;
using System.Numerics;
using RelicEngine.Resources;
using RelicEngine.Resources.Sources;

namespace RelicEngine.Memory;

public abstract class PageSource
{
    public const int PageSize = 4096;

    public static readonly Typed<PageSource> Empty = new(
        PageSource<BigInteger>.Empty.Instance,
        PageSource<BigInteger>.Empty.Instance,
        PageSource<Fractional>.Empty.Instance,
        PageSource<Symbol>.Empty.Instance
    );

    public abstract BigInteger Extent { get; }

    public virtual IEnumerable<BigInteger> GetModifiedPages() => Array.Empty<BigInteger>();

    internal abstract bool CanBindTo(Block block);
    internal abstract void BindTo(Block block);
}

public abstract class PageSource<TElement> : PageSource where TElement : struct, IEquatable<TElement>
{
    public virtual TElement[] Create(Anchor anchor, BigInteger pageId)
    {
        return new TElement[PageSize];
    }

    public virtual void Sync(Anchor anchor, BigInteger pageId, TElement[] page, int start, int length)
    {

    }

    public virtual void Flush(Anchor anchor, BigInteger pageId, TElement[] page, int start, int length)
    {

    }

    public virtual void Drop(Anchor anchor, BigInteger pageId, TElement[] page)
    {

    }

    internal sealed override bool CanBindTo(Block block) => block is Block<TElement>;

    internal sealed override void BindTo(Block block)
    {
        ((Block<TElement>)block).Attach(this);
    }

    public sealed new class Empty : PageSource<TElement>, IResourceSource<TElement, Resource>
    {
        public static readonly Empty Instance = new();

        public override BigInteger Extent => BigInteger.Zero;

        private Empty()
        {

        }

        static PageSource<TElement> IResourceSource<TElement, Resource>.Create(Resource resource) => Instance;
    }
}
