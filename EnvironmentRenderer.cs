using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DinosaurLab;

public sealed class EnvironmentRenderer : IDisposable
{
    private readonly GraphicsDevice graphicsDevice;
    private readonly VertexBuffer groundVertexBuffer;
    private readonly IndexBuffer groundIndexBuffer;
    private readonly BasicEffect groundEffect;
    private readonly StaticGltfProp? smallRock;
    private readonly StaticGltfProp? pebble;
    private readonly StaticGltfProp? cluster;
    private GltfAsset? rockAsset;
    private Texture2D? rockTexture;
    private bool disposed;

    public bool HasImportedRocks => smallRock is not null;
    public string OptionalAssetStatus { get; }

    public EnvironmentRenderer(GraphicsDevice graphicsDevice, string? rocksPath)
    {
        this.graphicsDevice = graphicsDevice;
        var groundVertices = new[]
        {
            new VertexPositionNormalTexture(new Vector3(-45f, 0f, -45f), Vector3.Up, new Vector2(0f, 0f)),
            new VertexPositionNormalTexture(new Vector3(45f, 0f, -45f), Vector3.Up, new Vector2(12f, 0f)),
            new VertexPositionNormalTexture(new Vector3(45f, 0f, 45f), Vector3.Up, new Vector2(12f, 12f)),
            new VertexPositionNormalTexture(new Vector3(-45f, 0f, 45f), Vector3.Up, new Vector2(0f, 12f))
        };
        groundVertexBuffer = new VertexBuffer(graphicsDevice, VertexPositionNormalTexture.VertexDeclaration, groundVertices.Length, BufferUsage.WriteOnly);
        groundVertexBuffer.SetData(groundVertices);
        groundIndexBuffer = new IndexBuffer(graphicsDevice, IndexElementSize.SixteenBits, 6, BufferUsage.WriteOnly);
        groundIndexBuffer.SetData(new short[] { 0, 1, 2, 0, 2, 3 });
        groundEffect = new BasicEffect(graphicsDevice)
        {
            LightingEnabled = true,
            DiffuseColor = new Vector3(0.18f, 0.43f, 0.16f),
            AmbientLightColor = new Vector3(0.42f, 0.46f, 0.35f),
            PreferPerPixelLighting = true
        };
        groundEffect.EnableDefaultLighting();
        groundEffect.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(-0.45f, -1f, -0.25f));
        groundEffect.DirectionalLight0.DiffuseColor = new Vector3(0.95f, 0.92f, 0.78f);
        groundEffect.DirectionalLight1.Enabled = false;
        groundEffect.DirectionalLight2.Enabled = false;

        if (!string.IsNullOrWhiteSpace(rocksPath) && File.Exists(rocksPath))
        {
            try
            {
                rockAsset = GltfAsset.Load(rocksPath);
                rockTexture = StaticGltfProp.LoadDiffuseTexture(graphicsDevice, rockAsset, 1);
                smallRock = new StaticGltfProp(graphicsDevice, rockAsset, 1, rockTexture);
                pebble = new StaticGltfProp(graphicsDevice, rockAsset, 2, rockTexture);
                cluster = new StaticGltfProp(graphicsDevice, rockAsset, 3, rockTexture);
            }
            catch (Exception exception)
            {
                Console.WriteLine($"Rocks optional load warning: {exception.Message}");
                rockAsset?.Dispose();
                rockAsset = null;
                rockTexture?.Dispose();
                rockTexture = null;
            }
        }

        OptionalAssetStatus = HasImportedRocks ? "rocks loaded" : "procedural ground only";
        Console.WriteLine($"Environment: {OptionalAssetStatus}; optional rocks path={(rocksPath ?? "missing")}");
    }

    public void Draw(Matrix view, Matrix projection)
    {
        groundEffect.World = Matrix.Identity;
        groundEffect.View = view;
        groundEffect.Projection = projection;
        graphicsDevice.SetVertexBuffer(groundVertexBuffer);
        graphicsDevice.Indices = groundIndexBuffer;
        foreach (var pass in groundEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, 2);
        }

        if (smallRock is null) return;
        smallRock.Draw(graphicsDevice, Matrix.CreateScale(0.018f) * Matrix.CreateTranslation(-7f, 0.72f, -3f), view, projection);
        pebble?.Draw(graphicsDevice, Matrix.CreateScale(0.035f) * Matrix.CreateRotationY(0.45f) * Matrix.CreateTranslation(6f, 0.82f, -1f), view, projection);
        cluster?.Draw(graphicsDevice, Matrix.CreateScale(0.016f) * Matrix.CreateRotationY(-0.7f) * Matrix.CreateTranslation(8f, 1.1f, 7f), view, projection);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        smallRock?.Dispose();
        pebble?.Dispose();
        cluster?.Dispose();
        groundEffect.Dispose();
        groundVertexBuffer.Dispose();
        groundIndexBuffer.Dispose();
        rockTexture?.Dispose();
        rockAsset?.Dispose();
    }
}
