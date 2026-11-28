using System.Reflection;
using Microsoft.Xna.Framework.Content;

namespace Port.Content;

internal static class OriginalLevelReader
{
    // This is the exact reader string serialized by the verified v1.2.0.0 XAP.
    private const string SerializedName = "IloMilo.LevelDataReader, IloMilo, Version=1.0.0.0, Culture=neutral";

    public static void Register(Assembly engine, Assembly skinning)
    {
        var type = engine.GetType("IloMilo.LevelDataReader", throwOnError: true)!;
        var template = skinning.GetType("SkinnedModel.LevelTemplate", throwOnError: true)!;
        if (type.BaseType != typeof(ContentTypeReader<>).MakeGenericType(template))
            throw new InvalidDataException("The level reader does not target the prepared level template.");
        var constructor = type.GetConstructor(Type.EmptyTypes)
            ?? throw new InvalidDataException("The original level reader has no public parameterless constructor.");
        ContentTypeReaderManager.AddTypeCreator(SerializedName, () => (ContentTypeReader)constructor.Invoke(null));
    }
}
