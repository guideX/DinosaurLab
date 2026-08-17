using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DinosaurLab;

public sealed class SkinnedDinosaur : IDisposable
{
    private const bool PlayEmbeddedAnimations = false;
    private readonly GltfAsset asset;
    private readonly GltfSkin skin;
    private readonly GltfPrimitive primitive;
    private readonly Vector3[] basePositions;
    private readonly Vector3[] baseNormals;
    private readonly Vector2[] baseTexCoords;
    private readonly byte[] baseJoints;
    private readonly Vector4[] baseWeights;
    private readonly int[] indices;
    private readonly VertexPositionNormalTexture[] skinnedVertices;
    private readonly Vector3[] translations;
    private readonly Quaternion[] rotations;
    private readonly Vector3[] scales;
    private readonly Matrix[] globalTransforms;
    private readonly Matrix[] skinTransforms;
    private readonly bool[] visited;
    private readonly Matrix rootTransform;
    private readonly VertexBuffer vertexBuffer;
    private readonly IndexBuffer indexBuffer;
    private readonly BasicEffect effect;
    private readonly Texture2D? diffuseTexture = null;
    private readonly BoundingBox restBounds;
    private bool disposed;

    public string SourcePath => asset.SourcePath;
    public int JointCount => skin.Joints.Count;
    public int AnimationCount => asset.Animations.Count;
    public string ActiveAnimationName => !PlayEmbeddedAnimations ? "static rest pose" : asset.Animations.Count == 0 ? "none" : asset.Animations[ActiveAnimation].Name;
    public string AnimationNames => asset.Animations.Count == 0 ? "none" : string.Join(", ", asset.Animations.Select(animation => animation.Name));
    public IReadOnlyList<GltfAnimation> Animations => asset.Animations;
    public int ActiveAnimation { get; private set; }
    public float AnimationTime { get; private set; }
    public Vector3 Position { get; set; }
    public float Yaw { get; set; }
    public BoundingBox Bounds => restBounds;

    public SkinnedDinosaur(GraphicsDevice graphicsDevice, string path)
    {
        asset = GltfAsset.Load(path);
        var meshNode = asset.Nodes.FirstOrDefault(node => node.Mesh >= 0 && node.Skin >= 0)
            ?? throw new InvalidDataException("The selected glTF contains no skinned mesh node.");
        skin = asset.Skins[meshNode.Skin];
        primitive = asset.Meshes[meshNode.Mesh].Primitives[0];

        if (!primitive.Attributes.TryGetValue("POSITION", out var positionAccessor) ||
            !primitive.Attributes.TryGetValue("NORMAL", out var normalAccessor) ||
            !primitive.Attributes.TryGetValue("TEXCOORD_0", out var texCoordAccessor) ||
            !primitive.Attributes.TryGetValue("JOINTS_0", out var jointsAccessor) ||
            !primitive.Attributes.TryGetValue("WEIGHTS_0", out var weightsAccessor) ||
            primitive.Indices < 0)
        {
            throw new InvalidDataException("The selected skinned primitive lacks a complete POSITION/NORMAL/TEXCOORD/JOINTS/WEIGHTS layout.");
        }

        basePositions = ToVector3(asset.ReadAccessor(positionAccessor));
        baseNormals = ToVector3(asset.ReadAccessor(normalAccessor));
        baseTexCoords = ToVector2(asset.ReadAccessor(texCoordAccessor));
        var joints = asset.ReadAccessor(jointsAccessor);
        baseJoints = new byte[joints.Length];
        for (var index = 0; index < joints.Length; index++) baseJoints[index] = (byte)joints[index];
        baseWeights = ToVector4(asset.ReadAccessor(weightsAccessor));
        indices = asset.ReadIndices(primitive.Indices);
        skinnedVertices = new VertexPositionNormalTexture[basePositions.Length];

        translations = new Vector3[asset.Nodes.Count];
        rotations = new Quaternion[asset.Nodes.Count];
        scales = new Vector3[asset.Nodes.Count];
        globalTransforms = new Matrix[asset.Nodes.Count];
        skinTransforms = new Matrix[skin.Joints.Count];
        visited = new bool[asset.Nodes.Count];
        rootTransform = asset.SceneRoots.Count > 0 ? asset.Nodes[asset.SceneRoots[0]].LocalTransform : Matrix.Identity;

        for (var node = 0; node < asset.Nodes.Count; node++)
        {
            translations[node] = asset.Nodes[node].Translation;
            rotations[node] = asset.Nodes[node].Rotation;
            scales[node] = asset.Nodes[node].Scale;
        }

        effect = new BasicEffect(graphicsDevice)
        {
            TextureEnabled = false,
            LightingEnabled = true,
            PreferPerPixelLighting = true,
            AmbientLightColor = new Vector3(0.32f, 0.35f, 0.38f),
            DiffuseColor = Vector3.One,
            SpecularColor = new Vector3(0.22f)
        };
        effect.EnableDefaultLighting();
        effect.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(-0.45f, -1f, -0.25f));
        effect.DirectionalLight0.DiffuseColor = new Vector3(1f, 0.94f, 0.82f);
        effect.DirectionalLight0.SpecularColor = new Vector3(0.35f);
        effect.DirectionalLight1.Enabled = false;
        effect.DirectionalLight2.Enabled = false;

