using System;
using RelicEngine.Memory;

namespace RelicEngine.Resources;

public abstract class Resource
{
    int references;

    public abstract Typed<PageSource> Source { get; }

    public Resource Open()
    {
        references++;
        return this;
    }

    public void Close()
    {
        if(references <= 0)
        {
            throw new InvalidOperationException("The resource is not open.");
        }
        if(--references == 0)
        {
            Release();
        }
    }

    protected virtual void Release()
    {

    }
}
