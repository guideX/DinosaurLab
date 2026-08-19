using Microsoft.Xna.Framework;

namespace DinosaurLab;

/// <summary>
/// Evaluates glTF node TRS channels and builds a row-vector pose. The evaluator owns
/// the hierarchy buffers so animation playback never reparses or rebuilds the graph.
/// </summary>
public sealed class GltfPoseEvaluator
{
    private readonly GltfAsset asset;
    private readonly Vector3[] translations;
    private readonly Quaternion[] rotations;
    private readonly Vector3[] scales;
    private readonly Matrix[] localTransforms;
    private readonly Matrix[] globalTransforms;
    private readonly bool[] visited;
    private readonly bool[] animatedNodes;

    public IReadOnlyList<Matrix> LocalTransforms => localTransforms;
    public IReadOnlyList<Matrix> GlobalTransforms => globalTransforms;
    public Matrix MeshGlobalTransform { get; private set; } = Matrix.Identity;

    public GltfPoseEvaluator(GltfAsset asset)
    {
        this.asset = asset;
        translations = new Vector3[asset.Nodes.Count];
        rotations = new Quaternion[asset.Nodes.Count];
        scales = new Vector3[asset.Nodes.Count];
        localTransforms = new Matrix[asset.Nodes.Count];
        globalTransforms = new Matrix[asset.Nodes.Count];
        visited = new bool[asset.Nodes.Count];
        animatedNodes = new bool[asset.Nodes.Count];
    }

    public void Evaluate(GltfAnimation? animation, float time, int meshNodeIndex)
    {
        if (meshNodeIndex < 0 || meshNodeIndex >= asset.Nodes.Count) throw new ArgumentOutOfRangeException(nameof(meshNodeIndex));

        for (var node = 0; node < asset.Nodes.Count; node++)
        {
            var source = asset.Nodes[node];
            translations[node] = source.Translation;
            rotations[node] = source.Rotation;
            scales[node] = source.Scale;
            animatedNodes[node] = false;
            localTransforms[node] = source.LocalTransform;
        }

        if (animation is not null)
        {
            foreach (var track in animation.Tracks)
            {
                if (track.Node < 0 || track.Node >= asset.Nodes.Count) continue;
                if (!track.Interpolation.Equals("LINEAR", StringComparison.OrdinalIgnoreCase) &&
                    !track.Interpolation.Equals("STEP", StringComparison.OrdinalIgnoreCase))
                    throw new NotSupportedException($"glTF interpolation '{track.Interpolation}' is not implemented for node {track.Node} path {track.Path}.");

                animatedNodes[track.Node] = true;
                GltfAnimationSampler.Sample(track, time, out var vector, out var quaternion);
                switch (track.Path)
                {
                    case "translation": translations[track.Node] = vector; break;
                    case "rotation": rotations[track.Node] = quaternion; break;
                    case "scale": scales[track.Node] = vector; break;
                    default: throw new NotSupportedException($"glTF animation path '{track.Path}' is not implemented.");
                }
            }
        }

        for (var node = 0; node < asset.Nodes.Count; node++)
            if (animatedNodes[node] || !asset.Nodes[node].HasExplicitMatrix)
                localTransforms[node] = GltfTransform.FromTrs(translations[node], rotations[node], scales[node]);

        Array.Fill(globalTransforms, Matrix.Identity);
        Array.Clear(visited, 0, visited.Length);
        foreach (var root in asset.SceneRoots) EvaluateNode(root, Matrix.Identity);
        for (var node = 0; node < asset.Nodes.Count; node++)
            if (!visited[node]) EvaluateNode(node, Matrix.Identity);

        MeshGlobalTransform = globalTransforms[meshNodeIndex];
    }

    /// <summary>
    /// Produces matrices that map mesh-local vertices into mesh-local animated space.
    /// In row-vector notation this is IBM * jointGlobal * inverse(meshGlobal).
    /// </summary>
    public void BuildSkinMatrices(GltfSkin skin, Matrix[] destination)
    {
        if (destination.Length < skin.Joints.Count) throw new ArgumentException("The destination palette is too small.", nameof(destination));
        var meshGlobal = MeshGlobalTransform;
        var inverseMeshGlobal = Matrix.Invert(meshGlobal);
        if (!IsFinite(inverseMeshGlobal)) throw new InvalidDataException("The mesh global transform is singular and cannot be used for mesh-space skinning.");

        for (var joint = 0; joint < skin.Joints.Count; joint++)
        {
            var node = skin.Joints[joint];
            if (node < 0 || node >= globalTransforms.Length) throw new InvalidDataException($"Skin joint {joint} references invalid node {node}.");
            destination[joint] = skin.InverseBindMatrices[joint] * globalTransforms[node] * inverseMeshGlobal;
        }
    }

