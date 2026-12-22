using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using RelicEngine.Memory;

namespace RelicEngine.Resources;

public abstract class ResourceSystem
{
    public abstract bool TryOpen(ResourcePath path, [MaybeNullWhen(false)] out Resource resource);
}

public class StandardResources : ResourceSystem
{
    public const string RandomPath = "/dev/random";
    public const string ScreenPath = "/dev/screen";
    public const string KeyboardPath = "/dev/kbd";
    public const string WavesPath = "/dev/waves";

    readonly Dictionary<string, Func<int, Resource?>> resources;

    public StandardResources(Execution.Environment environment)
    {
        resources = new(StringComparer.OrdinalIgnoreCase) {
            { RandomPath, peerId => peerId == 0 ? new RandomResource(PageSource.PageSize, new Xoshiro256Random(environment.RandomSeed)) : null },
            { ScreenPath, peerId => environment.GraphicsSystem?.GetScreen(peerId) },
            { KeyboardPath, peerId => environment.InputSystem?.GetKeyboard(peerId) },
            { WavesPath, peerId => environment.AudioSystem?.GetWaves(peerId) }
        };
    }

    // Device path with optional peer suffix, /0 if missing
    static (string Device, int PeerId) SplitPeer(string path)
    {
        int slash = path.LastIndexOf('/');
        if(slash > 0 && int.TryParse(path.AsSpan(slash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int peerId))
        {
            return (path.Substring(0, slash), peerId);
        }
        return (path, 0);
    }

    public override bool TryOpen(ResourcePath path, [MaybeNullWhen(false)] out Resource resource)
    {
        var (device, peerId) = SplitPeer(path.Path);
        if(!resources.TryGetValue(device, out var factory) || factory(peerId) is not { } created)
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
