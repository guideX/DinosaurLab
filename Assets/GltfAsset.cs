using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;

namespace DinosaurLab;

/// <summary>
/// Small, deliberately focused binary-glTF reader. It keeps skin, inverse-bind, and
/// animation data in memory instead of handing the asset to a static-only importer.
/// </summary>
public sealed class GltfAsset : IDisposable
{
    private readonly JsonDocument document;
    private readonly JsonElement root;
    private readonly byte[] binary;
    private readonly List<AccessorInfo> accessors = new();
    private readonly List<BufferViewInfo> bufferViews = new();
    private readonly List<ImageInfo> images = new();

    public string SourcePath { get; }
    public IReadOnlyList<GltfNode> Nodes { get; }
    public IReadOnlyList<GltfMesh> Meshes { get; }
    public IReadOnlyList<GltfMaterial> Materials { get; }
    public IReadOnlyList<GltfSkin> Skins { get; }
    public IReadOnlyList<GltfAnimation> Animations { get; }
    public IReadOnlyList<int> SceneRoots { get; }

    private GltfAsset(string sourcePath, JsonDocument document, byte[] binary)
    {
        SourcePath = sourcePath;
        this.document = document;
        root = document.RootElement;
        this.binary = binary;

        foreach (var view in Array(root, "bufferViews")) bufferViews.Add(BufferViewInfo.Read(view));
        foreach (var accessor in Array(root, "accessors")) accessors.Add(AccessorInfo.Read(accessor));
        foreach (var image in Array(root, "images")) images.Add(ImageInfo.Read(image));

        Nodes = ReadNodes();
        Meshes = ReadMeshes();
        Materials = ReadMaterials();
        Skins = ReadSkins();
        Animations = ReadAnimations();

        var scenes = Array(root, "scenes");
        var sceneIndex = Int(root, "scene", 0);
        SceneRoots = scenes.Count > sceneIndex
            ? Array(scenes[sceneIndex], "nodes").Select(element => element.GetInt32()).ToArray()
            : System.Array.Empty<int>();
    }

    public static GltfAsset Load(string path)
    {
        var sourcePath = Path.GetFullPath(path);
        var fileBytes = File.ReadAllBytes(sourcePath);
        if (fileBytes.Length < 20 || Encoding.ASCII.GetString(fileBytes, 0, 4) != "glTF")
            throw new InvalidDataException($"Not a binary glTF file: {sourcePath}");

        var version = BitConverter.ToUInt32(fileBytes, 4);
        if (version != 2) throw new InvalidDataException($"Unsupported glTF version {version}: {sourcePath}");

        var offset = 12;
        byte[]? jsonBytes = null;
        byte[] binary = System.Array.Empty<byte>();
        while (offset + 8 <= fileBytes.Length)
        {
            var length = BitConverter.ToUInt32(fileBytes, offset);
            var type = BitConverter.ToUInt32(fileBytes, offset + 4);
            var chunkStart = offset + 8;
            if (chunkStart + length > fileBytes.Length) throw new InvalidDataException($"Invalid glTF chunk bounds: {sourcePath}");
            if (type == 0x4E4F534A) jsonBytes = fileBytes.AsSpan(chunkStart, (int)length).ToArray();
            if (type == 0x004E4942) binary = fileBytes.AsSpan(chunkStart, (int)length).ToArray();
            offset = chunkStart + (int)length;
        }

        if (jsonBytes is null) throw new InvalidDataException($"Missing glTF JSON chunk: {sourcePath}");
        var json = Encoding.UTF8.GetString(jsonBytes).TrimEnd('\0', ' ');
        return new GltfAsset(sourcePath, JsonDocument.Parse(json), binary);
    }

