using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Widget;
using Microsoft.Xna.Framework;
using Port.Bridge;
using static Port.PayloadProbe.PayloadProbeChecks;

namespace Port.AndroidPayloadProbe;

[Activity(Label = "ilomilo payload probe", MainLauncher = true, Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize)]
public sealed class MainActivity : Activity
{
    private const string FixtureName = "Port.IlFixture.dll";
    private static Task<string>? probe;

    protected override async void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        var status = new TextView(this) { Text = "Checking local payloads…", TextSize = 20 };
        status.SetPadding(24, 24, 24, 24);
        SetContentView(status);

        probe ??= Task.Run(() => RunProbe(FilesDir!.AbsolutePath));
        status.Text = await probe;
    }

    private string RunProbe(string files)
    {
        var fixture = Run(() =>
        {
            var path = Path.Combine(files, FixtureName);
            using (var asset = Assets!.Open(FixtureName))
            using (var output = File.Create(path))
                asset.CopyTo(output);
            return CheckFixture(path);
        });
        var payload = Path.Combine(files, "CompatibilityPayload");
        var game = Directory.Exists(payload) ? Run(() => CheckGame(payload)) : new("waiting");
        var report = new
        {
            Launch = Guid.NewGuid(),
            Runtime = RuntimeInformation.FrameworkDescription,
            OS = RuntimeInformation.OSDescription,
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            RuntimeIdentifier = RuntimeInformation.RuntimeIdentifier,
            RuntimeFeature.IsDynamicCodeSupported,
            RuntimeFeature.IsDynamicCodeCompiled,
            MonoGame = typeof(Game).Assembly.GetName().FullName,
            BridgeMvid = typeof(BridgeSession).Module.ModuleVersionId,
            Fixture = fixture,
            Game = game
        };
        var summary = $"Fixture · {fixture.Status}\nPrepared game code · {game.Status}";
        var reportPath = Path.Combine(files, "payload-probe.json");
        try
        {
            File.WriteAllText(reportPath + ".tmp", JsonSerializer.Serialize(report));
            File.Move(reportPath + ".tmp", reportPath, overwrite: true);
        }
        catch (IOException error)
        {
            summary += $"\nReport write failed · {error.Message}";
        }
        return summary;
    }
}
