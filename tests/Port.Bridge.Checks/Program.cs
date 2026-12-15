using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Devices.Sensors;
using Microsoft.Phone.Shell;
using Microsoft.Phone.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.GamerServices;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input.Touch;
using Port.Bridge;
using Port.Content;
using Port.Host;
using Port.Prepare;

CheckLifecycleAndMotion();
CheckOfflineServices();
CheckLocalLeaderboards();
CheckFullEdition();
CheckGraphicsAdapters();
CheckExpandedCanvas();
CheckOriginalTouchStates();
CheckMappedTouches();
CheckSaveStreams();
CheckStagedContent();
CheckSkyAtlas();
if (args.Length == 1)
{
    var loadedBridge = typeof(BridgeSession).Assembly.Location;
    var preparedBridge = Path.Combine(args[0], "Port.Bridge.dll");
    Require(SHA256.HashData(File.ReadAllBytes(loadedBridge)).SequenceEqual(
        SHA256.HashData(File.ReadAllBytes(preparedBridge))), "The prepared payload must use the tested DesktopGL bridge");
    Console.WriteLine($"Loaded {new PreparedAssemblies(args[0]).VerifyTypeLoading()} game types and five localization satellites.");
}
else if (args.Length != 0)
{
    throw new ArgumentException("Usage: Port.Bridge.Checks [prepared-payload]");
}
Console.WriteLine("DesktopGL bridge checks passed.");

static void CheckLifecycleAndMotion()
{
    using var session = new BridgeSession(hasAccelerometer: true);
    var phone = PhoneApplicationService.Current;
    var gameThread = Environment.CurrentManagedThreadId;
    var events = new List<string>();
    var samples = new List<(double X, double Y, double Z)>();
    phone.Launching += (_, _) => Record("launch");
    phone.Activated += (_, _) => Record("activate");
    phone.Deactivated += (_, _) =>
    {
        phone.State["fixture"] = 17;
        Record("deactivate");
    };
    phone.Closing += (_, _) => Record("close");

    using var accelerometer = new Accelerometer();
    Require(accelerometer.State == SensorState.Ready, "The available sensor must report Ready");
    accelerometer.ReadingChanged += (_, reading) =>
    {
        samples.Add((reading.X, reading.Y, reading.Z));
        Record("motion");
    };
    accelerometer.Start();
    accelerometer.Start();
    session.DispatchLifecycle(LifecycleEvent.Launch);
    RunOnWorker(() =>
    {
        session.PostAccelerometer(1, 2, 3);
        session.PostAccelerometer(-1, -2, -3);
        session.PostAccelerometer(double.NaN, 0, 0);
        RequireThrows<InvalidOperationException>(() => session.Pump(), "game thread");
    });
    Require(events.SequenceEqual(["launch"]), "Worker posts must wait for the game thread");
    session.Pump();
    session.PostAccelerometer(4, 5, 6);
    session.PostLifecycle(LifecycleEvent.Deactivate);
    session.Pump();
    session.PostAccelerometer(7, 8, 9);
    RunOnWorker(() => session.PostLifecycle(LifecycleEvent.Activate));
    session.Pump();
    Require(phone.StartupMode == StartupMode.Launch && (int)phone.State["fixture"] == 17,
        "Resuming the running process must preserve the launch mode and phone state");
    session.PostLifecycle(LifecycleEvent.Close);
    session.PostLifecycle(LifecycleEvent.Close);
    session.Pump();
    Require(events.SequenceEqual(["launch", "motion", "deactivate", "activate", "close"]),
        "Lifecycle transitions and motion must dispatch in order");
    Require(samples.SequenceEqual([(-1d, -2d, -3d)]), "Motion must coalesce and discard background samples");

    void Record(string name)
    {
        Require(Environment.CurrentManagedThreadId == gameThread, "Callbacks must use the game thread");
        events.Add(name);
    }
}

