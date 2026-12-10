#if ANDROID || IOS
using System.Reflection;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Port.Bridge;
using MethodAttributes = Mono.Cecil.MethodAttributes;
using ParameterAttributes = Mono.Cecil.ParameterAttributes;

namespace Port.Host;

internal static class MobileGameAssembly
{
    public const string SimulationUpdate = "UpdateSimulation";
    private const MethodAttributes Override = MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.HideBySig;

    public static string Adapt(string source)
    {
        using var module = ModuleDefinition.ReadModule(source, new ReaderParameters { InMemory = true });
        if (Path.GetFileName(source) == "WPGame.dll")
            AdaptEntry(module);
        else
        {
#if ILOMILO_QUEST
            // The Quest overlay's existing scope checks use the original Draw offsets.
            Port.AndroidPlayer.Quest.QuestOverlayAssembly.AdaptEngine(module);
#endif
            AdaptOptions(module);
            AdaptDrawTiming(module);
        }

        // Keep the verified payload and its localization satellites in the original directory.
        var destination = Path.Combine(Path.GetDirectoryName(source)!, ".mobile-" + Path.GetFileName(source));
        var temporary = destination + ".tmp";
        try
        {
            module.Write(temporary);
            File.Move(temporary, destination, overwrite: true);
            return destination;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void AdaptEntry(ModuleDefinition module)
    {
        var entry = module.GetType("WPGame.Game1")
            ?? throw new InvalidDataException("The mobile overlay cannot find the game entry.");
        var original = Require(module, entry.FullName, "Update", typeof(GameTime).FullName!);
        var frameUpdate = new MethodDefinition(original.Name, original.Attributes, original.ReturnType);
        frameUpdate.Parameters.Add(new ParameterDefinition("gameTime", ParameterAttributes.None,
            original.Parameters[0].ParameterType));
        original.Name = SimulationUpdate;
        original.Attributes = MethodAttributes.Private | MethodAttributes.HideBySig;
        entry.Methods.Add(frameUpdate);
        var update = frameUpdate.Body.GetILProcessor();
        update.Emit(OpCodes.Ldarg_1);
        update.Emit(OpCodes.Call, Hook(module, nameof(FrameworkCompatibility.UpdateOriginalFrame)));
        update.Emit(OpCodes.Ret);

        var begin = new MethodDefinition("BeginDraw", Override, module.TypeSystem.Boolean);
        entry.Methods.Add(begin);
        var draw = begin.Body.GetILProcessor();
        draw.Emit(OpCodes.Call, Hook(module, nameof(FrameworkCompatibility.BeginOriginalFrame)));
        draw.Emit(OpCodes.Ret);

#if ILOMILO_QUEST
        var endDraw = typeof(Game).GetMethod("EndDraw", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(typeof(Game).FullName, "EndDraw");
        var windowPresent = new MethodDefinition(endDraw.Name, Override, module.TypeSystem.Void);
        entry.Methods.Add(windowPresent);
        var present = windowPresent.Body.GetILProcessor();
        var done = present.Create(OpCodes.Ret);
        present.Emit(OpCodes.Ldarg_0);
        present.Emit(OpCodes.Call, Hook(module, nameof(FrameworkCompatibility.TryFinishImmersiveDraw)));
        present.Emit(OpCodes.Brtrue_S, done);
        present.Emit(OpCodes.Ldarg_0);
        present.Emit(OpCodes.Call, module.ImportReference(endDraw));
        present.Append(done);
#endif
    }

    private static void AdaptOptions(ModuleDefinition module)
    {
        const string options = "a.a.a.u";
        const string menu = "a.a.c";
        var load = Require(module, options, "s", "Microsoft.Xna.Framework.Content.ContentManager");
        var activate = Require(module, options, "u", "System.Boolean");
        var action = Require(module, options, "t", "a.a.d");
        var navigate = Require(module, menu, "k", "a.a.c/b");
        var originalActionName = Require(module, "a.a.d", "f");
        var activePage = module.GetType(menu).Fields.Single(field => field.Name == "i" && field.FieldType.FullName == "a.a.f");

        var init = load.Body.GetILProcessor();
        var last = load.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
        init.InsertBefore(last, init.Create(OpCodes.Ldarg_0));
        init.InsertBefore(last, init.Create(OpCodes.Call, Hook(module, nameof(FrameworkCompatibility.BuildOriginalOptions))));

        var activation = activate.Body.GetILProcessor();
        var first = activate.Body.Instructions[0];
        activation.InsertBefore(first, activation.Create(OpCodes.Ldarg_0));
        activation.InsertBefore(first,
            activation.Create(OpCodes.Call, Hook(module, nameof(FrameworkCompatibility.ResetOriginalOptions))));

        InjectHandled(action, Hook(module, nameof(FrameworkCompatibility.HandleOriginalOptionsAction)), il =>
            [il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldarg_1), il.Create(OpCodes.Callvirt, originalActionName)]);
        InjectHandled(navigate, Hook(module, nameof(FrameworkCompatibility.HandleOriginalOptionsBack)), il =>
            [il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, activePage), il.Create(OpCodes.Ldarg_1)]);
    }

    private static void InjectHandled(MethodDefinition method, MethodReference hook,
        Func<ILProcessor, Instruction[]> arguments)
    {
        var il = method.Body.GetILProcessor();
        var original = method.Body.Instructions[0];
        foreach (var argument in arguments(il))
            il.InsertBefore(original, argument);
        il.InsertBefore(original, il.Create(OpCodes.Call, hook));
        il.InsertBefore(original, il.Create(OpCodes.Brfalse_S, original));
        il.InsertBefore(original, il.Create(OpCodes.Ldc_I4_1));
        il.InsertBefore(original, il.Create(OpCodes.Ret));
    }

    private static void AdaptDrawTiming(ModuleDefinition module)
    {
        var prompt = Require(module, "a.cc", "a");
        var gameTime = Require(module, "IloMilo.GameEngine", "p");
        var seconds = Hook(module, nameof(FrameworkCompatibility.OriginalDrawElapsedSeconds));
        var reads = prompt.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Ldsfld &&
            instruction.Operand is FieldReference { FullName: "System.Single IloMilo.GameEngine::be" }).ToArray();
        if (reads.Length != 4)
            throw new InvalidDataException("The mobile overlay cannot find the tutorial prompt's timing reads.");
        prompt.Body.SimplifyMacros();
        var il = prompt.Body.GetILProcessor();
        foreach (var read in reads)
        {
            read.OpCode = OpCodes.Call;
            read.Operand = gameTime;
            il.InsertAfter(read, il.Create(OpCodes.Call, seconds));
        }
        prompt.Body.OptimizeMacros();
    }

    private static MethodReference Hook(ModuleDefinition module, string name) => module.ImportReference(
        typeof(FrameworkCompatibility).GetMethod(name) ?? throw new MissingMethodException(name));

    private static MethodDefinition Require(ModuleDefinition module, string type, string name, params string[] parameters) =>
        module.GetType(type)?.Methods.SingleOrDefault(method => method.HasBody && method.Name == name &&
            method.Parameters.Select(parameter => parameter.ParameterType.FullName).SequenceEqual(parameters))
        ?? throw new InvalidDataException($"The mobile overlay cannot find {type}.{name}.");
}
#endif
