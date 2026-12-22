using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using RelicEngine.Execution;

namespace RelicEngine.Library;

public abstract class Namespace
{
    readonly Dictionary<string, SystemFunction> functions = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, SystemFunction> Functions => functions;

    public string Name { get; }

    protected Namespace(string name)
    {
        Name = name;
    }

    protected void Add(string name, ReadOnlySpan<Signature> signatures, SystemFunction.Handler handler)
    {
        functions.Add(name, SystemFunction.Create(GetQualifiedName(name), signatures, handler));
    }

    protected void Add(string name, SystemFunction.Handler handler)
    {
        functions.Add(name, SystemFunction.Create(GetQualifiedName(name), handler));
    }

    private string GetQualifiedName(string name) => Name.Length == 0 ? name : $"{Name}.{name}";

    static FrozenDictionary<string, Namespace>? _all;
    public static IReadOnlyDictionary<string, Namespace> All => _all ??= new Namespace[] {
        Global.Instance,
        Strings.Instance,
        Graphics.Instance,
        Environment.Instance
    }.ToFrozenDictionary(n => n.Name, StringComparer.OrdinalIgnoreCase);

    public static bool TryGetFunction(string qualifiedName, [MaybeNullWhen(false)] out SystemFunction function)
    {
        int separatorAt = qualifiedName.LastIndexOf('.');
        if(separatorAt == 0)
        {
            function = null;
            return false;
        }
        var namespaceName = separatorAt == -1 ? "" : qualifiedName.Substring(0, separatorAt);
        if(!All.TryGetValue(namespaceName, out var found))
        {
            function = null;
            return false;
        }
        return found.Functions.TryGetValue(qualifiedName.Substring(separatorAt + 1), out function);
    }
}