static void CheckOfflineServices()
{
    RequireThrows<InvalidOperationException>(() => _ = PhoneApplicationService.Current, "BridgeSession");
    using var session = new BridgeSession(startupMode: StartupMode.Activate);
    var phone = PhoneApplicationService.Current;
    var activated = false;
    phone.Activated += (_, _) => activated = true;
    session.DispatchLifecycle(LifecycleEvent.Activate);
    Require(activated && phone.StartupMode == StartupMode.Activate, "A restored session must start with activation");
    using var sensor = new Accelerometer();
    Require(sensor.State == SensorState.NotSupported, "A host with no motion source must report that state");
    RequireThrows<PlatformNotSupportedException>(sensor.Start, "Accelerometer.Start");
    RequireThrows<PlatformNotSupportedException>(() => _ = Guide.IsTrialMode, "offline edition");
    Guide.SimulateTrialMode = true;
    Require(Guide.IsTrialMode && !Guide.IsVisible, "Trial simulation and overlay visibility must be separate");
    Guide.SimulateTrialMode = false;
    RequireThrows<PlatformNotSupportedException>(() => _ = Guide.IsTrialMode, "offline edition");
    RequireThrows<PlatformNotSupportedException>(
        () => _ = LeaderboardReader.BeginRead(default, 0, 10, null!, null!), "Xbox network session");
    RequireThrows<PlatformNotSupportedException>(() => new EmailComposeTask().Show(), "email composer");
    RequireThrows<PlatformNotSupportedException>(() => new MarketplaceDetailTask().Show(), "Marketplace");
}

static void CheckLocalLeaderboards()
{
    var scores = new Dictionary<int, long> { [7] = 4321, [21] = 9876 };
    using var session = new BridgeSession
    {
        ReadLocalLeaderboardScore = mode => scores.TryGetValue(mode, out var score) ? score : null
    };
    var level = LeaderboardIdentity.Create(LeaderboardKey.Unknown, 7);
    var chapter = LeaderboardIdentity.Create(LeaderboardKey.Unknown, 21);
    var unplayed = LeaderboardIdentity.Create(LeaderboardKey.Unknown, 8);
    var gameThread = Environment.CurrentManagedThreadId;
    var context = new object();
    IAsyncResult? completed = null;

    var request = LeaderboardReader.BeginRead(level, null, 5, OnRead, context);
    Require(completed is null, "The leaderboard callback must wait until the next bridge update");
    session.Pump();
    Require(ReferenceEquals(request, completed) && ReferenceEquals(request.AsyncState, context),
        "The callback must receive its original request and context");
    var personal = LeaderboardReader.EndRead(request);
    Require(personal.TotalLeaderboardSize == 1 && personal.PageStart == 0 && personal.Entries.Count == 1,
        "A saved leaderboard must return one row on the first page");
    var player = personal.Entries[0];
    Require(player.Gamer.Gamertag == "Player" && (long)player.Columns["BestScore"] == 4321,
        "The original screen must receive the local player and BestScore column");
    Guide.ShowGamerCard(PlayerIndex.One, player.Gamer);

    var empty = LeaderboardReader.EndRead(LeaderboardReader.BeginRead(unplayed, 0, 5, OnRead, context));
    session.Pump();
    Require(completed is not null && ReferenceEquals(LeaderboardReader.EndRead(completed), empty) &&
        empty.TotalLeaderboardSize == 0 && empty.Entries.Count == 0,
        "A board without a saved score must complete with an empty result");

    scores[21] = 10000;
    var updated = LeaderboardReader.EndRead(LeaderboardReader.BeginRead(chapter, null, null, 5, null, null));
    Require((long)updated.Entries.Single().Columns["BestScore"] == 10000,
        "A fresh read must use the requested board's current score");

    var next = personal.BeginPageDown(OnRead, null);
    session.Pump();
    var laterPage = LeaderboardReader.EndRead(next);
    Require(ReferenceEquals(completed, next) && ReferenceEquals(next.AsyncState, context) &&
        laterPage.PageStart == 5 && laterPage.TotalLeaderboardSize == 1 && laterPage.Entries.Count == 0,
        "Paging must retain the original context and keep the single local row on its first page");
    var firstPage = LeaderboardReader.EndRead(laterPage.BeginPageUp(null, null));
    Require(firstPage.PageStart == 0 && firstPage.Entries.Count == 1, "Paging back must return the local row");

    void OnRead(IAsyncResult result)
    {
        Require(Environment.CurrentManagedThreadId == gameThread, "Leaderboard callbacks must use the game thread");
        completed = result;
    }
}

