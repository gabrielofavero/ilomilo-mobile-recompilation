using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using Foundation;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Port.Bridge;
using Port.Host;
using Port.Prepare;
using UIKit;

namespace Port.IosPayloadProbe;

[Register("PayloadProbeDelegate")]
public sealed class PayloadProbeDelegate : UIApplicationDelegate
{
    public override UIWindow? Window { get; set; }

    public static void Main(string[] args) => UIApplication.Main(args, null, typeof(PayloadProbeDelegate));

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        var controller = new UIViewController();
        controller.View!.BackgroundColor = UIColor.SystemBackground;
        var label = new UILabel
        {
            TranslatesAutoresizingMaskIntoConstraints = false,
            Text = "Checking local payloads…",
            TextAlignment = UITextAlignment.Center,
            Lines = 0
        };
        controller.View.AddSubview(label);
        var area = controller.View.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints([
            label.CenterYAnchor.ConstraintEqualTo(area.CenterYAnchor),
            label.LeadingAnchor.ConstraintEqualTo(area.LeadingAnchor, 24),
            label.TrailingAnchor.ConstraintEqualTo(area.TrailingAnchor, -24)
        ]);
        // The probe uses the application delegate lifecycle on its iOS 15+ targets.
#pragma warning disable CA1422
        Window = new UIWindow { RootViewController = controller };
#pragma warning restore CA1422
        Window.MakeKeyAndVisible();

        var bundle = NSBundle.MainBundle.BundlePath;
        var build = NSBundle.MainBundle.InfoDictionary?["CFBundleVersion"]?.ToString();
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var support = NSFileManager.DefaultManager.GetUrls(NSSearchPathDirectory.ApplicationSupportDirectory,
            NSSearchPathDomain.User)[0].Path!;
        _ = Task.Run(() => RunProbe(documents, support, bundle, build, label));
        return true;
    }

    private void RunProbe(string documents, string support, string bundle, string? build, UILabel label)
    {
        var fixture = Path.Combine(documents, "Port.IlFixture.dll");
        var macPayload = Path.Combine(documents, "CompatibilityPayload");
        var xap = Path.Combine(documents, "Import.xap");
        var configuration = Path.Combine(bundle, "Preparation");
        var destination = Path.Combine(support, "PayloadProbe", $"{build}-{typeof(XapAssemblyImport).Module.ModuleVersionId:N}");
        var fixtureCheck = File.Exists(fixture) ? Run(() => CheckFixture(fixture)) : new("waiting");
        var source = Directory.Exists(destination) ? "persisted-xap" : File.Exists(xap) ? "xap-import" :
            Directory.Exists(macPayload) ? "mac-prepared" : null;
        var gameCheck = source switch
        {
            "persisted-xap" => Run(() => CheckImportedGame(XapAssemblyImport.Open(destination, configuration))),
            "xap-import" => Run(() => CheckImportedGame(ImportXap(xap, destination, configuration, bundle))),
            "mac-prepared" => Run(() => CheckGame(macPayload)),
            _ => new("waiting")
        };
        var report = new
        {
            Launch = Guid.NewGuid(),
            Build = build,
            Runtime = RuntimeInformation.FrameworkDescription,
            OS = RuntimeInformation.OSDescription,
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            RuntimeIdentifier = RuntimeInformation.RuntimeIdentifier,
            RuntimeFeature.IsDynamicCodeSupported,
            RuntimeFeature.IsDynamicCodeCompiled,
            MonoGame = typeof(Game).Assembly.GetName().FullName,
            BridgeMvid = typeof(BridgeSession).Module.ModuleVersionId,
            Fixture = fixtureCheck,
            GameSource = source,
            Game = gameCheck
        };
        var reportPath = Path.Combine(documents, "payload-probe.json");
        var status = $"Fixture · {fixtureCheck.Status}\nPrepared game code · {gameCheck.Status}";
        try
        {
            File.WriteAllText(reportPath + ".tmp", JsonSerializer.Serialize(report));
            File.Move(reportPath + ".tmp", reportPath, overwrite: true);
        }
        catch (IOException error)
        {
            status += $"\nReport write failed · {error.Message}";
        }
        BeginInvokeOnMainThread(() => label.Text = status);
    }

    private static ImportedAssemblies ImportXap(string xap, string destination, string configuration, string bundle)
    {
        var runtimePaths = Directory.GetFiles(bundle, "*.dll").Where(path => Path.GetFileName(path) is
            "mscorlib.dll" or "netstandard.dll" or "System.dll" ||
            Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal) ||
            Path.GetFileName(path).StartsWith("Microsoft.", StringComparison.Ordinal)).ToArray();
        return XapAssemblyImport.Prepare(xap, destination, configuration, typeof(Game).Assembly.Location,
            typeof(BridgeSession).Assembly.Location, runtimePaths);
    }

    private static object CheckImportedGame(ImportedAssemblies imported) =>
        new { Import = imported.Receipt, Execution = CheckGame(imported.Payload) };

    private static object CheckFixture(string path)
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

    private static object CheckGame(string root)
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

    private static ProbeResult Run(Func<object> check)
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

    private sealed record ProbeResult(string Status, object? Details = null, string? Error = null);
}