    public float[] ReadAccessor(int accessorIndex)
    {
        var accessor = accessors[accessorIndex];
        var view = bufferViews[accessor.BufferView];
        var componentSize = ComponentSize(accessor.ComponentType);
        var componentCount = ComponentCount(accessor.Type);
        var elementSize = componentSize * componentCount;
        var stride = view.ByteStride > 0 ? view.ByteStride : elementSize;
        var start = view.ByteOffset + accessor.ByteOffset;
        var values = new float[accessor.Count * componentCount];

        for (var element = 0; element < accessor.Count; element++)
        {
            var elementStart = start + element * stride;
            for (var component = 0; component < componentCount; component++)
            {
                values[element * componentCount + component] = ReadComponent(
                    binary, elementStart + component * componentSize, accessor.ComponentType, accessor.Normalized);
            }
        }
        return values;
    }

    public int[] ReadAccessorInts(int accessorIndex)
    {
        var accessor = accessors[accessorIndex];
        if (accessor.Normalized) throw new InvalidDataException($"Integer accessor {accessorIndex} is normalized and cannot represent joint indices.");
        var view = bufferViews[accessor.BufferView];
        var componentCount = ComponentCount(accessor.Type);
        var componentSize = ComponentSize(accessor.ComponentType);
        var elementSize = componentSize * componentCount;
        var stride = view.ByteStride > 0 ? view.ByteStride : elementSize;
        var start = view.ByteOffset + accessor.ByteOffset;
        var values = new int[accessor.Count * componentCount];
        for (var element = 0; element < accessor.Count; element++)
        {
            var elementStart = start + element * stride;
            for (var component = 0; component < componentCount; component++)
                values[element * componentCount + component] = ReadInteger(binary, elementStart + component * componentSize, accessor.ComponentType);
        }
        return values;
    }

    public GltfAccessorAudit DescribeAccessor(int accessorIndex)
    {
        var accessor = accessors[accessorIndex];
        var view = accessor.BufferView >= 0 ? bufferViews[accessor.BufferView] : null;
        var componentSize = ComponentSize(accessor.ComponentType);
        var componentCount = ComponentCount(accessor.Type);
        return new GltfAccessorAudit(
            accessorIndex,
            accessor.BufferView,
            accessor.ByteOffset,
            view?.ByteOffset ?? 0,
            view?.ByteStride ?? 0,
            view?.ByteStride > 0 ? view.ByteStride : componentSize * componentCount,
            accessor.ComponentType,
            accessor.Normalized,
            accessor.Count,
            accessor.Type,
            componentSize,
            componentCount);
    }

    public int[] ReadIndices(int accessorIndex)
    {
        var accessor = accessors[accessorIndex];
        var view = bufferViews[accessor.BufferView];
        var componentSize = ComponentSize(accessor.ComponentType);
        var stride = view.ByteStride > 0 ? view.ByteStride : componentSize;
        var start = view.ByteOffset + accessor.ByteOffset;
        var indices = new int[accessor.Count];
        for (var index = 0; index < accessor.Count; index++)
        {
            var position = start + index * stride;
            indices[index] = accessor.ComponentType switch
            {
                5121 => binary[position],
                5123 => BitConverter.ToUInt16(binary, position),
                5125 => checked((int)BitConverter.ToUInt32(binary, position)),
                _ => throw new InvalidDataException($"Unsupported index component type {accessor.ComponentType}")
            };
        }
        return indices;
    }

    public byte[] ReadImageBytes(int imageIndex)
    {
        var image = images[imageIndex];
        if (image.BufferView < 0) throw new InvalidDataException("External image URIs are not supported by this phase-one loader.");
        var view = bufferViews[image.BufferView];
        return binary.AsSpan(view.ByteOffset, view.ByteLength).ToArray();
    }

    public int GetImageIndexForTexture(int textureIndex)
    {
        var textures = Array(root, "textures");
        if (textureIndex < 0 || textureIndex >= textures.Count) return -1;
        return Int(textures[textureIndex], "source", -1);
    }

    public float GetAccessorMax(int accessorIndex, float fallback)
    {
        var accessor = accessors[accessorIndex];
        return accessor.Max.Length > 0 ? accessor.Max.Max() : fallback;
    }

    public float GetAccessorMin(int accessorIndex, float fallback)
    {
        var accessor = accessors[accessorIndex];
        return accessor.Min.Length > 0 ? accessor.Min.Min() : fallback;
    }