static void CheckFullEdition()
{
    using var session = new BridgeSession { OfflineTrial = false };
    Require(!Guide.IsTrialMode, "The offline full edition must open the original full-game progression");
    Guide.SimulateTrialMode = true;
    Require(Guide.IsTrialMode, "Explicit trial simulation must still take precedence");
}

static void CheckGraphicsAdapters()
{
    var matrix = Matrix.CreateScale(2, 3, 4) * Matrix.CreateTranslation(2, 0, 5);
    var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathHelper.PiOver2);
    FrameworkCompatibility.TransformMatrix(ref matrix, ref rotation, out matrix);
    Require(Vector3.Distance(Vector3.Transform(Vector3.UnitX, matrix), new Vector3(0, 4, 5)) < 0.00001f,
        "The quaternion rotation must follow the input transform and support aliased output");
    var bakedColor = new Color(36, 84, 0, 0);
    FrameworkCompatibility.FinishOpaqueVertexColor(ref bakedColor, 128);
    Require(bakedColor == new Color(36, 84, 128, 255),
        "Baked level vertices must keep their lighting colors and have opaque alpha");
    RequireThrows<NullReferenceException>(() => FrameworkCompatibility.BeginSprites(null!));
    RequireThrows<NullReferenceException>(() => FrameworkCompatibility.BeginSprites(null!, default, null));
}

static void CheckExpandedCanvas()
{
    var wide = GameCanvas.Fit(2620, 1200);
    var tablet = GameCanvas.Fit(1600, 1200);
    Require(wide == new GameCanvas(1048, 480) && wide.UiOrigin == new Vector2(124, 0),
        "The phone canvas should grow sideways around the original UI");
    Require(tablet == new GameCanvas(800, 600) && tablet.UiOrigin == new Vector2(0, 60),
        "The tablet canvas should grow vertically around the original UI");
    var original = Matrix.CreatePerspectiveFieldOfView(1, 800f / 480, 1, 300);
    var widened = wide.ExpandProjection(original);
    var raised = tablet.ExpandProjection(original);
    Require(MathF.Abs(widened.M11 * wide.Width - original.M11 * 800) < 0.001f &&
        widened.M22 == original.M22 && MathF.Abs(raised.M11 - original.M11) < 0.00001f &&
        MathF.Abs(raised.M22 * tablet.Height - original.M22 * 480) < 0.001f,
        "World scale must be preserved when the camera reveals more space");
    var squareProjection = Matrix.CreatePerspectiveFieldOfView(1, 1, 1, 300);
    var corrected = wide.ExpandProjection(squareProjection);
    Require(MathF.Abs(corrected.M11 * wide.Width - corrected.M22 * wide.Height) < 0.001f,
        "A front-facing circle such as the title logo must have the same scale on both axes");
    var menuProjection = Matrix.CreateOrthographic(GameCanvas.OriginalWidth, GameCanvas.OriginalHeight, 1, 2000);
    var menuPosition = new Vector3(-144, 60, -100);
    var originalViewport = new Viewport(0, 0, GameCanvas.OriginalWidth, GameCanvas.OriginalHeight);
    var originalPosition = originalViewport.Project(menuPosition, menuProjection, Matrix.Identity, Matrix.Identity);
    foreach (var canvas in new[] { wide, tablet })
    {
        var viewport = new Viewport(0, 0, canvas.Width, canvas.Height);
        var position = viewport.Project(menuPosition, canvas.ExpandProjection(menuProjection), Matrix.Identity,
            Matrix.Identity);
        Require(Vector3.Distance(position, originalPosition + new Vector3(canvas.UiOrigin, 0)) < 0.001f,
            "Menu models must follow the same centering as their sprites and touch targets");
    }
    Require(wide.PresentationScale(2620, 1200) == 2.5f && tablet.PresentationScale(1600, 1200) == 2f,
        "Both axes must use the same presentation scale");

    var phone = new Rectangle(0, 0, 2622, 1206);
    var landscapeSafeArea = new Rectangle(186, 0, 2250, 1146);
    var coveredBySystemUi = new Rectangle(186, 186, 2250, 960);
    var baseline = new GameDisplayAreas(landscapeSafeArea, landscapeSafeArea).ClipTo(phone);
    var overlay = new GameDisplayAreas(landscapeSafeArea, coveredBySystemUi).ClipTo(phone);
    Require(baseline.FitCanvas(phone) == new GameCanvas(1159, 533) &&
        overlay.FitCanvas(phone) == baseline.FitCanvas(phone) && overlay.Touch == coveredBySystemUi,
        "System UI can change the touchable area without zooming the landscape game out");
}

