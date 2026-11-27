using Foundation;
using UIKit;
using Port.Smoke;

namespace Port.IosGame;

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    private SmokeGame? game;

    public static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));

    public override void FinishedLaunching(UIApplication application)
    {
        var directory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        game = new SmokeGame(new SmokeOptions
        {
            Platform = "ios",
            ReportPath = Path.Combine(directory, "smoke-report.json"),
            CapturePath = Path.Combine(directory, "smoke.png")
        });
        game.Run();
    }

    public override void WillTerminate(UIApplication application)
    {
        game?.Dispose();
        game = null;
    }
}