    private IReadOnlyList<GltfNode> ReadNodes()
    {
        var nodes = new List<GltfNode>();
        foreach (var element in Array(root, "nodes"))
        {
            var node = new GltfNode
            {
                Name = String(element, "name", "node"),
                Mesh = Int(element, "mesh", -1),
                Skin = Int(element, "skin", -1),
                LocalTransform = ReadNodeTransform(element),
                HasExplicitMatrix = TryGet(element, "matrix", out _)
            };
            if (TryGet(element, "matrix", out _))
            {
                if (!node.LocalTransform.Decompose(out var matrixScale, out var matrixRotation, out var matrixTranslation))
                {
                    matrixScale = Vector3.One;
                    matrixRotation = Quaternion.Identity;
                    matrixTranslation = Vector3.Zero;
                }
                node.Translation = matrixTranslation;
                node.Rotation = matrixRotation;
                node.Scale = matrixScale;
            }
            else
            {
                node.Translation = Vector3FromArray(GetArray(element, "translation"), Vector3.Zero);
                node.Rotation = QuaternionFromArray(GetArray(element, "rotation"), Quaternion.Identity);
                node.Scale = Vector3FromArray(GetArray(element, "scale"), Vector3.One);
            }
            node.Children.AddRange(Array(element, "children").Select(child => child.GetInt32()));
            nodes.Add(node);
        }
        for (var parent = 0; parent < nodes.Count; parent++)
            foreach (var child in nodes[parent].Children)
                if (child >= 0 && child < nodes.Count) nodes[child].ParentIndex = parent;
        return nodes;
    }

    private IReadOnlyList<GltfMesh> ReadMeshes()
    {
        var meshes = new List<GltfMesh>();
        foreach (var meshElement in Array(root, "meshes"))
        {
            var mesh = new GltfMesh { Name = String(meshElement, "name", "mesh") };
            foreach (var primitiveElement in Array(meshElement, "primitives"))
            {
                var primitive = new GltfPrimitive
                {
                    Indices = Int(primitiveElement, "indices", -1),
                    Material = Int(primitiveElement, "material", -1)
                };
                if (TryGet(primitiveElement, "attributes", out var attributes))
                {
                    foreach (var property in attributes.EnumerateObject()) primitive.Attributes[property.Name] = property.Value.GetInt32();
                }
                mesh.Primitives.Add(primitive);
            }
            meshes.Add(mesh);
        }
        return meshes;
    }

    private IReadOnlyList<GltfMaterial> ReadMaterials()
    {
        var materials = new List<GltfMaterial>();
        foreach (var materialElement in Array(root, "materials"))
        {
            var material = new GltfMaterial
            {
                Name = String(materialElement, "name", "material"),
                DoubleSided = Bool(materialElement, "doubleSided", false),
                DiffuseColor = ColorFromArray(GetArrayProperty(materialElement, "pbrMetallicRoughness", "baseColorFactor"), Color.White),
                DiffuseTexture = TextureIndex(GetArrayProperty(materialElement, "pbrMetallicRoughness", "baseColorTexture"))
            };

            if (material.DiffuseTexture < 0 && TryGet(materialElement, "extensions", out var extensions) &&
                TryGet(extensions, "KHR_materials_pbrSpecularGlossiness", out var specularGlossiness))
            {
                material.DiffuseColor = ColorFromArray(GetArray(specularGlossiness, "diffuseFactor"), Color.White);
                material.DiffuseTexture = TextureIndex(GetArray(specularGlossiness, "diffuseTexture"));
            }
            materials.Add(material);
        }
        return materials;
    }

    private IReadOnlyList<GltfSkin> ReadSkins()
    {
        var skins = new List<GltfSkin>();
        foreach (var skinElement in Array(root, "skins"))
        {
            var skin = new GltfSkin
            {
                Name = String(skinElement, "name", "skin"),
                Skeleton = Int(skinElement, "skeleton", -1),
                InverseBindMatricesAccessor = Int(skinElement, "inverseBindMatrices", -1)
            };
            skin.Joints.AddRange(Array(skinElement, "joints").Select(joint => joint.GetInt32()));
            if (skin.InverseBindMatricesAccessor >= 0)
            {
                var inverseBind = ReadAccessor(skin.InverseBindMatricesAccessor);
                for (var index = 0; index < skin.Joints.Count; index++)
                    skin.InverseBindMatrices.Add(MatrixFromGltf(inverseBind, index * 16));
            }
            skins.Add(skin);
        }
        return skins;
    }