static void CheckOriginalTouchStates()
{
    var states = new[] { TouchLocationState.Invalid, TouchLocationState.Released,
        TouchLocationState.Pressed, TouchLocationState.Moved };
    for (var index = 0; index < states.Length; index++)
    {
        var touch = new TouchLocation(0, states[index], Vector2.Zero);
        Require((int)FrameworkCompatibility.GetOriginalTouchState(ref touch) == index,
            $"The game must receive the Windows Phone value for {states[index]}");
        Require(touch.State == states[index], "MonoGame must keep its own touch state");
    }
}

static void CheckMappedTouches()
{
    var safe = new Rectangle(160, 0, 2460, 1134);
    var canvas = GameCanvas.Fit(2620, 1200, safe);
    var scale = canvas.PresentationScale(2620, 1200);
    var origin = new Vector2((2620 - canvas.Width * scale) / 2, (1200 - canvas.Height * scale) / 2);
    Vector2 ToDisplay(Vector2 position) => position * 2.5f;
    Vector2 ToGame(Vector2 position) => (position - origin) / scale - canvas.UiOrigin;
    Vector2 ToTouch(Vector2 position) => (origin + (canvas.UiOrigin + position) * scale) / 2.5f;
    Require(ToDisplay(ToTouch(Vector2.Zero)).X >= safe.Left &&
        ToDisplay(ToTouch(new Vector2(800, 480))).Y <= safe.Bottom + 1,
        "The full original UI must fit inside the safe area");

    var input = new GameTouchInput();
    TouchCollection Map(params TouchLocation[] touches) => input.Map(new TouchCollection(touches), 7,
        ToDisplay, safe, ToGame);
    var left = new Vector2(100, 100);
    var right = new Vector2(700, 380);
    var pressed = Map(new TouchLocation(1, TouchLocationState.Pressed, ToTouch(left)),
        new TouchLocation(2, TouchLocationState.Pressed, ToTouch(right)),
        new TouchLocation(3, TouchLocationState.Pressed, new Vector2(20, 150)));
    Require(pressed.Count == 2 && Vector2.Distance(pressed[0].Position, left) < 0.01f &&
        Vector2.Distance(pressed[1].Position, right) < 0.01f,
        "High-DPI mapping must preserve both touch IDs and discard presses outside the safe area");
    var moved = Map(new TouchLocation(1, TouchLocationState.Moved, ToTouch(left + new Vector2(16, 8)),
        TouchLocationState.Pressed, ToTouch(left)));
    Require(moved[0].TryGetPreviousLocation(out var previous) &&
        Vector2.Distance(previous.Position, left) < 0.01f, "A drag must preserve the mapped previous position");
    Require(input.Cancel(7), "Focus loss must detect held contacts");
    var cancelled = Map(new TouchLocation(1, TouchLocationState.Moved, ToTouch(left)),
        new TouchLocation(2, TouchLocationState.Released, ToTouch(right)));
    Require(cancelled.Count == 2 && cancelled.All(touch =>
        touch.State == TouchLocationState.Released && touch.Position.X < 0 && touch.Position.Y < 0) &&
        Map(new TouchLocation(1, TouchLocationState.Released, ToTouch(left))).Count == 0,
        "The menu must receive one cancellation per ID and ignore stale native events");
}

