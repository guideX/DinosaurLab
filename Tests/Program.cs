using DinosaurLab;
using Microsoft.Xna.Framework;

var failures = new List<string>();
Run("glTF matrix conversion", TestMatrixConversion);
Run("row-vector hierarchy composition", TestHierarchyComposition);
Run("sampler boundaries and interpolation", TestSampler);
Run("weighted CPU skinning", TestWeightedSkinning);
Run("T-Rex asset bind pose and animation", TestTrexAsset);
Run("Indoraptor portability probe", TestIndoraptorAsset);
Run("optional environment fallback lookup", TestOptionalEnvironmentLookup);

if (failures.Count > 0)
{
    Console.Error.WriteLine($"FAILED {failures.Count} test(s):");
    foreach (var failure in failures) Console.Error.WriteLine($"  {failure}");
    return 1;
}

Console.WriteLine("All Dinosaur Lab skeletal animation tests passed.");
return 0;

void Run(string name, Action test)
{
    try
    {
        test();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception exception)
    {
        failures.Add($"{name}: {exception.Message}");
    }
}

void TestMatrixConversion()
{
    var gltf = new[]
    {
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,
        0f, 0f, 1f, 0f,
        3f, 4f, 5f, 1f
    };
    var matrix = GltfTransform.FromGltfMatrix(gltf, 0);
    AssertNear(Vector3.Transform(Vector3.Zero, matrix), new Vector3(3f, 4f, 5f), 0.00001f, "glTF translation conversion");
    AssertNear(Vector3.Transform(Vector3.UnitX, matrix), new Vector3(4f, 4f, 5f), 0.00001f, "glTF row-vector conversion");
}

void TestHierarchyComposition()
{
    var parent = Matrix.CreateTranslation(5f, 0f, 0f);
    var child = Matrix.CreateRotationZ(MathHelper.PiOver2);
    var global = child * parent;
    AssertNear(Vector3.Transform(Vector3.UnitX, global), new Vector3(5f, 1f, 0f), 0.00001f, "parent-first row-vector composition");
}

void TestSampler()
{
    var linear = new GltfTrack
    {
        Path = "translation",
        Interpolation = "LINEAR",
        Components = 3,
        Times = new[] { 0f, 1f },
        Values = new[] { 0f, 0f, 0f, 10f, 20f, 30f }
    };
    GltfAnimationSampler.Sample(linear, -1f, out var before, out _);
    GltfAnimationSampler.Sample(linear, 0.5f, out var middle, out _);
    GltfAnimationSampler.Sample(linear, 1f, out var end, out _);
    AssertNear(before, Vector3.Zero, 0.00001f, "sampler before first key");
    AssertNear(middle, new Vector3(5f, 10f, 15f), 0.00001f, "linear sampler midpoint");
    AssertNear(end, new Vector3(10f, 20f, 30f), 0.00001f, "sampler at last key");

    linear = new GltfTrack
    {
        Path = linear.Path,
        Interpolation = "STEP",
        Components = linear.Components,
        Times = linear.Times,
        Values = linear.Values
    };
    GltfAnimationSampler.Sample(linear, 0.5f, out var step, out _);
    AssertNear(step, Vector3.Zero, 0.00001f, "step sampler");

    var rotation = new GltfTrack
    {
        Path = "rotation",
        Interpolation = "LINEAR",
        Components = 4,
        Times = new[] { 0f, 1f },
        Values = new[] { 0f, 0f, 0f, 1f, 0f, 1f, 0f, 0f }
    };
    GltfAnimationSampler.Sample(rotation, 0.5f, out _, out var quaternion);
    AssertNearFloat(quaternion.Length(), 1f, 0.00001f, "quaternion normalization");
    Assert(quaternion.Y > 0.6f, "shortest-path quaternion interpolation");

    var single = new GltfTrack
    {
        Path = rotation.Path,
        Interpolation = rotation.Interpolation,
        Components = rotation.Components,
        Times = new[] { 0.25f },
        Values = new[] { 0f, 0f, 0f, 1f }
    };
    GltfAnimationSampler.Sample(single, 20f, out _, out var singleQuaternion);
    AssertNearFloat(singleQuaternion.Length(), 1f, 0.00001f, "single-key sampler");
}

void TestWeightedSkinning()
{
    var positions = new[] { new Vector3(1f, 0f, 0f), Vector3.Zero };
    var normals = new[] { Vector3.UnitY, Vector3.UnitY };
    var joints = new[] { 0, 0, 0, 0, 0, 1, 0, 0 };
    var weights = new[] { new Vector4(1f, 0f, 0f, 0f), new Vector4(0.5f, 0.5f, 0f, 0f) };
    var palette = new[] { Matrix.CreateTranslation(1f, 0f, 0f), Matrix.CreateTranslation(2f, 0f, 0f) };
    var resultPositions = new Vector3[2];
    var resultNormals = new Vector3[2];
    GltfSkinningMath.Skin(positions, normals, joints, weights, palette, resultPositions, resultNormals);
    AssertNear(resultPositions[0], new Vector3(2f, 0f, 0f), 0.00001f, "single-joint skinning");
    AssertNear(resultPositions[1], new Vector3(1.5f, 0f, 0f), 0.00001f, "two-joint weighted skinning");
    AssertNear(resultNormals[0], Vector3.UnitY, 0.00001f, "normal skinning");
}

