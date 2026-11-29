using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Microsoft.Xna.Framework.Content;
using Port.Host;

namespace Port.PayloadProbe;

internal static class PayloadProbeChecks
{
    public static object CheckFixture(string path)
    {
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        var type = assembly.GetType("Port.IlFixture.ImportedSample", throwOnError: true)!;
        var instance = Activator.CreateInstance(type, 21)!;
        var listType = typeof(List<>).MakeGenericType(type);
        var list = Activator.CreateInstance(listType)!;
        listType.GetMethod("Add")!.Invoke(list, [instance]);
        var value = listType.GetProperty("Item")!.GetValue(list, [0]);
        if ((int)type.GetMethod("Double")!.Invoke(value, null)! != 42)
            throw new InvalidDataException("The imported value type returned an unexpected result.");
        return new { Assembly = assembly.GetName().FullName, Sha256 = Hash(path), Result = 42 };
    }

    public static object CheckGame(string root)
    {
        var assemblies = new PreparedAssemblies(root);
        var typeCount = assemblies.VerifyTypeLoading();
        var template = assemblies.Skinning.GetType("SkinnedModel.LevelTemplate", throwOnError: true)!;
        var readerType = assemblies.Engine.GetType("IloMilo.LevelDataReader", throwOnError: true)!;
        if (Activator.CreateInstance(readerType) is not ContentTypeReader reader ||
            reader.TargetType != template || readerType.BaseType != typeof(ContentTypeReader<>).MakeGenericType(template))
            throw new InvalidDataException("The prepared level reader failed activation through MonoGame.");

        return new
        {
            TypeCount = typeCount,
            Reader = readerType.FullName,
            ReaderTarget = reader.TargetType.FullName,
            Hashes = new[] { assemblies.Entry, assemblies.Engine, assemblies.Skinning }.ToDictionary(
                assembly => assembly.GetName().Name!, assembly => Hash(Path.Combine(root, assembly.GetName().Name + ".dll")))
        };
    }

    public static ProbeResult Run(Func<object> check)
    {
        try
        {
            return new("passed", check());
        }
        catch (ReflectionTypeLoadException error)
        {
            return new("failed", Error: string.Join(Environment.NewLine, error.LoaderExceptions));
        }
        catch (Exception error)
        {
            return new("failed", Error: error.ToString());
        }
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public sealed record ProbeResult(string Status, object? Details = null, string? Error = null);
}