static void CheckSaveStreams()
{
    var directory = Directory.CreateTempSubdirectory("ilomilo-saves-");
    try
    {
        var profile = Path.Combine(directory.FullName, "profile.imp");
        var logs = new List<string>();
        var legacy = new byte[4096];
        legacy[0] = 23;
        legacy[4] = 42;
        var updated = (byte[])legacy.Clone();
        updated[0] = 24;
        updated[4] = 17;
        var level = new byte[4096];
        level[0] = 2;
        using (var session = new BridgeSession { SaveDirectory = directory.FullName, Log = logs.Add })
        {
            Require(FrameworkCompatibility.OpenOriginalSave("profile.imp", true, out var empty) == 1 &&
                empty is null, "An absent profile must return the original missing-file result");
            File.WriteAllBytes(profile, legacy);
            Require(Read("profile.imp").SequenceEqual(legacy), "An existing raw profile must load without migration");
            Require(FrameworkCompatibility.OpenOriginalSave("profile.imp", false, out var interrupted) == 0,
                "The original profile opener must return a writable stream");
            // The original serializer can abandon a stream. Its partial bytes must never reach the active profile.
            interrupted!.Write(updated.AsSpan(0, 60));
            File.WriteAllText(profile + ".pending", "partial temporary file");
            Require(Read("profile.imp").SequenceEqual(legacy), "An incomplete write must leave the old bytes readable");
            using (var emptyWrite = OpenWrite("profile.imp")) { }
            Require(Read("profile.imp").SequenceEqual(legacy), "Closing an empty write must keep the old profile");
            using (var output = OpenWrite("profile.imp"))
                output.Write(updated);
            using (var output = OpenWrite("savegame.ims"))
                output.Write(level);
        }
        using (var session = new BridgeSession { SaveDirectory = directory.FullName, Log = logs.Add })
        {
            Require(Read("profile.imp").SequenceEqual(updated) && Read("savegame.ims").SequenceEqual(level),
                "A fresh session must reopen both saves with the original payload bytes");
            var corrupt = File.ReadAllBytes(profile);
            corrupt[^1] ^= 0xff;
            File.WriteAllBytes(profile, corrupt);
            Require(Read("profile.imp").SequenceEqual(legacy) && logs.Any(line => line.Contains("Recovered profile.imp")),
                "A bad digest must select the previous usable save");
            File.Delete(profile + ".previous");
            Require(FrameworkCompatibility.OpenOriginalSave("profile.imp", true, out var missing) == 1 &&
                missing is null, "An unrecoverable file must allow the game to load a fresh profile");
            RequireThrows<InvalidDataException>(
                () => FrameworkCompatibility.OpenOriginalSave("../profile.imp", true, out _), "save name");
        }

        File.WriteAllBytes(profile, legacy);
        var levelPath = Path.Combine(directory.FullName, "savegame.ims");
        File.Move(levelPath, levelPath + ".previous");
        var publicSaves = Path.Combine(directory.FullName, "Documents", "Saves");
        using (var session = new BridgeSession { SaveDirectory = publicSaves, Log = logs.Add })
        {
            session.MigrateSaves(directory.FullName);
            Require(Read("profile.imp").SequenceEqual(legacy) && Read("savegame.ims").SequenceEqual(level),
                "Migration must copy the raw profile and recover a legacy save from its backup");
            Require(File.ReadAllBytes(profile).SequenceEqual(legacy) && File.Exists(levelPath + ".previous"),
                "Migration must preserve the legacy files");

            var otherLegacy = directory.CreateSubdirectory("OtherLegacy").FullName;
            File.WriteAllBytes(Path.Combine(otherLegacy, "profile.imp"), updated);
            session.MigrateSaves(otherLegacy);
            Require(Read("profile.imp").SequenceEqual(legacy), "A valid transferred profile must win over a legacy profile");
        }
        File.Delete(Path.Combine(publicSaves, "profile.imp"));
        using (var session = new BridgeSession { SaveDirectory = publicSaves })
        {
            session.MigrateSaves(directory.FullName);
            Require(FrameworkCompatibility.OpenOriginalSave("profile.imp", true, out var deleted) == 1 &&
                deleted is null, "A later launch must respect removal of the public profile");
        }
    }
    finally
    {
        directory.Delete(recursive: true);
    }

    static Stream OpenWrite(string name)
    {
        Require(FrameworkCompatibility.OpenOriginalSave(name, false, out var output) == 0, $"Could not open {name}");
        return output!;
    }

    static byte[] Read(string name)
    {
        Require(FrameworkCompatibility.OpenOriginalSave(name, true, out var input) == 0, $"Could not open {name}");
        using (input)
        using (var output = new MemoryStream())
        {
            input!.CopyTo(output);
            return output.ToArray();
        }
    }
}

