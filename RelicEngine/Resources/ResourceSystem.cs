using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace RelicEngine.Resources;

public abstract class ResourceSystem
{
    public abstract bool TryOpen(ResourcePath path, [MaybeNullWhen(false)] out Resource resource);
}

public class ResourceDictionary : ResourceSystem
{
    readonly Dictionary<string, Resource> resources = new(StringComparer.OrdinalIgnoreCase);

    public Resource this[string path] {
        get => resources[path];
        set => resources[path] = value;
    }

    public bool Remove(string path)
    {
        return resources.Remove(path);
    }

    public override bool TryOpen(ResourcePath path, [MaybeNullWhen(false)] out Resource resource)
    {
        if(!resources.TryGetValue(path.Path, out resource))
        {
            return false;
        }
        resource.Open();
        return true;
    }
}
