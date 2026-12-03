using System.Reflection;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Media;

namespace Port.Content;

internal sealed class AndroidFileSongReader : ContentTypeReader<Song>
{
    private const string SerializedName = "Microsoft.Xna.Framework.Content.SongReader";

    // The pinned MonoGame reader uses this constructor to retain the XNB duration.
    private static readonly ConstructorInfo CreateSong = typeof(Song).GetConstructor(
        BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(string), typeof(int)], null)
        ?? throw new InvalidOperationException("The MonoGame Song constructor signature changed.");

    public static void Register()
    {
        // AddTypeCreator keeps the built-in factory when the serialized name already exists.
        var field = typeof(ContentTypeReaderManager).GetField("typeCreators",
            BindingFlags.Static | BindingFlags.NonPublic);
        var factories = field?.GetValue(null) as Dictionary<string, Func<ContentTypeReader>>
            ?? throw new InvalidOperationException("The MonoGame reader factory table changed.");
        factories[SerializedName] = () => new AndroidFileSongReader();
    }

    protected override Song Read(ContentReader input, Song existingInstance)
    {
        var filename = input.ReadString().Replace('\\', '/');
        var duration = input.ReadObject<int>();
        var root = input.ContentManager.RootDirectory;
        var directory = Path.GetDirectoryName(Path.Combine(root, input.AssetName))!;
        var path = Path.GetFullPath(Path.Combine(directory, filename));
        var relative = Path.GetRelativePath(root, path);
        var outsideContent = Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        if (duration <= 0 || (outsideContent &&
            !(input.ContentManager is ExactContentManager content && content.IsEnhancedSong(path))) || !File.Exists(path))
            throw new ContentLoadException($"Invalid local song for '{input.AssetName}'.");

        // Android MonoGame selects AssetManager for plain paths and MediaPlayer for file URIs.
        var uri = new UriBuilder(Uri.UriSchemeFile, string.Empty) { Path = path }.Uri.AbsoluteUri;
        return (Song)CreateSong.Invoke([uri, duration]);
    }
}
