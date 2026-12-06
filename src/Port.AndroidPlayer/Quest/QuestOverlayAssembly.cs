using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Port.Bridge;

namespace Port.AndroidPlayer.Quest;

internal static class QuestOverlayAssembly
{
    // The source is the already verified, prepared engine. Keep its receipt and satellites
    // intact so a Build 3 installation can open the same import and saves.
    public static string Adapt(string source)
    {
        using var module = ModuleDefinition.ReadModule(source, new ReaderParameters { InMemory = true });
        var beginScreen = Hook(nameof(FrameworkCompatibility.BeginScreenUi));
        var beginMenu = Hook(nameof(FrameworkCompatibility.BeginMenuUi));
        var end = Hook(nameof(FrameworkCompatibility.EndUi));

        var draw = RequireMethod("IloMilo.GameEngine", "Draw", "Microsoft.Xna.Framework.GameTime");
        draw.Body.SimplifyMacros();
        var begins = Calls(draw, typeof(FrameworkCompatibility).FullName!, "BeginSprites", 3, expected: 10);
        var ends = Calls(draw, "Microsoft.Xna.Framework.Graphics.SpriteBatch", "End", 0, expected: 11);
        var finalComposite = Calls(draw, typeof(FrameworkCompatibility).FullName!, "BeginSprites", 1, expected: 1)[0];
        if (ends[^1].Offset <= finalComposite.Offset ||
            begins.Where((begin, i) => begin.Offset >= ends[i].Offset ||
                (i > 0 && begin.Offset <= ends[i - 1].Offset)).Any())
            throw new InvalidDataException("Quest overlay scopes do not match the original sprite batches.");
        var processor = draw.Body.GetILProcessor();
        for (var i = 0; i < begins.Length; i++)
        {
            BeforeCall(draw, processor, begins[i], beginScreen);
            processor.InsertAfter(ends[i], processor.Create(OpCodes.Call, end));
        }
        foreach (var name in new[] { "x", "o", "p" })
        foreach (var call in Calls(draw, "a.a.c", name, 0, expected: name == "p" ? 1 : 2))
        {
            BeforeCall(draw, processor, call, beginMenu);
            processor.InsertAfter(call, processor.Create(OpCodes.Call, end));
        }
        draw.Body.OptimizeMacros();

        var ortho = RequireMethod("a.as", "a", "a.as/c", "System.Single", "Microsoft.Xna.Framework.Matrix[]");
        ortho.Body.SimplifyMacros();
        Calls(ortho, typeof(FrameworkCompatibility).FullName!,
            "CreateWorldOrthographic", 4, expected: 2);
        var orthoProcessor = ortho.Body.GetILProcessor();
        orthoProcessor.InsertBefore(ortho.Body.Instructions[0], orthoProcessor.Create(OpCodes.Call, beginMenu));
        // Every return, including early exits, must restore the scene target.
        foreach (var ret in ortho.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
        {
            ret.OpCode = OpCodes.Call;
            ret.Operand = end;
            orthoProcessor.InsertAfter(ret, orthoProcessor.Create(OpCodes.Ret));
        }
        ortho.Body.OptimizeMacros();

        // The original rotated backbuffer can be rebound after an overlay. Preserve its color.
        var startup = RequireMethod("IloMilo.GameEngine", "j");
        foreach (var call in Calls(startup, "Microsoft.Xna.Framework.Graphics.RenderTarget2D", ".ctor", 6, expected: 2))
        {
            if (call.OpCode != OpCodes.Newobj)
                throw new InvalidDataException("The original game render target constructor has changed.");
            call.OpCode = OpCodes.Call;
            call.Operand = Hook(nameof(FrameworkCompatibility.CreatePreservedSceneTarget));
        }

        var destination = Path.Combine(Path.GetDirectoryName(source)!, ".quest-ui-IloMilo.dll");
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

        MethodReference Hook(string name) => module.ImportReference(
            typeof(FrameworkCompatibility).GetMethod(name) ?? throw new MissingMethodException(name));

        MethodDefinition RequireMethod(string type, string name, params string[] parameters) =>
            module.GetType(type)?.Methods.SingleOrDefault(method => method.HasBody && method.Name == name &&
                method.ReturnType.MetadataType == MetadataType.Void &&
                method.Parameters.Select(parameter => parameter.ParameterType.FullName).SequenceEqual(parameters))
            ?? throw new InvalidDataException($"The Quest overlay cannot find {type}.{name}.");
    }

    private static Instruction[] Calls(MethodDefinition method, string type, string name, int parameters, int expected)
    {
        var calls = method.Body.Instructions.Where(instruction =>
            instruction.Operand is MethodReference reference && reference.DeclaringType.FullName == type &&
            reference.Name == name && reference.Parameters.Count == parameters).ToArray();
        if (calls.Length != expected)
            throw new InvalidDataException($"The Quest overlay expected {expected} calls to {type}.{name} in {method.FullName}.");
        return calls;
    }

    private static void BeforeCall(MethodDefinition method, ILProcessor processor, Instruction call, MethodReference hook)
    {
        var prefix = processor.Create(OpCodes.Call, hook);
        foreach (var instruction in method.Body.Instructions)
        {
            if (ReferenceEquals(instruction.Operand, call))
                instruction.Operand = prefix;
            else if (instruction.Operand is Instruction[] targets)
                for (var i = 0; i < targets.Length; i++)
                    if (ReferenceEquals(targets[i], call))
                        targets[i] = prefix;
        }
        processor.InsertBefore(call, prefix);
    }
}
