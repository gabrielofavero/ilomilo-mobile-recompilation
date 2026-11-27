using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Port.Smoke;

internal sealed class SmokeOptions
{
    public string Platform { get; init; } = "desktopgl";
    public string? ReportPath { get; init; }
    public string? CapturePath { get; init; }
    public int? FrameLimit { get; init; }

    public static SmokeOptions Parse(string[] args)
    {
        string? report = null;
        string? capture = null;
        int? frames = null;

        for (int i = 0; i < args.Length; i += 2)
        {
            if (i + 1 == args.Length)
                throw new ArgumentException($"Missing value for {args[i]}.");

            switch (args[i])
            {
                case "--report": report = Path.GetFullPath(args[i + 1]); break;
                case "--capture": capture = Path.GetFullPath(args[i + 1]); break;
                case "--frames" when int.TryParse(args[i + 1], out int count) && count >= 2:
                    frames = count;
                    break;
                default: throw new ArgumentException($"Invalid option or value for {args[i]}.");
            }
        }

        return new SmokeOptions { ReportPath = report, CapturePath = capture, FrameLimit = frames };
    }
}

internal sealed class SmokeGame : Game
{
    private const int Width = 480;
    private const int Height = 270;
    private const int SampleRate = 22050;
    private static readonly Color Background = new(16, 24, 48);
    private static readonly Color Orange = new(235, 112, 46);
    private static readonly Color Cream = new(255, 221, 157);
    private static readonly short[] Indices = [0, 1, 2, 1, 3, 2, 2, 3, 4, 3, 5, 4];

    private readonly SmokeOptions options;
    private readonly Action<SmokeGame>? requestExit;
    private readonly SkinVertex[] vertices =
    [
        new(new(-56, 67, 0), 0), new(new(56, 67, 0), 0),
        new(new(-68, 0, 0), 0.5f), new(new(68, 0, 0), 0.5f),
        new(new(-48, -67, 0), 1), new(new(48, -67, 0), 1)
    ];
    private readonly Matrix[] bones = [Matrix.Identity, Matrix.Identity];
    private SpriteBatch? batch;
    private RenderTarget2D? scene;
    private Texture2D? checker;
    private Texture2D? skinTexture;
    private SkinnedEffect? skin;
    private SoundEffect? tone;
    private SoundEffectInstance? voice;
    private string? graphicsError;
    private string? audioError;
    private bool spriteVerified;
    private bool skinVerified;
    private bool audioPlayingObserved;
    private bool previousDesktopPress;
    private int frames;
    private int touchPresses;
    private int desktopPresses;
    private int toneRequests;
    private double feedbackUntil;

