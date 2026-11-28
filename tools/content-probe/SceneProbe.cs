using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Port.Content;

internal sealed class SceneProbe : IDisposable
{
    private const int Width = 480;
    private const int Height = 270;
    private static readonly Color Background = new(24, 38, 58);
    private readonly ExactContentManager assets;
    private readonly GraphicsDevice graphics;
    private readonly SpriteBatch batch;
    private readonly RenderTarget2D target;
    private readonly Model model;
    private readonly Model levelModel;
    private readonly SpriteFont font;
    private readonly SkinnedEffect effect;
    private readonly BasicEffect levelEffect;
    private readonly object animation;
    private readonly MethodInfo updateAnimation;
    private readonly MethodInfo skinTransforms;
    private readonly TextureCube cube;
    private readonly string levelSetting;
    private readonly int levelObjectCount;
    private readonly int keyframeCount;
    private readonly string texturePath;
    private readonly string levelMeshPath;
    private readonly Vector3 levelSamplePosition;
    private readonly int skinWeights;
    private readonly TimeSpan clipDuration;
    private int draws;
    private Matrix[]? firstPose;

    public SceneProbe(ExactContentManager assets, GraphicsDevice graphics)
    {
        this.assets = assets;
        this.graphics = graphics;
        const string character = "char/ilo";
        var mesh = Directive("objects/" + character + ".pnode", "MESH");
        var material = "materials/" + mesh + ".mat";
        if (Directive(material, "EFFECT") != "SkinnedEffect")
            throw new InvalidDataException("Unexpected effect for the diagnostic character.");
        texturePath = "gfx/textures/" + Directive(material, "TEXTURE");
        model = assets.Load<Model>("objects/" + mesh);
        var texture = assets.Load<Texture2D>(texturePath);
        font = assets.Load<SpriteFont>("defaultfont");
        cube = assets.Load<TextureCube>("gfx/textures/skybox/rimlightmap");

        const BindingFlags fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var level = assets.Load<object>("levels/tutorial/tut01");
        var data = level.GetType();
        levelSetting = (string)data.GetField("m_Setting", fields)!.GetValue(level)!;
        var levelObjects = (IList)data.GetField("m_LevelObjects", fields)!.GetValue(level)!;
        levelObjectCount = levelObjects.Count;
        var sample = levelObjects.Cast<object>().First(item => (uint)item.GetType().GetField("m_TypeID", fields)!.GetValue(item)! == 4);
        var sampleType = sample.GetType();
        levelMeshPath = (string)sampleType.GetField("m_NodeName", fields)!.GetValue(sample)!;
        levelSamplePosition = (Vector3)sampleType.GetField("m_Position", fields)!.GetValue(sample)!;
        var levelScale = (Vector3)sampleType.GetField("m_Scale", fields)!.GetValue(sample)!;
        var levelRotation = (Vector3)sampleType.GetField("m_Rotation", fields)!.GetValue(sample)!;
        levelModel = assets.Load<Model>("objects/" + levelMeshPath);
        const string cubeMaterial = "materials/cubes/setting01_cube.mat";
        if (Directive(cubeMaterial, "EFFECT") != "BasicEffect")
            throw new InvalidDataException("Unexpected effect for the tutorial cube.");
        var levelTexture = assets.Load<Texture2D>("gfx/textures/" + Directive(cubeMaterial, "TEXTURE"));
        var skybox = (string)data.GetField("m_SkyboxName", fields)!.GetValue(level)!;
        _ = assets.Load<Model>("objects/" + skybox);
        _ = assets.Load<Texture2D>("gfx/textures/" + skybox);

        var skin = model.Tag ?? throw new InvalidDataException("The skinned model has no tag.");
        var assembly = skin.GetType().Assembly;
        var clipType = assembly.GetType("SkinnedModel.AnimationClip", throwOnError: true)!;
        var clips = (IDictionary)skin.GetType().GetProperty("AnimationClips")!.GetValue(skin)!;
        using (var input = new BinaryReader(assets.OpenFile("animations/char/ilo.pbxanim")))
        {
            var readClip = clipType.GetMethod("Read")!;
            foreach (var importedClip in clips.Values)
                readClip.Invoke(importedClip, [input]);
            if (input.BaseStream.Position != input.BaseStream.Length)
                throw new InvalidDataException("Unread animation sidecar data.");
        }
        var clip = clips["bounce"] ?? throw new InvalidDataException("Missing bounce clip in the model tag.");
        clipDuration = (TimeSpan)clipType.GetProperty("Duration")!.GetValue(clip)!;
        keyframeCount = ((Array)clipType.GetProperty("Keyframes")!.GetValue(clip)!).Length;
        if (clipDuration <= TimeSpan.Zero || keyframeCount == 0)
            throw new InvalidDataException("The representative animation needs a duration and keyframes.");
        var player = assembly.GetType("SkinnedModel.AnimationPlayer", throwOnError: true)!;
        animation = Activator.CreateInstance(player, skin)!;
        player.GetMethod("StartClip", [clipType])!.Invoke(animation, [clip]);
        updateAnimation = player.GetMethod("Update", [typeof(TimeSpan), typeof(bool), typeof(Matrix)])!;
        skinTransforms = player.GetMethod("GetSkinTransforms")!;

        var part = model.Meshes[0].MeshParts[0];
        var weights = part.VertexBuffer.VertexDeclaration.GetVertexElements()
            .Single(element => element.VertexElementUsage == VertexElementUsage.BlendWeight);
        skinWeights = weights.VertexElementFormat switch
        {
            VertexElementFormat.Single => 1,
            VertexElementFormat.Vector2 => 2,
            VertexElementFormat.Vector4 or VertexElementFormat.Color or VertexElementFormat.Byte4 => 4,
            _ => throw new InvalidDataException($"Unsupported weights: {weights.VertexElementFormat}")
        };
        batch = new SpriteBatch(graphics);
        target = new RenderTarget2D(graphics, Width, Height, false, SurfaceFormat.Color, DepthFormat.Depth24,
            0, RenderTargetUsage.PreserveContents);
        effect = new SkinnedEffect(graphics)
        {
            Texture = texture,
            WeightsPerVertex = skinWeights,
            View = Matrix.CreateLookAt(new Vector3(1.7f, 1.25f, 2.7f), new Vector3(0, .45f, 0), Vector3.Up),
            Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.PiOver4, (float)Width / Height, 0.01f, 20),
            AmbientLightColor = new Vector3(0.75f)
        };
        effect.DirectionalLight0.Enabled = false;
        levelEffect = new BasicEffect(graphics)
        {
            TextureEnabled = true,
            Texture = levelTexture,
            View = effect.View,
            Projection = effect.Projection,
            World = Matrix.CreateScale(levelScale) * Matrix.CreateFromYawPitchRoll(levelRotation.Y, levelRotation.X, levelRotation.Z) *
                Matrix.CreateTranslation(0, -0.55f, 0)
        };
    }

    public object? Evidence { get; private set; }

    public void Draw(GameTime time, string status, string capture)
    {
        var elapsed = TimeSpan.FromTicks(time.TotalGameTime.Ticks % clipDuration.Ticks);
        updateAnimation.Invoke(animation, [elapsed, false, Matrix.Identity]);
        var pose = (Matrix[])skinTransforms.Invoke(animation, null)!;
        effect.SetBoneTransforms(pose);
        graphics.SetRenderTarget(target);
        graphics.Clear(Background);
        graphics.BlendState = BlendState.Opaque;
        graphics.DepthStencilState = DepthStencilState.Default;
        graphics.RasterizerState = RasterizerState.CullNone;
        DrawModel(model, effect);

        // Sample the model before layering text over the same render target.
        Color[]? pixels = null;
        if (++draws == 1)
            firstPose = (Matrix[])pose.Clone();
        var verify = draws >= 2 && Evidence is null && !pose.SequenceEqual(firstPose!);
        if (verify)
        {
            pixels = new Color[Width * Height];
            graphics.SetRenderTarget(null);
            target.GetData(pixels);
            graphics.SetRenderTarget(target);
        }
        DrawModel(levelModel, levelEffect);

        var levelPixels = 0;
        if (pixels is not null)
        {
            var models = new Color[pixels.Length];
            graphics.SetRenderTarget(null);
            target.GetData(models);
            graphics.SetRenderTarget(target);
            for (var index = 0; index < pixels.Length; index++)
                if (models[index] != pixels[index])
                    levelPixels++;
        }

        batch.Begin(samplerState: SamplerState.LinearClamp);
        batch.DrawString(font, $"{levelSetting}  {levelObjectCount} objects", new Vector2(14, 10), Color.White,
            0, Vector2.Zero, 0.36f, SpriteEffects.None, 0);
        batch.DrawString(font, status, new Vector2(14, Height - 32), Color.White,
            0, Vector2.Zero, 0.36f, SpriteEffects.None, 0);
        batch.End();
        graphics.SetRenderTarget(null);

        if (pixels is not null)
        {
            var modelPixels = pixels.Count(pixel => pixel != Background);
            target.GetData(pixels);
            var composedPixels = pixels.Count(pixel => pixel != Background);
            if (modelPixels < 80 || levelPixels < 80 || composedPixels <= modelPixels)
                throw new InvalidDataException($"Scene readback has {modelPixels} model, {levelPixels} level and {composedPixels} composed pixels.");
            using var file = File.Create(capture);
            target.SaveAsPng(file, Width, Height);
            Evidence = new
            {
                Level = levelSetting, LevelObjects = levelObjectCount, Keyframes = keyframeCount,
                AnimationMilliseconds = clipDuration.TotalMilliseconds, Bones = pose.Length, WeightsPerVertex = skinWeights,
                Texture = texturePath, LevelMesh = levelMeshPath, LevelSamplePosition = levelSamplePosition.ToString(),
                CubeFormat = cube.Format.ToString(), CubeMipLevels = cube.LevelCount, ModelPixels = modelPixels,
                LevelPixels = levelPixels, ComposedPixels = composedPixels
            };
        }

        graphics.Clear(Color.Black);
        var viewport = graphics.Viewport;
        var scale = Math.Min((float)viewport.Width / Width, (float)viewport.Height / Height);
        var width = (int)(Width * scale);
        var height = (int)(Height * scale);
        batch.Begin();
        batch.Draw(target, new Rectangle((viewport.Width - width) / 2, (viewport.Height - height) / 2, width, height), Color.White);
        batch.End();
    }

    private void DrawModel(Model meshModel, Effect materialEffect)
    {
        foreach (var mesh in meshModel.Meshes)
        foreach (var part in mesh.MeshParts)
        {
            graphics.SetVertexBuffer(part.VertexBuffer);
            graphics.Indices = part.IndexBuffer;
            foreach (var pass in materialEffect.CurrentTechnique.Passes)
            {
                pass.Apply();
                graphics.DrawIndexedPrimitives(PrimitiveType.TriangleList, part.VertexOffset, part.StartIndex, part.PrimitiveCount);
            }
        }
    }

    private string Directive(string path, string name)
    {
        using var reader = new StreamReader(assets.OpenFile(path));
        var match = Regex.Match(reader.ReadToEnd(), $"""^\s*{name}\s+"([^"]+)"\s*$""", RegexOptions.Multiline);
        return match.Success ? match.Groups[1].Value : throw new InvalidDataException($"Missing {name} in {path}.");
    }

    public void Dispose()
    {
        effect.Dispose();
        levelEffect.Dispose();
        target.Dispose();
        batch.Dispose();
        assets.Dispose();
    }
}
