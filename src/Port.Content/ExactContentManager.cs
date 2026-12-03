using Microsoft.Xna.Framework.Content;

namespace Port.Content;

internal sealed class ExactContentManager : ContentManager
{
    private readonly Dictionary<string, string> files;
    private readonly IReadOnlyDictionary<string, byte[]>? overrides;
    private readonly string overridePrefix;
    private readonly Action<string>? openedOverride;
    private readonly IReadOnlySet<string>? enhancedSongPaths;

    public ExactContentManager(IServiceProvider services, string root,
        IReadOnlyDictionary<string, byte[]>? overrides = null, string overridePrefix = "", Action<string>? openedOverride = null,
        IReadOnlySet<string>? enhancedSongPaths = null)
        : base(services, Path.GetFullPath(root))
    {
        this.overrides = overrides;
        this.overridePrefix = overridePrefix;
        this.openedOverride = openedOverride;
        this.enhancedSongPaths = enhancedSongPaths;
        files = Directory.EnumerateFiles(RootDirectory, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(RootDirectory, path).Replace('\\', '/'), StringComparer.Ordinal);
        if (files.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count)
            throw new InvalidDataException("Content paths collide under MonoGame's case-insensitive asset cache.");
    }

    public IEnumerable<string> Assets => files.Keys.Where(path => path.EndsWith(".xnb", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal).Select(path => path[..^4]);

    public IEnumerable<string> Sidecars => files.Keys.Where(path => !path.EndsWith(".xnb", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal);

    internal bool IsEnhancedSong(string path) => enhancedSongPaths?.Contains(path) == true;

    public Stream OpenFile(string path)
    {
        path = path.Replace('\\', '/');
        var key = overridePrefix + path;
        if (overrides?.TryGetValue(key, out var bytes) == true)
        {
            openedOverride?.Invoke(key);
            return new MemoryStream(bytes, writable: false);
        }
        if (!files.TryGetValue(path, out var file))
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
