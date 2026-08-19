using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace DinosaurLab;

public sealed class DinosaurGame : Game
{
    private readonly GraphicsDeviceManager graphics;
    private readonly InputState input = new();
    private OrbitCamera? camera;
    private SkinnedDinosaur? dinosaur;
    private EnvironmentRenderer? environment;
    private float fps;
    private int fpsFrames;
    private double fpsElapsed;

    public DinosaurGame()
    {
        graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720,
            SynchronizeWithVerticalRetrace = true,
            PreferMultiSampling = true
        };
        IsMouseVisible = true;
        Window.Title = "Dinosaur Walking Lab";
    }

    protected override void Initialize()
    {
        camera = new OrbitCamera(GraphicsDevice);
        base.Initialize();
    }

    protected override void LoadContent()
    {
        var dinosaurPath = AssetLocator.FindRequired(Path.Combine("dino_models", "trex", "source", "Rampaging T-Rex.glb"));
        dinosaur = new SkinnedDinosaur(GraphicsDevice, dinosaurPath);
        var rocksPath = AssetLocator.FindOptional(Path.Combine("environment_models", "rocks_set2.glb"));
        environment = new EnvironmentRenderer(GraphicsDevice, rocksPath);
        dinosaur.Position = Vector3.Zero;
        camera!.Update(input, dinosaur.Position);
    }

    protected override void Update(GameTime gameTime)
    {
        input.Update();
        var subject = dinosaur ?? throw new InvalidOperationException("The dinosaur subject was not loaded.");
        if (input.Down(Keys.Escape))
        {
            Exit();
            return;
        }

        if (input.Pressed(Keys.R))
        {
            dinosaur!.Position = Vector3.Zero;
            dinosaur.Yaw = 0f;
            camera!.Reset();
        }

        if (input.Pressed(Keys.D1)) dinosaur.SetAnimation("idle");
        if (input.Pressed(Keys.D2)) dinosaur.SetAnimation("run");
        if (input.Pressed(Keys.D3)) dinosaur.SetAnimation("bite");
        if (input.Pressed(Keys.D4)) dinosaur.SetAnimation("roar");
        if (input.Pressed(Keys.D5)) dinosaur.SetAnimation("attack_tail");
        if (input.Pressed(Keys.Space)) dinosaur.TogglePlayback();
        if (input.Pressed(Keys.OemOpenBrackets)) dinosaur.AdjustPlaybackSpeed(-0.25f);
        if (input.Pressed(Keys.OemCloseBrackets)) dinosaur.AdjustPlaybackSpeed(0.25f);
        if (input.Pressed(Keys.B)) dinosaur.SkeletonDebugEnabled = !dinosaur.SkeletonDebugEnabled;

        var movement = Vector3.Zero;
        if (input.Down(Keys.W) || input.Down(Keys.Up)) movement.Z -= 1f;
        if (input.Down(Keys.S) || input.Down(Keys.Down)) movement.Z += 1f;
        if (input.Down(Keys.A) || input.Down(Keys.Left)) movement.X -= 1f;
        if (input.Down(Keys.D) || input.Down(Keys.Right)) movement.X += 1f;
        if (movement.LengthSquared() > 0.0001f)
        {
            movement.Normalize();
            subject.Position += movement * (float)gameTime.ElapsedGameTime.TotalSeconds * 3.5f;
            subject.Yaw = MathF.Atan2(-movement.X, -movement.Z);
        }

        subject.Update(gameTime);
        camera!.Update(input, dinosaur.Position);
        UpdateFps(gameTime);
        Window.Title = $"Dinosaur Walking Lab | T-Rex | {dinosaur.ActiveAnimationName} {dinosaur.AnimationTime:0.00}/{dinosaur.AnimationDuration:0.00}s | x{dinosaur.PlaybackSpeed:0.00} {(dinosaur.IsPlaying ? "playing" : "paused")} | joints {dinosaur.JointCount} | env {environment!.OptionalAssetStatus} | {fps:0} FPS";
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(115, 184, 230));
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;
        environment!.Draw(camera!.View, camera.Projection);
        dinosaur!.Draw(GraphicsDevice, camera.View, camera.Projection);

        base.Draw(gameTime);
    }

    private void UpdateFps(GameTime gameTime)
    {
        fpsFrames++;
        fpsElapsed += gameTime.ElapsedGameTime.TotalSeconds;
        if (fpsElapsed >= 0.5)
        {
            fps = (float)(fpsFrames / fpsElapsed);
            fpsFrames = 0;
            fpsElapsed = 0;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            environment?.Dispose();
            dinosaur?.Dispose();
        }
        base.Dispose(disposing);
    }
}

public static class AssetLocator
{
    public static string FindRequired(string relativePath) => FindOptional(relativePath)
        ?? throw new FileNotFoundException($"Required asset was not found: {relativePath}. Run from the DinosaurLab repository or copy the asset beside the executable.");

    public static string? FindOptional(string relativePath)
    {
        var roots = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
        foreach (var root in roots)
        {
            var directory = new DirectoryInfo(root);
            for (var depth = 0; directory is not null && depth < 8; depth++, directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, relativePath);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }
}
