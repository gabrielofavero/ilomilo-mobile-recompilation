using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Microsoft.Xna.Framework;
using Port.Smoke;

namespace Port.AndroidGame;

[Activity(Label = "ilomilo smoke", MainLauncher = true, Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize,
    ScreenOrientation = ScreenOrientation.SensorLandscape)]
public sealed class MainActivity : AndroidGameActivity
{
    private SmokeGame? game;

    protected override void OnCreate(Bundle? bundle)
    {
        base.OnCreate(bundle);
        var options = new SmokeOptions
        {
            Platform = "android",
            ReportPath = Path.Combine(FilesDir!.AbsolutePath, "smoke-report.json"),
            CapturePath = Path.Combine(FilesDir.AbsolutePath, "smoke.png")
        };
        game = new SmokeGame(options);
        SetContentView((View)game.Services.GetService(typeof(View))!);
        game.Run();
    }

    protected override void OnDestroy()
    {
        game?.Dispose();
        game = null;
        base.OnDestroy();
    }
}
