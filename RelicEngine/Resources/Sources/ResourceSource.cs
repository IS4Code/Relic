using System;
using RelicEngine.Memory;

namespace RelicEngine.Resources.Sources;

public interface IResourceSource<TElement, in TResource> where TElement : struct, IEquatable<TElement> where TResource : Resource
{
    static abstract PageSource<TElement> Create(TResource resource);
}
