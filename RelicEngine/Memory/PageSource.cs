using System;
using System.Numerics;

namespace RelicEngine.Memory;

public abstract class PageSource
{
    public const int PageSize = 4096;

    public static readonly Typed<PageSource> Empty = new(
        PageSource<BigInteger>.Empty,
        PageSource<BigInteger>.Empty,
        PageSource<Fractional>.Empty,
        PageSource<Symbol>.Empty
    );

    public abstract BigInteger Extent { get; }

    internal abstract bool CanBindTo(Block block);
    internal abstract void BindTo(Block block);
}

public abstract class PageSource<TElement> : PageSource where TElement : struct, IEquatable<TElement>
{
    public static readonly new PageSource<TElement> Empty = new EmptyImpl();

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

    sealed class EmptyImpl : PageSource<TElement>
    {
        public override BigInteger Extent => BigInteger.Zero;
    }
}
