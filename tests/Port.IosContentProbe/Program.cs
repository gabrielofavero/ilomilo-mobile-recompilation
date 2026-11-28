using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AVFoundation;
using Foundation;
using Port.Host;
using Port.Content;
using UIKit;

namespace Port.IosContentProbe;

[Register("ContentProbeDelegate")]
public sealed class ContentProbeDelegate : UIApplicationDelegate
{
    private ContentProbeGame? game;
    private NSObject? interruption;

    public static void Main(string[] args) => UIApplication.Main(args, null, typeof(ContentProbeDelegate));

    public override void FinishedLaunching(UIApplication application)
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var report = Path.Combine(documents, "content-probe.json");
        var package = Path.Combine(documents, "ContentProbe.zip");
        try
        {
            using var input = File.OpenRead(package);
            var fingerprint = Convert.ToHexStringLower(SHA256.HashData(input));
            input.Position = 0;
            var support = NSFileManager.DefaultManager.GetUrls(NSSearchPathDirectory.ApplicationSupportDirectory,
                NSSearchPathDomain.User)[0].Path!;
            var packages = Path.Combine(support, "ContentProbe");
            var payload = Path.Combine(packages, fingerprint);
            if (!Directory.Exists(payload))
            {
                var staging = Path.Combine(packages, ".content-" + Guid.NewGuid().ToString("N"));
                try
                {
                    using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
                    archive.ExtractToDirectory(staging);
                    Directory.Move(staging, payload);
                }
                finally
                {
                    if (Directory.Exists(staging))
                        Directory.Delete(staging, recursive: true);
                }
            }
            var assemblies = new PreparedAssemblies(payload);
            var build = NSBundle.MainBundle.InfoDictionary?["CFBundleVersion"]?.ToString();
            game = new(Path.Combine(payload, "Content"), report, assemblies, fingerprint, build, PeakResidentBytes);
            interruption = NSNotificationCenter.DefaultCenter.AddObserver(AVAudioSession.InterruptionNotification,
                notification =>
                {
                    var details = notification.UserInfo?.ToString() ?? "";
                    BeginInvokeOnMainThread(() => game?.RecordInterruption("AVAudioSession " + details));
                });
            game.Run();
        }
        catch (Exception error)
        {
            File.WriteAllText(report, System.Text.Json.JsonSerializer.Serialize(new { Error = error.ToString() }));
            var controller = new UIViewController();
            controller.View!.BackgroundColor = UIColor.SystemBackground;
            controller.View.AddSubview(new UILabel(controller.View.Bounds)
            {
                Text = "Stage the local ContentProbe.zip and relaunch.",
                TextAlignment = UITextAlignment.Center,
                AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight
            });
#pragma warning disable CA1422
            Window = new UIWindow { RootViewController = controller };
#pragma warning restore CA1422
            Window.MakeKeyAndVisible();
        }
    }

    public override void DidEnterBackground(UIApplication application) => game?.RecordInterruption("background");

    public override void WillEnterForeground(UIApplication application) => game?.RecordInterruption("foreground");

    private static long PeakResidentBytes() => GetResourceUsage(0, out var usage) == 0 ? usage.MaxResidentBytes : 0;

    [DllImport("libSystem.B.dylib", EntryPoint = "getrusage")]
    private static extern int GetResourceUsage(int who, out ResourceUsage usage);

    // Darwin arm64 struct rusage starts with two 16-byte timevals, then fourteen longs.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct ResourceUsage
    {
        [FieldOffset(32)] public long MaxResidentBytes;
    }

    public override void WillTerminate(UIApplication application)
    {
        if (interruption is not null)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(interruption);
            interruption.Dispose();
        }
        game?.Dispose();
    }
}