    public SmokeGame(SmokeOptions options, Action<SmokeGame>? requestExit = null)
    {
        this.options = options;
        this.requestExit = requestExit;
        _ = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = Width * 2,
            PreferredBackBufferHeight = Height * 2,
            SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight
        };
        Window.Title = "ilomilo smoke";
        IsMouseVisible = options.Platform == "desktopgl";
    }

    public bool ValidationFailed => graphicsError is not null || audioError is not null ||
        !spriteVerified || !skinVerified || !audioPlayingObserved;

    protected override void LoadContent()
    {
        batch = new SpriteBatch(GraphicsDevice);
        scene = new RenderTarget2D(GraphicsDevice, Width, Height);
        checker = new Texture2D(GraphicsDevice, 32, 32);
        var pixels = new Color[32 * 32];
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
            pixels[y * 32 + x] = (x / 8 + y / 8) % 2 == 0 ? Orange : Cream;
        checker.SetData(pixels);

        skinTexture = new Texture2D(GraphicsDevice, 1, 1);
        skinTexture.SetData(new[] { Color.White });
        skin = new SkinnedEffect(GraphicsDevice)
        {
            Texture = skinTexture,
            World = Matrix.CreateTranslation(340, 135, 0),
            View = Matrix.CreateLookAt(new Vector3(0, 0, 4), Vector3.Zero, Vector3.Up),
            Projection = Matrix.CreateOrthographicOffCenter(0, Width, Height, 0, 1, 10),
            WeightsPerVertex = 2,
            AmbientLightColor = new Vector3(0.15f, 0.80f, 0.45f)
        };
        skin.DirectionalLight0.Enabled = false;
    }

    protected override void Update(GameTime gameTime)
    {
        if (options.FrameLimit is int limit && frames >= limit)
        {
            WriteReport();
            requestExit?.Invoke(this);
            return;
        }

        bool input = false;
        if (options.Platform == "desktopgl")
        {
            var keyboard = Keyboard.GetState();
            if (keyboard.IsKeyDown(Keys.Escape))
                requestExit?.Invoke(this);

            bool down = keyboard.IsKeyDown(Keys.Space) || Mouse.GetState().LeftButton == ButtonState.Pressed;
            input = down && !previousDesktopPress;
            previousDesktopPress = down;
            if (input)
                desktopPresses++;
        }
        else
        {
            foreach (var touch in TouchPanel.GetState())
            {
                if (touch.State != TouchLocationState.Pressed)
                    continue;
                touchPresses++;
                input = true;
            }
        }

        if (input)
            feedbackUntil = gameTime.TotalGameTime.TotalSeconds + 0.35;

        if (input || (frames > 0 && toneRequests == 0))
        {
            PlayTone();
            WriteReport();
        }

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.SetRenderTarget(scene);
        GraphicsDevice.Clear(Background);
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.DepthStencilState = DepthStencilState.None;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;

        bones[1] = Matrix.CreateRotationZ(0.35f * MathF.Sin((float)gameTime.TotalGameTime.TotalSeconds * 2));
        skin!.SetBoneTransforms(bones);
        foreach (var pass in skin.CurrentTechnique.Passes)
        {
            pass.Apply();
            GraphicsDevice.DrawUserIndexedPrimitives(
                PrimitiveType.TriangleList, vertices, 0, vertices.Length, Indices, 0, Indices.Length / 3);
        }

        batch!.Begin(samplerState: SamplerState.PointClamp);
        bool pressed = gameTime.TotalGameTime.TotalSeconds < feedbackUntil;
        batch.Draw(checker, new Rectangle(52, 63, 144, 144), pressed ? Color.LightBlue : Color.White);
        batch.End();

        GraphicsDevice.SetRenderTarget(null);
        GraphicsDevice.Clear(Color.Black);
        var viewport = GraphicsDevice.Viewport;
        float scale = Math.Min((float)viewport.Width / Width, (float)viewport.Height / Height);
        int width = (int)(Width * scale);
        int height = (int)(Height * scale);
        var destination = new Rectangle((viewport.Width - width) / 2, (viewport.Height - height) / 2, width, height);
        batch.Begin(samplerState: SamplerState.PointClamp);
        batch.Draw(scene!, destination, Color.White);
        batch.End();

        if (++frames == 1)
        {
            VerifyScene(scene!);
            WriteReport();
        }

        base.Draw(gameTime);
    }

    private void VerifyScene(RenderTarget2D target)
    {
        try
        {
            var pixels = new Color[Width * Height];
            target.GetData(pixels);
            // Count both authored shapes, independent of readback row order and skin pose.
            spriteVerified = pixels.Count(pixel => pixel.R > 175 && pixel.G > 70 && pixel.G < 170 && pixel.B < 100) > 5000;
            skinVerified = pixels.Count(pixel => pixel.G > 130 && pixel.R < 100 && pixel.B < pixel.G) > 5000;
            if (options.CapturePath is { } path)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var output = File.Create(path);
                target.SaveAsPng(output, Width, Height);
            }
        }
        catch (Exception error)
        {
            graphicsError = error.Message;
        }
    }

    private void PlayTone()
    {
        toneRequests++;
        try
        {
            if (voice is null)
            {
                var pcm = new byte[SampleRate / 5 * sizeof(short)];
                for (int i = 0; i < pcm.Length / 2; i++)
                {
                    float envelope = MathF.Sin(MathF.PI * i / (pcm.Length / 2));
                    short sample = (short)(4500 * envelope * MathF.Sin(MathF.Tau * 440 * i / SampleRate));
                    System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), sample);
                }
                tone = new SoundEffect(pcm, SampleRate, AudioChannels.Mono);
                voice = tone.CreateInstance();
            }

            voice.Stop();
            voice.Play();
            audioPlayingObserved |= voice.State == SoundState.Playing;
        }
        catch (Exception error)
        {
            audioError = error.Message;
        }
    }

    private void WriteReport()
    {
        if (options.ReportPath is not { } path)
            return;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        using (var file = File.Create(temporary))
        using (var json = new Utf8JsonWriter(file, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("platform", options.Platform);
            json.WriteString("os", RuntimeInformation.OSDescription);
            json.WriteString("architecture", RuntimeInformation.ProcessArchitecture.ToString());
            json.WriteString("framework", typeof(Game).Assembly.GetName().Version?.ToString());
            json.WriteNumber("framesDrawn", frames);
            json.WriteBoolean("texturedSpriteVerified", spriteVerified);
            json.WriteBoolean("skinnedMeshVerified", skinVerified);
            json.WriteNumber("touchPresses", touchPresses);
            json.WriteNumber("desktopPresses", desktopPresses);
            json.WriteNumber("toneRequests", toneRequests);
            json.WriteBoolean("audioPlayingObserved", audioPlayingObserved);
            json.WriteString("graphicsError", graphicsError);
            json.WriteString("audioError", audioError);
            json.WriteEndObject();
        }
        File.Move(temporary, path, overwrite: true);
        Console.WriteLine($"Smoke report: {path}");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            voice?.Dispose();
            tone?.Dispose();
            skin?.Dispose();
            skinTexture?.Dispose();
            checker?.Dispose();
            scene?.Dispose();
            batch?.Dispose();
        }
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct SkinVertex(Vector3 position, float secondBoneWeight) : IVertexType
    {
        private static readonly VertexDeclaration Declaration = new(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
            new VertexElement(24, VertexElementFormat.Byte4, VertexElementUsage.BlendIndices, 0),
            new VertexElement(28, VertexElementFormat.Vector4, VertexElementUsage.BlendWeight, 0),
            new VertexElement(44, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0));

        private readonly Vector3 position = position;
        private readonly Vector3 normal = Vector3.UnitZ;
        private readonly Byte4 blendIndices = new(0, 1, 0, 0);
        private readonly Vector4 blendWeights = new(1 - secondBoneWeight, secondBoneWeight, 0, 0);
        private readonly Vector2 uv = new(0.5f, 0.5f);

        VertexDeclaration IVertexType.VertexDeclaration => Declaration;
    }
}
