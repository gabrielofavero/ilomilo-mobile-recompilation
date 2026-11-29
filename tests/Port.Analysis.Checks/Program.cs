using Mono.Cecil;
using Mono.Cecil.Cil;
using Port.Analysis;

var temp = Directory.CreateTempSubdirectory("ilomilo-abi-");
try
{
    var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
    var trustedAssemblies = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
    var runtimeAssemblies = trustedAssemblies.Split(Path.PathSeparator)
        .Where(path => Path.GetDirectoryName(path) == runtime).Distinct();
    var desktop = Path.Combine(temp.FullName, "desktop.dll");
    var mobile = Path.Combine(temp.FullName, "mobile.dll");
    var consumer = Path.Combine(temp.FullName, "consumer.dll");
    var wrongScope = Path.Combine(temp.FullName, "wrong.dll");
    WriteTarget(desktop, "Fixture.Framework", mobile: false);
    WriteTarget(mobile, "Fixture.Framework", mobile: true);
    WriteTarget(wrongScope, "Fixture.Other", mobile: false);
    WriteConsumer(desktop, wrongScope, consumer);

    AbiIssue[] Audit(string assemblyPath)
    {
        using var catalog = new AssemblyCatalog(runtimeAssemblies);
        catalog.Read(assemblyPath);
        catalog.Read(wrongScope);
        var validator = new AbiValidator(catalog);
        validator.Check(consumer, "consumer.dll", catalog.Read(consumer));
        return validator.Issues.ToArray();
    }

    var desktopIssues = Audit(desktop);
    Require(desktopIssues.Length == 1 && Has(desktopIssues, "method", "WrongScope"),
        "Desktop fixture only rejects the same-named nested type from the wrong assembly", desktopIssues);
    var mobileIssues = Audit(mobile);
    Require(mobileIssues.Length == 5 && Has(mobileIssues, "method", "FromGeneric") &&
        Has(mobileIssues, "method", "TakeEnum") && Has(mobileIssues, "type-kind", "NestedEnum") &&
        Has(mobileIssues, "override", "OverrideMe") && Has(mobileIssues, "method", "WrongScope"),
        "Mobile fixture rejects generic arity, enum kind, virtual slot, and scoped signature differences", mobileIssues);
    Console.WriteLine("Authored DesktopGL/iOS ABI metadata fixtures passed.");
}
finally
{
    temp.Delete(recursive: true);
}

static bool Has(IEnumerable<AbiIssue> issues, string kind, string reference) =>
    issues.Any(i => i.Kind == kind && i.Reference.Contains(reference, StringComparison.Ordinal));

static void Require(bool condition, string message, AbiIssue[] issues)
{
    if (!condition)
        throw new InvalidOperationException(message + "\n" + string.Join("\n", issues.Select(i => i.ToString())));
}

static void WriteTarget(string path, string name, bool mobile)
{
    using var module = ModuleDefinition.CreateModule(name, ModuleKind.Dll);
    var parent = new TypeDefinition("Fixture", "Container", TypeAttributes.Public, module.TypeSystem.Object);
    module.Types.Add(parent);
    var nested = new TypeDefinition("", "NestedModel", TypeAttributes.NestedPublic, module.TypeSystem.Object);
    parent.NestedTypes.Add(nested);
    var enumBase = new TypeReference("System", "Enum", module, module.TypeSystem.CoreLibrary);
    var mode = new TypeDefinition("", "NestedEnum", TypeAttributes.NestedPublic | TypeAttributes.Sealed,
        mobile ? module.TypeSystem.Object : enumBase);
    if (!mobile)
        mode.Fields.Add(new FieldDefinition("value__", FieldAttributes.Public | FieldAttributes.SpecialName |
            FieldAttributes.RTSpecialName, module.TypeSystem.Byte));
    parent.NestedTypes.Add(mode);

    // The same method name exists in both builds, but its return type and arity differ.
    var factory = new MethodDefinition("FromGeneric", MethodAttributes.Public | MethodAttributes.Static,
        mobile ? module.TypeSystem.String : nested);
    factory.GenericParameters.Add(new GenericParameter("T", factory));
    if (mobile)
        factory.GenericParameters.Add(new GenericParameter("TExtra", factory));
    factory.Parameters.Add(new ParameterDefinition(factory.GenericParameters[0]));
    factory.Body.GetILProcessor().Emit(OpCodes.Ldnull);
    factory.Body.GetILProcessor().Emit(OpCodes.Ret);
    parent.Methods.Add(factory);

    var slotAttributes = MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot;
    var slot = new MethodDefinition("OverrideMe", mobile ? slotAttributes | MethodAttributes.Final : slotAttributes,
        module.TypeSystem.Void);
    slot.Body.GetILProcessor().Emit(OpCodes.Ret);
    parent.Methods.Add(slot);
    if (!mobile)
        AddSink(parent, "TakeEnum", mode);
    AddSink(parent, "WrongScope", nested);
    module.Write(path);
}

static void WriteConsumer(string framework, string wrongScope, string path)
{
    using var target = ModuleDefinition.ReadModule(framework);
    using var wrong = ModuleDefinition.ReadModule(wrongScope);
    using var module = ModuleDefinition.CreateModule("Fixture.Game", ModuleKind.Dll);
    var parent = target.GetType("Fixture.Container");
    var child = new TypeDefinition("Fixture", "Derived", TypeAttributes.Public, module.ImportReference(parent));
    module.Types.Add(child);

    var slot = new MethodDefinition("OverrideMe", MethodAttributes.Public | MethodAttributes.Virtual, module.TypeSystem.Void);
    slot.Body.GetILProcessor().Emit(OpCodes.Ret);
    child.Methods.Add(slot);

    var run = new MethodDefinition("Run", MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Void);
    child.Methods.Add(run);
    var writer = run.Body.GetILProcessor();
    var factory = new GenericInstanceMethod(module.ImportReference(parent.Methods.Single(m => m.Name == "FromGeneric")));
    factory.GenericArguments.Add(module.TypeSystem.Int32);
    writer.Emit(OpCodes.Ldc_I4_0);
    writer.Emit(OpCodes.Call, factory);
    writer.Emit(OpCodes.Pop);
    writer.Emit(OpCodes.Ldc_I4_0);
    writer.Emit(OpCodes.Call, module.ImportReference(parent.Methods.Single(m => m.Name == "TakeEnum")));
    var bad = new MethodReference("WrongScope", module.TypeSystem.Void, module.ImportReference(parent));
    bad.Parameters.Add(new ParameterDefinition(module.ImportReference(wrong.GetType("Fixture.Container/NestedModel"))));
    writer.Emit(OpCodes.Ldnull);
    writer.Emit(OpCodes.Call, bad);
    writer.Emit(OpCodes.Ret);
    module.Write(path);
}

static void AddSink(TypeDefinition owner, string name, TypeReference argument)
{
    var sink = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static, owner.Module.TypeSystem.Void);
    sink.Parameters.Add(new ParameterDefinition(argument));
    sink.Body.GetILProcessor().Emit(OpCodes.Ret);
    owner.Methods.Add(sink);
}
