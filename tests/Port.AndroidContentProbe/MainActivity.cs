using System.Text.Json;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using Microsoft.Xna.Framework;
using Port.Content;
using Port.Host;

namespace Port.AndroidContentProbe;

[Activity(Label = "ilomilo content probe", MainLauncher = true, Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize,
    ScreenOrientation = ScreenOrientation.SensorLandscape)]
public sealed class MainActivity : AndroidGameActivity
{
    private ContentProbeGame? probe;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        var files = FilesDir!.AbsolutePath;
        var report = Path.Combine(files, "content-probe.json");
        try
        {
            Android.Util.Log.Info("PortContentProbe", "Opening staged content");
            var fingerprint = File.ReadAllText(Path.Combine(files, "ContentProbe.sha256")).Trim();
            if (fingerprint.Length != 64 || !fingerprint.All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid staged archive fingerprint.");
            var payload = Path.Combine(files, "ContentProbe", fingerprint);
            var content = Path.Combine(payload, "Content");
            if (!Directory.Exists(content))
                throw new DirectoryNotFoundException("The verified content directory is missing.");

            AndroidFileSongReader.Register();
            probe = new(content, report, new PreparedAssemblies(payload), fingerprint, "4", PeakResidentBytes);
            SetContentView((View)probe.Services.GetService(typeof(View))!);
            Android.Util.Log.Info("PortContentProbe", "Starting MonoGame content probe");
            probe.Run();
        }
        catch (Exception error)
        {
            Android.Util.Log.Error("PortContentProbe", error.ToString());
            File.WriteAllText(report, JsonSerializer.Serialize(new { Error = error.ToString() }));
            var status = new TextView(this) { Text = "Stage the verified content and relaunch.", TextSize = 20 };
            status.SetPadding(24, 24, 24, 24);
            SetContentView(status);
        }
    }

    protected override void OnPause()
    {
        probe?.QueueInterruption("background");
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        probe?.QueueInterruption("foreground");
    }

    protected override void OnDestroy()
    {
        probe?.Dispose();
        probe = null;
        base.OnDestroy();
    }

    private static long PeakResidentBytes()
    {
        try
        {
            foreach (var line in File.ReadLines("/proc/self/status"))
            {
                if (line.StartsWith("VmHWM:", StringComparison.Ordinal) &&
                    long.TryParse(line.AsSpan(6).Trim().TrimEnd("kB").TrimEnd(), out var kibibytes))
                    return kibibytes * 1024;
            }
        }
        catch (IOException)
        {
            return 0;
        }
        return 0;
    }
}