        if (primitive.Material >= 0 && primitive.Material < asset.Materials.Count)
        {
            var material = asset.Materials[primitive.Material];
            effect.DiffuseColor = material.DiffuseColor.ToVector3();
            if (material.DiffuseTexture >= 0)
            {
                var imageIndex = asset.GetImageIndexForTexture(material.DiffuseTexture);
                if (imageIndex >= 0)
                {
                    try
                    {
                        using var stream = new MemoryStream(asset.ReadImageBytes(imageIndex), writable: false);
                        diffuseTexture = Texture2D.FromStream(graphicsDevice, stream);
                        effect.Texture = diffuseTexture;
                        effect.TextureEnabled = true;
                    }
                    catch (Exception exception)
                    {
                        Console.WriteLine($"Texture load warning for {path}: {exception.Message}");
                    }
                }
            }
        }

        vertexBuffer = new VertexBuffer(graphicsDevice, VertexPositionNormalTexture.VertexDeclaration, skinnedVertices.Length, BufferUsage.WriteOnly);
        indexBuffer = new IndexBuffer(graphicsDevice, IndexElementSize.ThirtyTwoBits, indices.Length, BufferUsage.WriteOnly);
        indexBuffer.SetData(indices);
        ActiveAnimation = FindAnimation("idle");
        EvaluatePose(0f);
        vertexBuffer.SetData(skinnedVertices);
        restBounds = ComputeBounds(skinnedVertices);
    }

    public void SetAnimation(int index)
    {
        if (!PlayEmbeddedAnimations || asset.Animations.Count == 0) return;
        ActiveAnimation = Math.Clamp(index, 0, asset.Animations.Count - 1);
        AnimationTime = 0f;
    }

    public void Update(GameTime gameTime)
    {
        if (PlayEmbeddedAnimations && asset.Animations.Count > 0)
        {
            var animation = asset.Animations[ActiveAnimation];
            AnimationTime += (float)gameTime.ElapsedGameTime.TotalSeconds;
            if (animation.Duration > 0f) AnimationTime %= animation.Duration;
        }
        EvaluatePose(AnimationTime);
        vertexBuffer.SetData(0, skinnedVertices, 0, skinnedVertices.Length, VertexPositionNormalTexture.VertexDeclaration.VertexStride);
    }

    public void Draw(GraphicsDevice graphicsDevice, Matrix view, Matrix projection)
    {
        var modelWorld = Matrix.CreateRotationY(Yaw) * Matrix.CreateTranslation(Position + new Vector3(0f, -restBounds.Min.Y, 0f));
        effect.World = modelWorld;
        effect.View = view;
        effect.Projection = projection;
        graphicsDevice.SetVertexBuffer(vertexBuffer);
        graphicsDevice.Indices = indexBuffer;
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, indices.Length / 3);
        }
    }

    private void EvaluatePose(float time)
    {
        for (var node = 0; node < asset.Nodes.Count; node++)
        {
            translations[node] = asset.Nodes[node].Translation;
            rotations[node] = asset.Nodes[node].Rotation;
            scales[node] = asset.Nodes[node].Scale;
        }

        if (PlayEmbeddedAnimations && asset.Animations.Count > 0)
        {
            foreach (var track in asset.Animations[ActiveAnimation].Tracks)
            {
                if (track.Node < 0 || track.Node >= translations.Length) continue;
                Sample(track, time, out var vector, out var quaternion);
                switch (track.Path)
                {
                    case "translation": translations[track.Node] = vector; break;
                    case "scale": scales[track.Node] = vector; break;
                    case "rotation": rotations[track.Node] = quaternion; break;
                }
            }
        }

        Array.Fill(globalTransforms, Matrix.Identity);
        Array.Clear(visited, 0, visited.Length);
        foreach (var root in asset.SceneRoots) UpdateGlobal(root, Matrix.Identity, visited, skipSelf: true);
        for (var node = 0; node < globalTransforms.Length; node++)
        {
            if (!visited[node]) UpdateGlobal(node, Matrix.Identity, visited, skipSelf: false);
        }

        for (var joint = 0; joint < skin.Joints.Count; joint++)
        {
            skinTransforms[joint] = globalTransforms[skin.Joints[joint]] * skin.InverseBindMatrices[joint];
        }

        for (var vertex = 0; vertex < basePositions.Length; vertex++)
        {
            var position = Vector3.Zero;
            var normal = Vector3.Zero;
            var weightSum = 0f;
            for (var influence = 0; influence < 4; influence++)
            {
                var weights = baseWeights[vertex];
                var weight = influence switch { 0 => weights.X, 1 => weights.Y, 2 => weights.Z, _ => weights.W };
                if (weight <= 0.00001f) continue;
                var jointIndex = baseJoints[vertex * 4 + influence];
                if (jointIndex >= skinTransforms.Length) continue;
                position += Vector3.Transform(basePositions[vertex], skinTransforms[jointIndex]) * weight;
                normal += Vector3.TransformNormal(baseNormals[vertex], skinTransforms[jointIndex]) * weight;
                weightSum += weight;
            }
            if (weightSum < 0.00001f)
            {
                position = basePositions[vertex];
                normal = baseNormals[vertex];
            }
            else if (MathF.Abs(weightSum - 1f) > 0.0001f)
            {
                position /= weightSum;
                normal /= weightSum;
            }
            if (normal.LengthSquared() > 0.0001f) normal.Normalize();
            position = Vector3.Transform(position, rootTransform);
            normal = Vector3.TransformNormal(normal, rootTransform);
            if (normal.LengthSquared() > 0.0001f) normal.Normalize();
            skinnedVertices[vertex] = new VertexPositionNormalTexture(position, normal, baseTexCoords[vertex]);
        }
    }

    private void UpdateGlobal(int nodeIndex, Matrix parent, bool[] visited, bool skipSelf)
    {
        if (nodeIndex < 0 || nodeIndex >= globalTransforms.Length || visited[nodeIndex]) return;
        var local = skipSelf ? Matrix.Identity : GltfTransform.FromTrs(translations[nodeIndex], rotations[nodeIndex], scales[nodeIndex]);
        globalTransforms[nodeIndex] = local * parent;
        visited[nodeIndex] = true;
        foreach (var child in asset.Nodes[nodeIndex].Children) UpdateGlobal(child, globalTransforms[nodeIndex], visited, skipSelf: false);
    }

    private static void Sample(GltfTrack track, float time, out Vector3 vector, out Quaternion quaternion)
    {
        vector = Vector3.Zero;
        quaternion = Quaternion.Identity;
        if (track.Times.Length == 0) return;
        var first = 0;
        var second = 0;
        if (track.Times.Length > 1)
        {
            if (time <= track.Times[0]) second = 1;
            else if (time >= track.Times[^1]) { first = track.Times.Length - 1; second = first; }
            else
            {
                var low = 0;
                var high = track.Times.Length - 1;
                while (low + 1 < high)
                {
                    var middle = (low + high) / 2;
                    if (track.Times[middle] <= time) low = middle; else high = middle;
                }
                first = low;
                second = high;
            }
        }

        var firstOffset = first * track.Components;
        var secondOffset = second * track.Components;
        var amount = first == second ? 0f : MathHelper.Clamp((time - track.Times[first]) / (track.Times[second] - track.Times[first]), 0f, 1f);
        if (track.Interpolation == "STEP") amount = 0f;
        if (track.Components == 3)
        {
            var a = new Vector3(track.Values[firstOffset], track.Values[firstOffset + 1], track.Values[firstOffset + 2]);
            var b = new Vector3(track.Values[secondOffset], track.Values[secondOffset + 1], track.Values[secondOffset + 2]);
            vector = Vector3.Lerp(a, b, amount);
        }
        else if (track.Components == 4)
        {
            var a = new Quaternion(track.Values[firstOffset], track.Values[firstOffset + 1], track.Values[firstOffset + 2], track.Values[firstOffset + 3]);
            var b = new Quaternion(track.Values[secondOffset], track.Values[secondOffset + 1], track.Values[secondOffset + 2], track.Values[secondOffset + 3]);
            quaternion = Quaternion.Slerp(a, b, amount);
            quaternion.Normalize();
        }
    }

    private int FindAnimation(string name)
    {
        for (var index = 0; index < asset.Animations.Count; index++)
            if (asset.Animations[index].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return index;
        return 0;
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

    private static Vector4[] ToVector4(float[] values)
    {
        var result = new Vector4[values.Length / 4];
        for (var index = 0; index < result.Length; index++) result[index] = new Vector4(values[index * 4], values[index * 4 + 1], values[index * 4 + 2], values[index * 4 + 3]);
        return result;
    }

    private static BoundingBox ComputeBounds(VertexPositionNormalTexture[] vertices)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var vertex in vertices)
        {
            min = Vector3.Min(min, vertex.Position);
            max = Vector3.Max(max, vertex.Position);
        }
        return new BoundingBox(min, max);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        diffuseTexture?.Dispose();
        effect.Dispose();
        vertexBuffer.Dispose();
        indexBuffer.Dispose();
        asset.Dispose();
    }
}