    private IReadOnlyList<GltfAnimation> ReadAnimations()
    {
        var animations = new List<GltfAnimation>();
        foreach (var animationElement in Array(root, "animations"))
        {
            var animation = new GltfAnimation { Name = String(animationElement, "name", "animation") };
            var samplers = Array(animationElement, "samplers");
            foreach (var channelElement in Array(animationElement, "channels"))
            {
                var samplerIndex = Int(channelElement, "sampler", -1);
                if (samplerIndex < 0 || samplerIndex >= samplers.Count || !TryGet(channelElement, "target", out var target)) continue;
                var sampler = samplers[samplerIndex];
                var inputAccessor = Int(sampler, "input", -1);
                var outputAccessor = Int(sampler, "output", -1);
                var node = Int(target, "node", -1);
                var path = String(target, "path", "rotation");
                if (inputAccessor < 0 || outputAccessor < 0 || node < 0) continue;

                var times = ReadAccessor(inputAccessor);
                var values = ReadAccessor(outputAccessor);
                var components = ComponentCount(accessors[outputAccessor].Type);
                animation.Tracks.Add(new GltfTrack
                {
                    Node = node,
                    Path = path,
                    Interpolation = String(sampler, "interpolation", "LINEAR"),
                    Times = times,
                    Values = values,
                    Components = components
                });
                if (times.Length > 0) animation.Duration = MathF.Max(animation.Duration, times[^1]);
            }
            animations.Add(animation);
        }
        return animations;
    }

    private static Matrix ReadNodeTransform(JsonElement element)
    {
        if (TryGet(element, "matrix", out var matrix)) return GltfTransform.FromGltfMatrix(matrix.EnumerateArray().Select(value => value.GetSingle()).ToArray(), 0);
        var translation = Vector3FromArray(GetArray(element, "translation"), Vector3.Zero);
        var rotation = QuaternionFromArray(GetArray(element, "rotation"), Quaternion.Identity);
        var scale = Vector3FromArray(GetArray(element, "scale"), Vector3.One);
        return GltfTransform.FromTrs(translation, rotation, scale);
    }

    private static Matrix MatrixFromGltf(float[] values, int offset)
        => GltfTransform.FromGltfMatrix(values, offset);

    private static float ReadComponent(byte[] data, int offset, int componentType, bool normalized)
    {
        var value = componentType switch
        {
            5120 => (sbyte)data[offset],
            5121 => data[offset],
            5122 => BitConverter.ToInt16(data, offset),
            5123 => BitConverter.ToUInt16(data, offset),
            5125 => BitConverter.ToUInt32(data, offset),
            5126 => BitConverter.ToSingle(data, offset),
            _ => throw new InvalidDataException($"Unsupported accessor component type {componentType}")
        };
        if (!normalized) return value;
        return componentType switch
        {
            5120 => MathF.Max(value / 127f, -1f),
            5121 => value / 255f,
            5122 => MathF.Max(value / 32767f, -1f),
            5123 => value / 65535f,
            5125 => value / 4294967295f,
            _ => value
        };
    }

    private static int ReadInteger(byte[] data, int offset, int componentType) => componentType switch
    {
        5121 => data[offset],
        5123 => BitConverter.ToUInt16(data, offset),
        5125 => checked((int)BitConverter.ToUInt32(data, offset)),
        _ => throw new InvalidDataException($"Unsupported integer accessor component type {componentType}")
    };

    private static int ComponentSize(int componentType) => componentType switch
    {
        5120 or 5121 => 1,
        5122 or 5123 => 2,
        5125 or 5126 => 4,
        _ => throw new InvalidDataException($"Unsupported accessor component type {componentType}")
    };

