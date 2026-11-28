using Microsoft.Xna.Framework.Content;

namespace Port.Content;

internal sealed class ExactContentManager : ContentManager
{
    private readonly Dictionary<string, string> files;

    public ExactContentManager(IServiceProvider services, string root) : base(services, Path.GetFullPath(root))
    {
        files = Directory.EnumerateFiles(RootDirectory, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(RootDirectory, path).Replace('\\', '/'), StringComparer.Ordinal);
        if (files.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count)
            throw new InvalidDataException("Content paths collide under MonoGame's case-insensitive asset cache.");
    }

    public IEnumerable<string> Assets => files.Keys.Where(path => path.EndsWith(".xnb", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal).Select(path => path[..^4]);

    public IEnumerable<string> Sidecars => files.Keys.Where(path => !path.EndsWith(".xnb", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal);

    public Stream OpenFile(string path)
    {
        if (!files.TryGetValue(path.Replace('\\', '/'), out var file))
            throw new FileNotFoundException($"No exact content path for '{path}'.");
        return File.OpenRead(file);
    }

    protected override Stream OpenStream(string assetName)
    {
        try
        {
            return OpenFile(assetName + ".xnb");
        }
        catch (IOException error)
        {
            throw new ContentLoadException($"Could not load the content asset '{assetName}'.", error);
        }
    }
}
