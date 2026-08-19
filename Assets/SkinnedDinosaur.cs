using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace DinosaurLab;

public sealed class SkinnedDinosaur : IDisposable
{
    private readonly GltfAsset asset;
    private readonly GltfSkin skin;
    private readonly GltfPrimitive primitive;
    private readonly int meshNodeIndex;
    private readonly Vector3[] basePositions;
    private readonly Vector3[] baseNormals;
    private readonly Vector2[] baseTexCoords;
    private readonly int[] baseJoints;
    private readonly Vector4[] baseWeights;
    private readonly int[] indices;
    private readonly Vector3[] skinnedPositions;
    private readonly Vector3[] skinnedNormals;
    private readonly VertexPositionNormalTexture[] skinnedVertices;
    private readonly Matrix[] skinTransforms;
    private readonly GltfPoseEvaluator pose;
    private readonly VertexBuffer vertexBuffer;
    private readonly IndexBuffer indexBuffer;
    private readonly BasicEffect effect;
    private readonly BasicEffect skeletonEffect;
    private readonly VertexBuffer skeletonVertexBuffer;
    private readonly VertexPositionColor[] skeletonVertices;
    private readonly Texture2D? diffuseTexture;
    private readonly BoundingBox restBounds;
    private readonly SkinningAudit skinningAudit;
    private bool disposed;

    public string SourcePath => asset.SourcePath;
    public int JointCount => skin.Joints.Count;
    public int AnimationCount => asset.Animations.Count;
    public string ActiveAnimationName => asset.Animations.Count == 0 ? "none" : asset.Animations[ActiveAnimation].Name;
    public string AnimationNames => asset.Animations.Count == 0 ? "none" : string.Join(", ", asset.Animations.Select(animation => animation.Name));
    public IReadOnlyList<GltfAnimation> Animations => asset.Animations;
    public int ActiveAnimation { get; private set; }
    public float AnimationTime { get; private set; }
    public float AnimationDuration => asset.Animations.Count == 0 ? 0f : asset.Animations[ActiveAnimation].Duration;
    public float PlaybackSpeed { get; private set; } = 1f;
    public bool IsPlaying { get; private set; } = true;
    public bool SkeletonDebugEnabled { get; set; }
    public Vector3 Position { get; set; }
    public float Yaw { get; set; }
    public BoundingBox Bounds => restBounds;
    public SkinningAudit SkinningAudit => skinningAudit;
    public string BindPoseReport { get; }
    public string RootMotionSummary { get; }

    public SkinnedDinosaur(GraphicsDevice graphicsDevice, string path)
    {
        asset = GltfAsset.Load(path);
        meshNodeIndex = FindSkinnedMeshNode(asset);
        var meshNode = asset.Nodes[meshNodeIndex];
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
        baseJoints = asset.ReadAccessorInts(jointsAccessor);
        baseWeights = ToVector4(asset.ReadAccessor(weightsAccessor));
        indices = asset.ReadIndices(primitive.Indices);
        skinnedPositions = new Vector3[basePositions.Length];
        skinnedNormals = new Vector3[baseNormals.Length];
        skinnedVertices = new VertexPositionNormalTexture[basePositions.Length];
        skinTransforms = new Matrix[skin.Joints.Count];
        pose = new GltfPoseEvaluator(asset);
        skinningAudit = GltfSkinningMath.Audit(baseJoints, baseWeights, skin.Joints.Count);

        var positionAudit = asset.DescribeAccessor(positionAccessor);
        var jointsAudit = asset.DescribeAccessor(jointsAccessor);
        var weightsAudit = asset.DescribeAccessor(weightsAccessor);
        Console.WriteLine($"T-Rex skin audit: meshNode={meshNodeIndex} skin={meshNode.Skin} joints={skin.Joints.Count} inverseBind={skin.InverseBindMatrices.Count}");
        Console.WriteLine($"  POSITION accessor: componentType={positionAudit.ComponentType} type={positionAudit.Type} count={positionAudit.Count} stride={positionAudit.EffectiveByteStride} accessorOffset={positionAudit.AccessorByteOffset} viewOffset={positionAudit.BufferViewByteOffset}");
        Console.WriteLine($"  JOINTS_0 accessor: componentType={jointsAudit.ComponentType} type={jointsAudit.Type} count={jointsAudit.Count} normalized={jointsAudit.Normalized} stride={jointsAudit.EffectiveByteStride} accessorOffset={jointsAudit.AccessorByteOffset} viewOffset={jointsAudit.BufferViewByteOffset}");
        Console.WriteLine($"  WEIGHTS_0 accessor: componentType={weightsAudit.ComponentType} type={weightsAudit.Type} count={weightsAudit.Count} normalized={weightsAudit.Normalized} stride={weightsAudit.EffectiveByteStride} accessorOffset={weightsAudit.AccessorByteOffset} viewOffset={weightsAudit.BufferViewByteOffset}");
        Console.WriteLine($"  weights: minSum={skinningAudit.MinimumWeightSum:0.######} maxSum={skinningAudit.MaximumWeightSum:0.######} maxError={skinningAudit.MaximumWeightSumError:0.######} zeroWeightVertices={skinningAudit.ZeroWeightVertices} invalidJointInfluences={skinningAudit.InvalidJointInfluences}");
        PrintRepresentativeInfluences();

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

        skeletonVertices = new VertexPositionColor[skin.Joints.Count * 8];
        skeletonVertexBuffer = new VertexBuffer(graphicsDevice, VertexPositionColor.VertexDeclaration, skeletonVertices.Length, BufferUsage.WriteOnly);
        skeletonEffect = new BasicEffect(graphicsDevice)
        {
            VertexColorEnabled = true,
            LightingEnabled = false
        };

        ActiveAnimation = FindAnimation("idle");
        pose.Evaluate(null, 0f, meshNodeIndex);
        pose.BuildSkinMatrices(skin, skinTransforms);
        GltfSkinningMath.Skin(basePositions, baseNormals, baseJoints, baseWeights, skinTransforms, skinnedPositions, skinnedNormals);
        var bindScenePositions = TransformPositions(skinnedPositions, pose.MeshGlobalTransform);
        restBounds = ComputeBounds(bindScenePositions);
        var bindExpected = TransformPositions(basePositions, pose.MeshGlobalTransform);
        BindPoseReport = BuildBindPoseReport(bindExpected, bindScenePositions);
        Console.WriteLine($"{BindPoseReport}");

        RootMotionSummary = BuildRootMotionSummary();
        Console.WriteLine($"{RootMotionSummary}");

        EvaluatePose();
        vertexBuffer.SetData(skinnedVertices);
    }

