using System;
using System.IO;
using RelicEngine.Memory;

namespace RelicEngine.Resources;

public abstract class Resource
{
    int references;

    public abstract Typed<PageSource> Source { get; }

    public virtual bool IsSingleton => true;

    public virtual bool IsPersistent {
        get {
            foreach(var (_, source) in Source)
            {
                foreach(var _ in source.GetModifiedPages())
                {
                    return true;
                }
            }
            return false;
        }
    }

    public Resource Open()
    {
        if(references == 0)
        {
            Acquire();
        }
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

    protected virtual void Acquire()
    {

    }

    protected virtual void Release()
    {

    }

    protected internal virtual void Save(BinaryWriter writer)
    {

    }

    protected internal virtual void Load(BinaryReader reader)
    {

    }
}
