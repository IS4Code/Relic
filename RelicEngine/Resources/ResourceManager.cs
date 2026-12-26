using System;
using System.Collections.Generic;
using System.Linq;

namespace RelicEngine.Resources;

public abstract class ResourceManager
{
    readonly Dictionary<string, Resource> resources = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<Resource, Registration> registrations = new(ReferenceEqualityComparer.Instance);

    internal ResourceManager()
    {

    }

    internal IEnumerable<Resource> RegisteredResources => registrations.Keys;

    internal IReadOnlyList<string> GetResourcePaths(Resource resource)
    {
        return registrations[resource].Paths;
    }

    private protected void RegisterResource(string path, Resource resource)
    {
        AddResourcePath(path, resource);
        registrations[resource].Bindings++;
    }

    internal void AddResourcePath(string path, Resource resource)
    {
        if(resource.IsSingleton)
        {
            if(!resources.TryGetValue(path, out var stored))
            {
                resources.Add(path, resource);
            }
            else if(stored != resource)
            {
                throw new InvalidOperationException($"Another resource is already stored under '{path}'.");
            }
        }
        if(!registrations.TryGetValue(resource, out var registration))
        {
            registrations.Add(resource, registration = new());
        }
        if(!registration.Paths.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            registration.Paths.Add(path);
        }
    }

    private protected void UnregisterResource(Resource resource)
    {
        var registration = registrations[resource];
        // Unmodified data can be opened again
        if(--registration.Bindings > 0 || resource.IsSingleton && resource.IsPersistent)
        {
            return;
        }
        registrations.Remove(resource);
        foreach(var path in registration.Paths)
        {
            if(resources.TryGetValue(path, out var stored) && stored == resource)
            {
                resources.Remove(path);
            }
        }
    }

    private protected void ClearResources()
    {
        resources.Clear();
        registrations.Clear();
    }

    sealed class Registration
    {
        public int Bindings;
        public readonly List<string> Paths = new();
    }
}