    public void SetAnimation(int index)
    {
        if (asset.Animations.Count == 0) return;
        ActiveAnimation = Math.Clamp(index, 0, asset.Animations.Count - 1);
        AnimationTime = 0f;
        IsPlaying = true;
        EvaluatePose();
    }

    public bool SetAnimation(string name)
    {
        for (var index = 0; index < asset.Animations.Count; index++)
        {
            if (!asset.Animations[index].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            SetAnimation(index);
            return true;
        }
        return false;
    }

    public void TogglePlayback() => IsPlaying = !IsPlaying;

    public void AdjustPlaybackSpeed(float amount) => PlaybackSpeed = MathHelper.Clamp(PlaybackSpeed + amount, 0.05f, 4f);

    public void Update(GameTime gameTime)
    {
        if (IsPlaying && asset.Animations.Count > 0 && AnimationDuration > 0f)
        {
            AnimationTime += (float)gameTime.ElapsedGameTime.TotalSeconds * PlaybackSpeed;
            AnimationTime %= AnimationDuration;
            if (AnimationTime < 0f) AnimationTime += AnimationDuration;
        }
        EvaluatePose();
        vertexBuffer.SetData(0, skinnedVertices, 0, skinnedVertices.Length, VertexPositionNormalTexture.VertexDeclaration.VertexStride);
        if (SkeletonDebugEnabled) skeletonVertexBuffer.SetData(skeletonVertices);
    }

    public void Draw(GraphicsDevice graphicsDevice, Matrix view, Matrix projection)
    {
        var subjectWorld = Matrix.CreateRotationY(Yaw) * Matrix.CreateTranslation(Position + new Vector3(0f, -restBounds.Min.Y, 0f));
        effect.World = pose.MeshGlobalTransform * subjectWorld;
        effect.View = view;
        effect.Projection = projection;
        graphicsDevice.SetVertexBuffer(vertexBuffer);
        graphicsDevice.Indices = indexBuffer;
        foreach (var pass in effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, indices.Length / 3);
        }

        if (!SkeletonDebugEnabled || skeletonVertexCount == 0) return;
        skeletonEffect.World = subjectWorld;
        skeletonEffect.View = view;
        skeletonEffect.Projection = projection;
        graphicsDevice.DepthStencilState = DepthStencilState.None;
        graphicsDevice.SetVertexBuffer(skeletonVertexBuffer);
        foreach (var pass in skeletonEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            graphicsDevice.DrawPrimitives(PrimitiveType.LineList, 0, skeletonVertexCount / 2);
        }
        graphicsDevice.DepthStencilState = DepthStencilState.Default;
    }

    private int skeletonVertexCount;

    private void EvaluatePose()
    {
        var animation = asset.Animations.Count == 0 ? null : asset.Animations[ActiveAnimation];
        pose.Evaluate(animation, AnimationTime, meshNodeIndex);
        pose.BuildSkinMatrices(skin, skinTransforms);
        GltfSkinningMath.Skin(basePositions, baseNormals, baseJoints, baseWeights, skinTransforms, skinnedPositions, skinnedNormals);
        for (var vertex = 0; vertex < skinnedVertices.Length; vertex++)
            skinnedVertices[vertex] = new VertexPositionNormalTexture(skinnedPositions[vertex], skinnedNormals[vertex], baseTexCoords[vertex]);
        if (SkeletonDebugEnabled) UpdateSkeletonVertices();
    }