    public Vector3 GetGlobalPosition(int nodeIndex) => Vector3.Transform(Vector3.Zero, globalTransforms[nodeIndex]);

    private void EvaluateNode(int nodeIndex, Matrix parentGlobal)
    {
        if (nodeIndex < 0 || nodeIndex >= asset.Nodes.Count || visited[nodeIndex]) return;
        globalTransforms[nodeIndex] = localTransforms[nodeIndex] * parentGlobal;
        visited[nodeIndex] = true;
        foreach (var child in asset.Nodes[nodeIndex].Children) EvaluateNode(child, globalTransforms[nodeIndex]);
    }

    private static bool IsFinite(Matrix matrix)
    {
        return float.IsFinite(matrix.M11) && float.IsFinite(matrix.M12) && float.IsFinite(matrix.M13) && float.IsFinite(matrix.M14) &&
               float.IsFinite(matrix.M21) && float.IsFinite(matrix.M22) && float.IsFinite(matrix.M23) && float.IsFinite(matrix.M24) &&
               float.IsFinite(matrix.M31) && float.IsFinite(matrix.M32) && float.IsFinite(matrix.M33) && float.IsFinite(matrix.M34) &&
               float.IsFinite(matrix.M41) && float.IsFinite(matrix.M42) && float.IsFinite(matrix.M43) && float.IsFinite(matrix.M44);
    }
}