static void CheckStagedContent()
{
    var directory = Directory.CreateTempSubdirectory("ilomilo-stage-");
    try
    {
        var documents = Directory.CreateDirectory(Path.Combine(directory.FullName, "Documents")).FullName;
        var support = Directory.CreateDirectory(Path.Combine(directory.FullName, "Support")).FullName;
        var saves = Directory.CreateDirectory(Path.Combine(support, "Saves")).FullName;
        var profile = Path.Combine(saves, "profile.imp");
        File.WriteAllText(profile, "separate save");
        var configuration = Directory.CreateDirectory(Path.Combine(directory.FullName, "Preparation")).FullName;
        var importStarts = 0;
        StagedGame Open() => StagedGame.Open(documents, support, configuration, "ios", () => ("", "", []),
            (_, _) => throw new InvalidOperationException("The fixture should not convert audio."), ".m4a",
            () => StagedGame.OpenLegacy(support), onImportStarted: () => importStarts++);
        RequireThrows<FileNotFoundException>(() => Open(), "No game XAP found");
        Require(importStarts == 0, "A missing XAP should show instructions without reporting import progress");

        var fingerprint = new string('a', 64);
        var payload = Path.Combine(support, "GamePayload", fingerprint);
        var content = Directory.CreateDirectory(Path.Combine(payload, "Content")).FullName;
        foreach (var name in new[] { "WPGame.dll", "IloMilo.dll", "SkinnedModel.dll" })
            File.WriteAllText(Path.Combine(payload, name), "fixture");
        File.WriteAllText(Path.Combine(support, "GamePayload", "current"), fingerprint);
        File.WriteAllText(Path.Combine(content, "fixture.xnb"), "phone texture");

        var staged = Open();
        Require(staged.Payload == payload && !staged.FirstImport, "A legacy payload counts as an existing install");
        Require(importStarts == 0, "An existing payload should open without reporting import progress");
        var textures = EnhancedTextures.Inspect(documents, support, payload);
        Require(textures.PendingCount == 0 && textures.Content.Count == 0, "An unmapped payload uses its existing textures");

        var enhanced = new Dictionary<string, byte[]> { ["Content/fixture.xnb"] = "enhanced texture"u8.ToArray() };
        var services = new GameServiceContainer();
        using var baseManager = new ExactContentManager(services, content);
        using var contentManager = new ExactContentManager(services, content, enhanced, "Content/");
        using var payloadManager = new ExactContentManager(services, payload, enhanced);
        Require(Read(baseManager, "fixture.xnb") == "phone texture" &&
            Read(contentManager, "fixture.xnb") == "enhanced texture" &&
            Read(payloadManager, "Content/fixture.xnb") == "enhanced texture" &&
            File.ReadAllText(profile) == "separate save", "Both asset roots use the overlay with the save intact");

        File.WriteAllText(Path.Combine(configuration, "supported-versions.json"), $$$"""
            {"schemaVersion":1,"versions":[
                {"id":"fixture","xapSha256":"{{{fingerprint}}}","zipEntries":0,"assemblies":{},"satelliteAssemblies":{}}
            ]}
            """);
        File.WriteAllText(Path.Combine(documents, "Import.xap"), "unsupported XAP");
        RequireThrows<InvalidDataException>(() => Open(), "The XAP fingerprint is unsupported");
        Require(importStarts == 1, "A new XAP import attempt should report progress once");

        var cache = Path.Combine(support, "ImportedXap-v1");
        var cachedPayload = Path.Combine(cache, "payload");
        var cubemap = Path.Combine(cachedPayload, XapContent.Cubemap);
        Directory.CreateDirectory(Path.GetDirectoryName(cubemap)!);
        File.WriteAllText(cubemap, "cached cubemap");
        var audio = Directory.CreateDirectory(Path.Combine(cachedPayload, "Content", "audio"));
        File.WriteAllText(Path.Combine(audio.FullName, "title.m4a"), "cached music");
        File.WriteAllText(Path.Combine(cache, "receipt.json"), $$$"""
            {"version":"fixture","xapSha256":"{{{fingerprint}}}","appliedPatches":0,"hashes":{}}
            """);
        Require(Open().Source == "cached XAP" && importStarts == 1,
            "A cached XAP should open without reporting import progress even if Documents still contains a XAP");

        static string Read(ExactContentManager manager, string path)
        {
            using var reader = new StreamReader(manager.OpenFile(path));
            return reader.ReadToEnd();
        }
    }
    finally
    {
        directory.Delete(recursive: true);
    }
}

