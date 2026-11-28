using System.Text.Json;
using Mono.Cecil;
using Port.Prepare;

if (args.Length != 3 || args[0] is not ("rewrite" or "abi-check"))
{
    Console.Error.WriteLine("Usage: prepare-cli <rewrite|abi-check> <request.json> <report.json>");
    return 2;
}

try
{
    var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
    var request = JsonSerializer.Deserialize<Request>(File.ReadAllText(args[1]), options)
        ?? throw new InvalidDataException("Empty preparation request");
    var plan = args[0] == "rewrite"
        ? JsonSerializer.Deserialize<PatchPlan>(File.ReadAllText(request.PatchPlan), options)
            ?? throw new InvalidDataException("Empty patch specification")
        : null;
    var report = AssemblyPreparation.Run(request.Original, request.Prepared, request.AssemblyPaths,
        request.FrameworkPath, request.RuntimePaths, request.BridgePath, request.ReaderTypes, plan, request.Platform);
    File.WriteAllText(args[2], JsonSerializer.Serialize(report, options) + "\n");
    return 0;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or BadImageFormatException
    or JsonException or ArgumentException or AssemblyResolutionException or NotSupportedException)
{
    Console.Error.WriteLine($"Assembly preparation failed: {ex.Message}");
    return 1;
}

internal sealed record Request(string Original, string Prepared, string[] AssemblyPaths,
    string FrameworkPath, string[] RuntimePaths, string BridgePath, string PatchPlan, ReaderType[] ReaderTypes,
    string? Platform);
