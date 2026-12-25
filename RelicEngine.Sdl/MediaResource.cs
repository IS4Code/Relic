using RelicEngine.Memory;
using RelicEngine.Resources;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace RelicEngine.Sdl;

public abstract class MediaResource : Resource
{
    protected abstract long Length { get; }

    BigInteger[]? activePages;
    IEnumerable<BigInteger> CreateActivePages()
    {
        for(long pageId = 0; pageId * PageSource.PageSize < Length; pageId++)
        {
            yield return pageId;
        }
    }

    protected IEnumerable<BigInteger> GetActivePages()
    {
        long count = (Length + PageSource.PageSize - 1) / PageSource.PageSize;
        if(activePages is null || activePages.Length != count)
        {
            activePages = CreateActivePages().ToArray();
        }
        return activePages;
    }
}
