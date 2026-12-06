using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;

namespace Port.Host;

internal sealed class PreparedAssemblies
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly string[] Names = ["SkinnedModel", "IloMilo", "WPGame"];
    private static readonly string[] Cultures = ["de-DE", "es-ES", "fr-FR", "it-IT", "sv-SE"];
    private readonly Assembly[] game;

    public PreparedAssemblies(string payload
#if ILOMILO_QUEST
        , Func<string, string>? adaptEngine = null
#endif
        )
    {
        game = Names.Select(name =>
        {
            var path = Path.GetFullPath(Path.Combine(payload, name + ".dll"));
#if ILOMILO_QUEST
            if (name == "IloMilo" && adaptEngine is not null)
                path = adaptEngine(path);
#endif
            return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        }).ToArray();
    }

    public Assembly Skinning => game[0];
    public Assembly Engine => game[1];
    public Assembly Entry => game[2];

    public int VerifyTypeLoading()
    {
        foreach (var reference in game.SelectMany(assembly => assembly.GetReferencedAssemblies()))
            AssemblyLoadContext.Default.LoadFromAssemblyName(reference);

        var entry = Entry.GetType("WPGame.Game1", throwOnError: true)!;
        if (!typeof(Game).IsAssignableFrom(entry) || entry.BaseType?.Assembly != Engine)
            throw new InvalidDataException("The entry type does not derive from the prepared engine and target MonoGame.");
        var types = game.SelectMany(assembly => assembly.GetTypes()).ToArray();
        foreach (var type in types)
        {
            _ = type.GetInterfaces();
            foreach (var field in type.GetFields(Declared))
                _ = field.FieldType;
            foreach (var property in type.GetProperties(Declared))
            {
                _ = property.PropertyType;
                _ = property.GetIndexParameters();
            }
            foreach (var @event in type.GetEvents(Declared))
                _ = @event.EventHandlerType;
            foreach (var method in type.GetMethods(Declared))
            {
                _ = method.ReturnType;
                _ = method.GetParameters();
            }
            foreach (var constructor in type.GetConstructors(Declared))
                _ = constructor.GetParameters();
        }

        foreach (var culture in Cultures)
        {
            var satellite = Engine.GetSatelliteAssembly(CultureInfo.GetCultureInfo(culture));
            if (satellite.GetName().CultureName != culture || satellite.GetManifestResourceNames().Length == 0)
                throw new InvalidDataException($"The {culture} satellite is missing its localized resources.");
        }
        return types.Length;
    }
}
