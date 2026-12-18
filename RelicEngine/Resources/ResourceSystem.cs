using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using RelicEngine.Memory;

namespace RelicEngine.Resources;

public abstract class ResourceSystem
{
    public abstract bool TryOpen(ResourcePath path, [MaybeNullWhen(false)] out Resource resource);
}

public class StandardResources : ResourceSystem
{
    readonly Dictionary<string, Func<Resource?>> resources;

    public StandardResources(Execution.Environment environment)
    {
        resources = new(StringComparer.OrdinalIgnoreCase) {
            { "/dev/random", () => new RandomResource(PageSource.PageSize, environment.RandomFactory()) },
            { "/dev/screen", () => environment.GraphicsSystem?.Screen },
            { "/dev/kbd", () => environment.InputSystem?.Keyboard },
            { "/dev/waves", () => environment.AudioSystem?.Waves }
        };
    }

    public override bool TryOpen(ResourcePath path, [MaybeNullWhen(false)] out Resource resource)
    {
        if(!resources.TryGetValue(path.Path, out var factory) || factory() is not { } created)
        {
            resource = null;
            return false;
        }
        resource = created;
        resource.Open();
        return true;
    }
}

public class ResourceDictionary(Execution.Environment environment) : StandardResources(environment)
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
            return base.TryOpen(path, out resource);
        }
        resource.Open();
        return true;
    }
}