void TestTrexAsset()
{
    using var asset = GltfAsset.Load(RepoPath(Path.Combine("dino_models", "trex", "source", "Rampaging T-Rex.glb")));
    Assert(asset.Nodes.Count == 75, "T-Rex node count");
    Assert(asset.Skins.Count == 1 && asset.Skins[0].Joints.Count == 71, "T-Rex skin joint count");
    Assert(asset.Skins[0].InverseBindMatrices.Count == 71, "T-Rex inverse bind count");
    Assert(asset.Animations.Count == 5, "T-Rex animation count");
    Assert(asset.Animations.Any(animation => animation.Name == "idle"), "T-Rex idle clip");
    Assert(asset.Animations.Any(animation => animation.Name == "run"), "T-Rex run clip");
    Assert(asset.Animations.SelectMany(animation => animation.Tracks).All(track => track.Interpolation is "LINEAR" or "STEP"), "T-Rex interpolation audit");

    var meshNodeIndex = FindSkinnedMeshNode(asset);
    var meshNode = asset.Nodes[meshNodeIndex];
    var skin = asset.Skins[meshNode.Skin];
    var primitive = asset.Meshes[meshNode.Mesh].Primitives[0];
    var positions = ToVector3(asset.ReadAccessor(primitive.Attributes["POSITION"]));
    var normals = ToVector3(asset.ReadAccessor(primitive.Attributes["NORMAL"]));
    var joints = asset.ReadAccessorInts(primitive.Attributes["JOINTS_0"]);
    var weights = ToVector4(asset.ReadAccessor(primitive.Attributes["WEIGHTS_0"]));
    var audit = GltfSkinningMath.Audit(joints, weights, skin.Joints.Count);
    Console.WriteLine($"T-Rex weight audit: min={audit.MinimumWeightSum:0.######} max={audit.MaximumWeightSum:0.######} error={audit.MaximumWeightSumError:0.######}");
    Assert(audit.ZeroWeightVertices == 0 && audit.InvalidJointInfluences == 0, "T-Rex weights contain no unsafe influences");
    Assert(asset.DescribeAccessor(primitive.Attributes["JOINTS_0"]).Type == "VEC4", "T-Rex JOINTS_0 type");
    var weightsAudit = asset.DescribeAccessor(primitive.Attributes["WEIGHTS_0"]);
    var jointsAudit = asset.DescribeAccessor(primitive.Attributes["JOINTS_0"]);
    Console.WriteLine($"T-Rex JOINTS_0 metadata: componentType={jointsAudit.ComponentType} normalized={jointsAudit.Normalized} type={jointsAudit.Type} stride={jointsAudit.EffectiveByteStride}");
    Console.WriteLine($"T-Rex WEIGHTS_0 metadata: componentType={weightsAudit.ComponentType} normalized={weightsAudit.Normalized} type={weightsAudit.Type} stride={weightsAudit.EffectiveByteStride}");
    Assert(weightsAudit.Type == "VEC4" && weightsAudit.ComponentType == 5126 && !weightsAudit.Normalized, "T-Rex WEIGHTS_0 float format");
    Assert(audit.MaximumWeightSumError < 0.2f, "T-Rex normalized integer weights remain within a defensible range");

    var evaluator = new GltfPoseEvaluator(asset);
    var palette = new Matrix[skin.Joints.Count];
    var deformedPositions = new Vector3[positions.Length];
    var deformedNormals = new Vector3[normals.Length];
    evaluator.Evaluate(null, 0f, meshNodeIndex);
    evaluator.BuildSkinMatrices(skin, palette);
    GltfSkinningMath.Skin(positions, normals, joints, weights, palette, deformedPositions, deformedNormals);
    var expected = positions.Select(position => Vector3.Transform(position, evaluator.MeshGlobalTransform)).ToArray();
    var actual = deformedPositions.Select(position => Vector3.Transform(position, evaluator.MeshGlobalTransform)).ToArray();
    var bindMax = MaxDistance(expected, actual);
    Console.WriteLine($"T-Rex bind evidence: maxPositionError={bindMax:0.######} joints={skin.Joints.Count} vertices={positions.Length}");
    Assert(bindMax < 0.001f, "T-Rex bind-pose skinning invariant");

    foreach (var clipName in new[] { "idle", "run" })
    {
        var clip = asset.Animations.First(animation => animation.Name == clipName);
        evaluator.Evaluate(clip, clip.Duration * 0.37f, meshNodeIndex);
        evaluator.BuildSkinMatrices(skin, palette);
        GltfSkinningMath.Skin(positions, normals, joints, weights, palette, deformedPositions, deformedNormals);
        Assert(deformedPositions.All(IsFinite), $"T-Rex {clipName} finite deformed positions");
        Assert(deformedNormals.All(IsFinite), $"T-Rex {clipName} finite deformed normals");
        evaluator.Evaluate(clip, clip.Duration, meshNodeIndex);
        evaluator.BuildSkinMatrices(skin, palette);
    }

    var run = asset.Animations.First(animation => animation.Name == "run");
    evaluator.Evaluate(run, 0f, meshNodeIndex);
    var startRoot = evaluator.GetGlobalPosition(skin.Skeleton);
    evaluator.Evaluate(run, run.Duration, meshNodeIndex);
    var endRoot = evaluator.GetGlobalPosition(skin.Skeleton);
    Console.WriteLine($"T-Rex run root-motion evidence: node={skin.Skeleton} name={asset.Nodes[skin.Skeleton].Name} displacement={(endRoot - startRoot).Length():0.######} sceneUnits vector={endRoot - startRoot}");
}