public static class GltfAnimationSampler
{
    public static void Sample(GltfTrack track, float time, out Vector3 vector, out Quaternion quaternion)
    {
        vector = Vector3.Zero;
        quaternion = Quaternion.Identity;
        if (track.Times.Length == 0) return;
        if (!track.Interpolation.Equals("LINEAR", StringComparison.OrdinalIgnoreCase) &&
            !track.Interpolation.Equals("STEP", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException($"glTF interpolation '{track.Interpolation}' is not implemented.");

        var first = 0;
        var second = 0;
        if (track.Times.Length > 1)
        {
            if (time <= track.Times[0]) second = 1;
            else if (time >= track.Times[^1]) first = second = track.Times.Length - 1;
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

        var amount = first == second
            ? 0f
            : MathHelper.Clamp((time - track.Times[first]) / (track.Times[second] - track.Times[first]), 0f, 1f);
        if (track.Interpolation.Equals("STEP", StringComparison.OrdinalIgnoreCase)) amount = 0f;

        var firstOffset = first * track.Components;
        var secondOffset = second * track.Components;
        if (track.Components == 3)
        {
            var a = new Vector3(track.Values[firstOffset], track.Values[firstOffset + 1], track.Values[firstOffset + 2]);
            var b = new Vector3(track.Values[secondOffset], track.Values[secondOffset + 1], track.Values[secondOffset + 2]);
            vector = Vector3.Lerp(a, b, amount);
            return;
        }

        if (track.Components == 4)
        {
            var a = new Quaternion(track.Values[firstOffset], track.Values[firstOffset + 1], track.Values[firstOffset + 2], track.Values[firstOffset + 3]);
            var b = new Quaternion(track.Values[secondOffset], track.Values[secondOffset + 1], track.Values[secondOffset + 2], track.Values[secondOffset + 3]);
            if (Quaternion.Dot(a, b) < 0f) b = new Quaternion(-b.X, -b.Y, -b.Z, -b.W);
            quaternion = Quaternion.Slerp(a, b, amount);
            if (quaternion.LengthSquared() > 0.000001f) quaternion.Normalize();
            else quaternion = Quaternion.Identity;
            return;
        }

        throw new InvalidDataException($"Unsupported animation output component count {track.Components} for {track.Path}.");
    }
}

public static class GltfSkinningMath
{
    public static SkinningAudit Audit(int[] joints, Vector4[] weights, int skinJointCount)
    {
        var zeroWeightVertices = 0;
        var invalidJointInfluences = 0;
        var maxWeightSumError = 0f;
        var minWeightSum = float.MaxValue;
        var maxWeightSum = float.MinValue;
        for (var vertex = 0; vertex < weights.Length; vertex++)
        {
            var sum = weights[vertex].X + weights[vertex].Y + weights[vertex].Z + weights[vertex].W;
            minWeightSum = MathF.Min(minWeightSum, sum);
            maxWeightSum = MathF.Max(maxWeightSum, sum);
            maxWeightSumError = MathF.Max(maxWeightSumError, MathF.Abs(sum - 1f));
            if (sum <= 0.000001f) zeroWeightVertices++;
            for (var influence = 0; influence < 4; influence++)
                if (joints[vertex * 4 + influence] < 0 || joints[vertex * 4 + influence] >= skinJointCount)
                    invalidJointInfluences++;
        }
        return new SkinningAudit(weights.Length, zeroWeightVertices, invalidJointInfluences, minWeightSum, maxWeightSum, maxWeightSumError);
    }

    public static void Skin(
        Vector3[] basePositions,
        Vector3[] baseNormals,
        int[] joints,
        Vector4[] weights,
        Matrix[] skinMatrices,
        Vector3[] positions,
        Vector3[] normals)
    {
        if (positions.Length < basePositions.Length || normals.Length < baseNormals.Length) throw new ArgumentException("Skin output buffers are too small.");
        for (var vertex = 0; vertex < basePositions.Length; vertex++)
        {
            var sourceWeights = weights[vertex];
            var weightSum = sourceWeights.X + sourceWeights.Y + sourceWeights.Z + sourceWeights.W;
            if (weightSum <= 0.000001f)
            {
                positions[vertex] = basePositions[vertex];
                normals[vertex] = baseNormals[vertex];
                continue;
            }

            var invWeightSum = MathF.Abs(weightSum - 1f) > 0.0001f ? 1f / weightSum : 1f;
            var blended = ZeroMatrix();
            var position = Vector3.Zero;
            for (var influence = 0; influence < 4; influence++)
            {
                var rawWeight = influence switch { 0 => sourceWeights.X, 1 => sourceWeights.Y, 2 => sourceWeights.Z, _ => sourceWeights.W };
                var weight = rawWeight * invWeightSum;
                var joint = joints[vertex * 4 + influence];
                if (weight <= 0.000001f || joint < 0 || joint >= skinMatrices.Length) continue;
                var matrix = skinMatrices[joint];
                position += Vector3.Transform(basePositions[vertex], matrix) * weight;
                AddWeighted(ref blended, matrix, weight);
            }

            positions[vertex] = position;
            var inverse = Matrix.Invert(blended);
            if (IsFinite(inverse))
            {
                var normalMatrix = Matrix.Transpose(inverse);
                var normal = Vector3.TransformNormal(baseNormals[vertex], normalMatrix);
                if (normal.LengthSquared() > 0.000001f) normal.Normalize();
                normals[vertex] = normal;
            }
            else
            {
                normals[vertex] = baseNormals[vertex];
            }
        }
    }

    private static Matrix ZeroMatrix() => new Matrix(
        0f, 0f, 0f, 0f,
        0f, 0f, 0f, 0f,
        0f, 0f, 0f, 0f,
        0f, 0f, 0f, 0f);

    private static void AddWeighted(ref Matrix destination, Matrix source, float weight)
    {
        destination.M11 += source.M11 * weight; destination.M12 += source.M12 * weight; destination.M13 += source.M13 * weight; destination.M14 += source.M14 * weight;
        destination.M21 += source.M21 * weight; destination.M22 += source.M22 * weight; destination.M23 += source.M23 * weight; destination.M24 += source.M24 * weight;
        destination.M31 += source.M31 * weight; destination.M32 += source.M32 * weight; destination.M33 += source.M33 * weight; destination.M34 += source.M34 * weight;
        destination.M41 += source.M41 * weight; destination.M42 += source.M42 * weight; destination.M43 += source.M43 * weight; destination.M44 += source.M44 * weight;
    }

    private static bool IsFinite(Matrix matrix)
    {
        return float.IsFinite(matrix.M11) && float.IsFinite(matrix.M12) && float.IsFinite(matrix.M13) && float.IsFinite(matrix.M14) &&
               float.IsFinite(matrix.M21) && float.IsFinite(matrix.M22) && float.IsFinite(matrix.M23) && float.IsFinite(matrix.M24) &&
               float.IsFinite(matrix.M31) && float.IsFinite(matrix.M32) && float.IsFinite(matrix.M33) && float.IsFinite(matrix.M34) &&
               float.IsFinite(matrix.M41) && float.IsFinite(matrix.M42) && float.IsFinite(matrix.M43) && float.IsFinite(matrix.M44);
    }
}

public sealed record SkinningAudit(
    int VertexCount,
    int ZeroWeightVertices,
    int InvalidJointInfluences,
    float MinimumWeightSum,
    float MaximumWeightSum,
    float MaximumWeightSumError);