static void CheckSkyAtlas()
{
    const int faceSize = 8;
    const int width = 36;
    const int height = 16;
    const int blockBytes = 8;
    var cube = new byte[6 * 4 * blockBytes];
    // Two square faces have a black-to-white edge between block columns.
    SetBlock(cube, 1, 0xffff);
    SetBlock(cube, 3, 0xffff);
    SetBlock(cube, 5, 0xffff);
    SetBlock(cube, 7, 0xffff);
    for (var block = 8; block < 12; block++)
        SetBlock(cube, block, 0xf800);

    var atlas = new byte[width * height * 4];
    SkyAtlas.Pack(cube, faceSize, 1, [0, 9, 16, 24, 32, 40], atlas, width, height);
    Require(Red(4, 3) == 0 && Red(5, 3) > 0 && Red(5, 3) < Red(6, 3) &&
        Red(6, 3) < 255 && Red(7, 3) == 255, "A sky edge must interpolate across source block boundaries");
    Require(Red(18, 1) == 255 && Red(18, 6) == 0, "Sky face orientation must apply before resampling");
    Require(Red(22, 6) == 0 && Red(24, 6) == 255, "Sky sampling must stay inside each face's UV gutter");

    // The old packer mapped each three-column tile to block columns [0, 1, 1].
    var legacy = new byte[9 * 4 * blockBytes];
    foreach (var block in new[] { 1, 2, 3, 4, 5, 10, 11 })
        SetBlock(legacy, block, 0xffff);
    foreach (var block in new[] { 6, 7, 8, 15, 16, 17 })
        SetBlock(legacy, block, 0xf800);
    var repaired = new byte[atlas.Length];
    SkyAtlas.RepackLegacy(legacy, repaired, width, height);
    Require(atlas.SequenceEqual(repaired), "Legacy sky atlases must recover the same texels as a fresh donor import");

    byte Red(int x, int y) => atlas[(y * width + x) * 4];

    static void SetBlock(byte[] target, int block, ushort color) =>
        BinaryPrimitives.WriteUInt16LittleEndian(target.AsSpan(block * blockBytes), color);
}

static void RunOnWorker(Action action) => Task.Run(action).GetAwaiter().GetResult();

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static void RequireThrows<T>(Action action, string? messageFragment = null) where T : Exception
{
    try
    {
        action();
    }
    catch (T error) when (messageFragment is null || error.Message.Contains(messageFragment, StringComparison.Ordinal))
    {
        return;
    }
    throw new InvalidOperationException($"Expected {typeof(T).Name} with message fragment '{messageFragment}'.");
}