    private static int ComponentCount(string type) => type switch
    {
        "SCALAR" => 1,
        "VEC2" => 2,
        "VEC3" => 3,
        "VEC4" => 4,
        "MAT2" => 4,
        "MAT3" => 9,
        "MAT4" => 16,
        _ => throw new InvalidDataException($"Unsupported accessor type {type}")
    };

    private static List<JsonElement> Array(JsonElement element, string property)
    {
        return TryGet(element, property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToList()
            : new List<JsonElement>();
    }

    private static JsonElement[] GetArray(JsonElement element, string property)
    {
        return TryGet(element, property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToArray()
            : System.Array.Empty<JsonElement>();
    }

    private static JsonElement[] GetArrayProperty(JsonElement element, string parentProperty, string property)
    {
        return TryGet(element, parentProperty, out var parent) ? GetArray(parent, property) : System.Array.Empty<JsonElement>();
    }

    private static bool TryGet(JsonElement element, string property, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out value)) return true;
        value = default;
        return false;
    }
    private static int Int(JsonElement element, string property, int fallback) => TryGet(element, property, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : fallback;
    private static bool Bool(JsonElement element, string property, bool fallback)
    {
        return TryGet(element, property, out var value) && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False)
            ? value.GetBoolean()
            : fallback;
    }
    private static string String(JsonElement element, string property, string fallback) => TryGet(element, property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : fallback;
    private static int TextureIndex(JsonElement[] value) => value.Length > 0 && TryGet(value[0], "index", out var index) ? index.GetInt32() : -1;

    private static Vector3 Vector3FromArray(JsonElement[] values, Vector3 fallback) => values.Length >= 3 ? new Vector3(values[0].GetSingle(), values[1].GetSingle(), values[2].GetSingle()) : fallback;
    private static Quaternion QuaternionFromArray(JsonElement[] values, Quaternion fallback) => values.Length >= 4 ? new Quaternion(values[0].GetSingle(), values[1].GetSingle(), values[2].GetSingle(), values[3].GetSingle()) : fallback;
    private static Color ColorFromArray(JsonElement[] values, Color fallback) => values.Length >= 3 ? new Color(values[0].GetSingle(), values[1].GetSingle(), values[2].GetSingle(), values.Length >= 4 ? values[3].GetSingle() : 1f) : fallback;

    private sealed record AccessorInfo(int BufferView, int ByteOffset, int ComponentType, int Count, string Type, bool Normalized, float[] Min, float[] Max)
    {
        public static AccessorInfo Read(JsonElement element) => new(
            Int(element, "bufferView", -1), Int(element, "byteOffset", 0), Int(element, "componentType", 5126),
            Int(element, "count", 0), String(element, "type", "SCALAR"), Bool(element, "normalized", false),
            GetArray(element, "min").Select(value => value.GetSingle()).ToArray(), GetArray(element, "max").Select(value => value.GetSingle()).ToArray());
    }

    private sealed record BufferViewInfo(int ByteOffset, int ByteLength, int ByteStride)
    {
        public static BufferViewInfo Read(JsonElement element) => new(Int(element, "byteOffset", 0), Int(element, "byteLength", 0), Int(element, "byteStride", 0));
    }

    private sealed record ImageInfo(int BufferView, string MimeType)
    {
        public static ImageInfo Read(JsonElement element) => new(Int(element, "bufferView", -1), String(element, "mimeType", "application/octet-stream"));
    }

    public void Dispose() => document.Dispose();
}

public sealed class GltfNode
{
    public string Name { get; init; } = "node";
    public int Mesh { get; init; } = -1;
    public int Skin { get; init; } = -1;
    public Matrix LocalTransform { get; init; } = Matrix.Identity;
    public bool HasExplicitMatrix { get; init; }
    public int ParentIndex { get; internal set; } = -1;
    public Vector3 Translation { get; set; }
    public Quaternion Rotation { get; set; } = Quaternion.Identity;
    public Vector3 Scale { get; set; } = Vector3.One;
    public List<int> Children { get; } = new();
}

public sealed record GltfAccessorAudit(
    int Index,
    int BufferView,
    int AccessorByteOffset,
    int BufferViewByteOffset,
    int ByteStride,
    int EffectiveByteStride,
    int ComponentType,
    bool Normalized,
    int Count,
    string Type,
    int ComponentSize,
    int ComponentCount);

public sealed class GltfMesh
{
    public string Name { get; init; } = "mesh";
    public List<GltfPrimitive> Primitives { get; } = new();
}

public sealed class GltfPrimitive
{
    public Dictionary<string, int> Attributes { get; } = new(StringComparer.Ordinal);
    public int Indices { get; init; } = -1;
    public int Material { get; init; } = -1;
}

public sealed class GltfMaterial
{
    public string Name { get; init; } = "material";
    public bool DoubleSided { get; init; }
    public Color DiffuseColor { get; set; } = Color.White;
    public int DiffuseTexture { get; set; } = -1;
}

public sealed class GltfSkin
{
    public string Name { get; init; } = "skin";
    public int Skeleton { get; init; } = -1;
    public int InverseBindMatricesAccessor { get; init; } = -1;
    public List<int> Joints { get; } = new();
    public List<Matrix> InverseBindMatrices { get; } = new();
}

public sealed class GltfAnimation
{
    public string Name { get; init; } = "animation";
    public float Duration { get; set; }
    public List<GltfTrack> Tracks { get; } = new();
}

public sealed class GltfTrack
{
    public int Node { get; init; }
    public string Path { get; init; } = "rotation";
    public string Interpolation { get; init; } = "LINEAR";
    public float[] Times { get; init; } = Array.Empty<float>();
    public float[] Values { get; init; } = Array.Empty<float>();
    public int Components { get; init; }
}

public static class GltfTransform
{
    /// <summary>
    /// glTF matrices are column-vector matrices serialized column-major. MonoGame's
    /// Vector3.Transform uses row vectors. Directly placing the serialized 16 values
    /// into a MonoGame Matrix therefore produces the mathematical transpose needed by
    /// the row-vector runtime; this is an intentional conversion, not an arbitrary
    /// visual transpose.
    /// </summary>
    public static Matrix FromGltfMatrix(float[] values, int offset)
    {
        if (values.Length - offset < 16) throw new ArgumentException("A glTF MAT4 requires 16 values.", nameof(values));
        return new Matrix(
            values[offset + 0], values[offset + 1], values[offset + 2], values[offset + 3],
            values[offset + 4], values[offset + 5], values[offset + 6], values[offset + 7],
            values[offset + 8], values[offset + 9], values[offset + 10], values[offset + 11],
            values[offset + 12], values[offset + 13], values[offset + 14], values[offset + 15]);
    }