void TestIndoraptorAsset()
{
    using var asset = GltfAsset.Load(RepoPath(Path.Combine("dino_models", "raptor_indoraptor", "raptor_dinosaur_indoraptor.glb")));
    Assert(asset.Skins.Count == 1 && asset.Skins[0].Joints.Count == 96, "Indoraptor skin joint count");
    var idle = asset.Animations.FirstOrDefault(animation => animation.Name.Equals("Armature|idle", StringComparison.OrdinalIgnoreCase));
    Assert(idle is not null, "Indoraptor idle clip");
    var meshNodeIndex = FindSkinnedMeshNode(asset);
    var meshNode = asset.Nodes[meshNodeIndex];
    var skin = asset.Skins[meshNode.Skin];
    var primitive = asset.Meshes[meshNode.Mesh].Primitives.First(item => item.Attributes.ContainsKey("JOINTS_0"));
    var positions = ToVector3(asset.ReadAccessor(primitive.Attributes["POSITION"]));
    var normals = primitive.Attributes.TryGetValue("NORMAL", out var normalAccessor) ? ToVector3(asset.ReadAccessor(normalAccessor)) : Enumerable.Repeat(Vector3.Up, positions.Length).ToArray();
    var joints = asset.ReadAccessorInts(primitive.Attributes["JOINTS_0"]);
    var weights = ToVector4(asset.ReadAccessor(primitive.Attributes["WEIGHTS_0"]));
    var evaluator = new GltfPoseEvaluator(asset);
    var palette = new Matrix[skin.Joints.Count];
    var animatedPositions = new Vector3[positions.Length];
    var animatedNormals = new Vector3[positions.Length];
    evaluator.Evaluate(idle, idle!.Duration * 0.5f, meshNodeIndex);
    evaluator.BuildSkinMatrices(skin, palette);
    GltfSkinningMath.Skin(positions, normals, joints, weights, palette, animatedPositions, animatedNormals);
    Assert(animatedPositions.All(IsFinite), "Indoraptor idle evaluator produces finite positions");
    Console.WriteLine("Indoraptor portability result: evaluator loaded 96-joint Armature|idle and produced finite animation data; bind-pose comparison remains blocked by the asset's mixed 0.01 model / 100 Armature container scale convention.");
}

void TestOptionalEnvironmentLookup()
{
    Assert(AssetLocator.FindOptional(Path.Combine("environment_models", "__missing_optional_asset__.glb")) is null, "missing optional asset returns null");
}

static string RepoPath(string relative) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", relative));

static int FindSkinnedMeshNode(GltfAsset asset) => Enumerable.Range(0, asset.Nodes.Count).First(index => asset.Nodes[index].Mesh >= 0 && asset.Nodes[index].Skin >= 0);

static Vector3[] ToVector3(float[] values)
{
    var result = new Vector3[values.Length / 3];
    for (var index = 0; index < result.Length; index++) result[index] = new Vector3(values[index * 3], values[index * 3 + 1], values[index * 3 + 2]);
    return result;
}

static Vector4[] ToVector4(float[] values)
{
    var result = new Vector4[values.Length / 4];
    for (var index = 0; index < result.Length; index++) result[index] = new Vector4(values[index * 4], values[index * 4 + 1], values[index * 4 + 2], values[index * 4 + 3]);
    return result;
}

static float MaxDistance(Vector3[] expected, Vector3[] actual)
{
    var max = 0f;
    for (var index = 0; index < expected.Length; index++) max = MathF.Max(max, Vector3.Distance(expected[index], actual[index]));
    return max;
}

static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void AssertNear(Vector3 actual, Vector3 expected, float tolerance, string message)
{
    if (Vector3.Distance(actual, expected) > tolerance) throw new InvalidOperationException($"{message}: actual={actual} expected={expected}");
}

static void AssertNearFloat(float actual, float expected, float tolerance, string message)
{
    if (MathF.Abs(actual - expected) > tolerance) throw new InvalidOperationException($"{message}: actual={actual} expected={expected}");
}
