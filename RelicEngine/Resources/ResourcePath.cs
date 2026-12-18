namespace RelicEngine.Resources;

public sealed class ResourcePath
{
    public string Path { get; }

    internal ResourcePath(string path)
    {
        Path = path;
    }

    public override string ToString()
    {
        return Path;
    }
}