    public static Matrix FromTrs(Vector3 translation, Quaternion rotation, Vector3 scale)
    {
        var x = rotation.X;
        var y = rotation.Y;
        var z = rotation.Z;
        var w = rotation.W;
        var xx = x * x;
        var yy = y * y;
        var zz = z * z;
        var xy = x * y;
        var xz = x * z;
        var yz = y * z;
        var wx = w * x;
        var wy = w * y;
        var wz = w * z;

        // glTF stores column-vector transforms. MonoGame transforms row vectors,
        // so this is the transposed rotation multiplied by scale and translation.
        var r00 = 1f - 2f * (yy + zz);
        var r01 = 2f * (xy - wz);
        var r02 = 2f * (xz + wy);
        var r10 = 2f * (xy + wz);
        var r11 = 1f - 2f * (xx + zz);
        var r12 = 2f * (yz - wx);
        var r20 = 2f * (xz - wy);
        var r21 = 2f * (yz + wx);
        var r22 = 1f - 2f * (xx + yy);

        return new Matrix(
            r00 * scale.X, r10 * scale.X, r20 * scale.X, 0f,
            r01 * scale.Y, r11 * scale.Y, r21 * scale.Y, 0f,
            r02 * scale.Z, r12 * scale.Z, r22 * scale.Z, 0f,
            translation.X, translation.Y, translation.Z, 1f);
    }
}