    private void UpdateSkeletonVertices()
    {
        skeletonVertexCount = 0;
        foreach (var jointNode in skin.Joints)
        {
            var position = pose.GetGlobalPosition(jointNode);
            var parent = asset.Nodes[jointNode].ParentIndex;
            if (parent >= 0) AddDebugLine(pose.GetGlobalPosition(parent), position, Color.Gold);
            const float size = 0.035f;
            AddDebugLine(position - Vector3.UnitX * size, position + Vector3.UnitX * size, Color.Red);
            AddDebugLine(position - Vector3.UnitY * size, position + Vector3.UnitY * size, Color.LimeGreen);
            AddDebugLine(position - Vector3.UnitZ * size, position + Vector3.UnitZ * size, Color.CornflowerBlue);
        }
    }

    private void AddDebugLine(Vector3 start, Vector3 end, Color color)
    {
        if (skeletonVertexCount + 2 > skeletonVertices.Length) return;
        skeletonVertices[skeletonVertexCount++] = new VertexPositionColor(start, color);
        skeletonVertices[skeletonVertexCount++] = new VertexPositionColor(end, color);
    }

    private string BuildBindPoseReport(Vector3[] expected, Vector3[] actual)
    {
        var max = 0f;
        var sum = 0d;
        for (var index = 0; index < expected.Length; index++)
        {
            var error = Vector3.Distance(expected[index], actual[index]);
            max = MathF.Max(max, error);
            sum += error * error;
        }
        var rms = MathF.Sqrt((float)(sum / expected.Length));
        return $"Bind-pose invariant: vertices={expected.Length} RMS={rms:0.######} max={max:0.######} meshSpace=IBM*jointGlobal*inverse(meshGlobal)";
    }

    private string BuildRootMotionSummary()
    {
        var run = asset.Animations.FirstOrDefault(animation => animation.Name.Equals("run", StringComparison.OrdinalIgnoreCase));
        if (run is null) return "Root motion: no run clip present.";
        var rootNode = skin.Skeleton >= 0 ? skin.Skeleton : skin.Joints[0];
        pose.Evaluate(run, 0f, meshNodeIndex);
        var start = pose.GetGlobalPosition(rootNode);
        pose.Evaluate(run, run.Duration, meshNodeIndex);
        var end = pose.GetGlobalPosition(rootNode);
        var displacement = end - start;
        EvaluatePose();
        var translationTrack = run.Tracks.FirstOrDefault(track => track.Node == rootNode && track.Path == "translation");
        return translationTrack is null
            ? $"Root motion: candidate node={rootNode} '{asset.Nodes[rootNode].Name}' has no translation channel; displacement={displacement.Length():0.######} (scene units)."
            : $"Root motion: candidate node={rootNode} '{asset.Nodes[rootNode].Name}', global displacement over run={displacement.Length():0.######} scene units ({displacement}), translation channel present; run is treated as supplied, not extracted.";
    }

    private void PrintRepresentativeInfluences()
    {
        for (var vertex = 0; vertex < Math.Min(3, basePositions.Length); vertex++)
        {
            var weights = baseWeights[vertex];
            Console.WriteLine($"  vertex[{vertex}] position={basePositions[vertex]} joints=[{baseJoints[vertex * 4]},{baseJoints[vertex * 4 + 1]},{baseJoints[vertex * 4 + 2]},{baseJoints[vertex * 4 + 3]}] weights={weights} sum={weights.X + weights.Y + weights.Z + weights.W:0.######}");
        }
    }

    private int FindAnimation(string name)
    {
        for (var index = 0; index < asset.Animations.Count; index++)
            if (asset.Animations[index].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return index;
        return 0;
    }

    private static int FindSkinnedMeshNode(GltfAsset asset)
    {
        for (var node = 0; node < asset.Nodes.Count; node++)
            if (asset.Nodes[node].Mesh >= 0 && asset.Nodes[node].Skin >= 0) return node;
        throw new InvalidDataException("The selected glTF contains no skinned mesh node.");
    }

    private static Vector3[] TransformPositions(Vector3[] positions, Matrix transform)
    {
        var result = new Vector3[positions.Length];
        for (var index = 0; index < positions.Length; index++) result[index] = Vector3.Transform(positions[index], transform);
        return result;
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

    private static BoundingBox ComputeBounds(Vector3[] positions)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var position in positions)
        {
            min = Vector3.Min(min, position);
            max = Vector3.Max(max, position);
        }
        return new BoundingBox(min, max);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        diffuseTexture?.Dispose();
        skeletonEffect.Dispose();
        skeletonVertexBuffer.Dispose();
        effect.Dispose();
        vertexBuffer.Dispose();
        indexBuffer.Dispose();
        asset.Dispose();
    }
}
