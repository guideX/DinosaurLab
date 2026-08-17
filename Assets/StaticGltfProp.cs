using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DinosaurLab;

public sealed class StaticGltfProp : IDisposable
{
    private readonly VertexBuffer vertexBuffer;
    private readonly IndexBuffer indexBuffer;
    private readonly BasicEffect effect;
    private readonly int indexCount;
    private readonly Texture2D? diffuseTexture = null;
    private readonly bool ownsDiffuseTexture;
    private bool disposed;

    public StaticGltfProp(GraphicsDevice graphicsDevice, string path, int meshIndex)
        : this(graphicsDevice, GltfAsset.Load(path), meshIndex)
    {
    }

    public StaticGltfProp(GraphicsDevice graphicsDevice, GltfAsset asset, int meshIndex)
        : this(graphicsDevice, asset, meshIndex, null)
    {
    }

    public StaticGltfProp(GraphicsDevice graphicsDevice, GltfAsset asset, int meshIndex, Texture2D? sharedDiffuseTexture)
    {
        if (meshIndex < 0 || meshIndex >= asset.Meshes.Count) throw new ArgumentOutOfRangeException(nameof(meshIndex));
        var primitive = asset.Meshes[meshIndex].Primitives[0];
        if (!primitive.Attributes.TryGetValue("POSITION", out var positionAccessor) || primitive.Indices < 0)
            throw new InvalidDataException($"Static prop mesh {meshIndex} has no renderable position/index data.");

        var positions = ToVector3(asset.ReadAccessor(positionAccessor));
        var normals = primitive.Attributes.TryGetValue("NORMAL", out var normalAccessor)
            ? ToVector3(asset.ReadAccessor(normalAccessor))
            : Enumerable.Repeat(Vector3.Up, positions.Length).ToArray();
        var texCoords = primitive.Attributes.TryGetValue("TEXCOORD_0", out var texCoordAccessor)
            ? ToVector2(asset.ReadAccessor(texCoordAccessor))
            : new Vector2[positions.Length];
        var vertices = new VertexPositionNormalTexture[positions.Length];
        for (var index = 0; index < vertices.Length; index++) vertices[index] = new VertexPositionNormalTexture(positions[index], normals[index], texCoords[index]);
        var indices = asset.ReadIndices(primitive.Indices);
        indexCount = indices.Length;

        vertexBuffer = new VertexBuffer(graphicsDevice, VertexPositionNormalTexture.VertexDeclaration, vertices.Length, BufferUsage.WriteOnly);
        vertexBuffer.SetData(vertices);
        indexBuffer = new IndexBuffer(graphicsDevice, IndexElementSize.ThirtyTwoBits, indices.Length, BufferUsage.WriteOnly);
        indexBuffer.SetData(indices);
        effect = new BasicEffect(graphicsDevice);
        effect.EnableDefaultLighting();
        effect.PreferPerPixelLighting = true;
        effect.AmbientLightColor = new Vector3(0.28f, 0.32f, 0.28f);
        effect.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(-0.45f, -1f, -0.25f));
        effect.DirectionalLight0.DiffuseColor = new Vector3(0.9f, 0.92f, 0.78f);
        effect.DirectionalLight1.Enabled = false;
        effect.DirectionalLight2.Enabled = false;

        if (primitive.Material >= 0 && primitive.Material < asset.Materials.Count)
        {
            var material = asset.Materials[primitive.Material];
            effect.DiffuseColor = material.DiffuseColor.ToVector3();
            if (sharedDiffuseTexture is not null)
            {
                diffuseTexture = sharedDiffuseTexture;
                effect.Texture = diffuseTexture;
                effect.TextureEnabled = true;
            }
            else if (material.DiffuseTexture >= 0)
            {
                var imageIndex = asset.GetImageIndexForTexture(material.DiffuseTexture);
                if (imageIndex >= 0)
                {
                    try
                    {
                        diffuseTexture = DecodeTexture(graphicsDevice, asset.ReadImageBytes(imageIndex));
                        ownsDiffuseTexture = true;
                        effect.Texture = diffuseTexture;
                        effect.TextureEnabled = true;
                    }
                    catch (Exception exception)
                    {
                        Console.WriteLine($"Prop texture load warning for {asset.SourcePath}: {exception.Message}");
                    }
                }
            }
        }
    }

    public static Texture2D? LoadDiffuseTexture(GraphicsDevice graphicsDevice, GltfAsset asset, int meshIndex)
    {
        var primitive = asset.Meshes[meshIndex].Primitives[0];
        if (primitive.Material < 0 || primitive.Material >= asset.Materials.Count) return null;
        var material = asset.Materials[primitive.Material];
        var imageIndex = material.DiffuseTexture >= 0 ? asset.GetImageIndexForTexture(material.DiffuseTexture) : -1;
        return imageIndex >= 0 ? DecodeTexture(graphicsDevice, asset.ReadImageBytes(imageIndex)) : null;
    }

    private static Texture2D DecodeTexture(GraphicsDevice graphicsDevice, byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return Texture2D.FromStream(graphicsDevice, stream);
    }

    public void Draw(GraphicsDevice graphicsDevice, Matrix world, Matrix view, Matrix projection)
    {
        effect.World = world;
        effect.View = view;
        effect.Projection = projection;
        graphicsDevice.SetVertexBuffer(vertexBuffer);
        graphicsDevice.Indices = indexBuffer;
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, indexCount / 3);
        }
    }

    private static Vector3[] ToVector3(float[] values)
    {
        var result = new Vector3[values.Length / 3];
        for (var index = 0; index < result.Length; index++) result[index] = new Vector3(values[index * 3], values[index * 3 + 1], values[index * 3 + 2]);
        return result;
    }

    private static Vector2[] ToVector2(float[] values)
    {
        var result = new Vector2[values.Length / 2];
        for (var index = 0; index < result.Length; index++) result[index] = new Vector2(values[index * 2], values[index * 2 + 1]);
        return result;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (ownsDiffuseTexture) diffuseTexture?.Dispose();
        effect.Dispose();
        vertexBuffer.Dispose();
        indexBuffer.Dispose();
    }
}
