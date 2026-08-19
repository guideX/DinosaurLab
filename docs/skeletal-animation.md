# Dinosaur Lab Phase 2 skeletal animation

## Reproduced Phase 1 failure

The old evaluator was gated off by `PlayEmbeddedAnimations = false`, so the committed runtime showed only the rest pose. The controlled diagnostic re-enabled the old path in memory and evaluated `idle` at `0.37 * duration`.

The old bind/rest path was close after accounting for the asset's intentional scene scale (`RMS 0.004027`, maximum `0.023620` scene units). The animated result differed from the corrected pose by `RMS 2.404609`, maximum `4.335544` scene units. This is a deformation error, not evidence that the animation was merely moving.

The cause was the row-vector order of the skin palette. glTF's column-vector equation is `jointGlobal * inverseBind`. The runtime stores the mathematical transpose in MonoGame's row-vector convention, so the equivalent equation is `inverseBind * jointGlobal`. Phase 1 used `jointGlobal * inverseBind`, which happens to pass at bind because each pair is approximately inverse, but rotates animated vertices around incorrect pivots.

## Matrix and vector conventions

- glTF node and skin matrices are mathematical column-vector transforms serialized column-major.
- MonoGame `Vector3.Transform` treats vectors as row vectors; translations live in `M41/M42/M43`.
- The authoritative conversion is `GltfTransform.FromGltfMatrix`: the 16 serialized glTF values are placed directly into a MonoGame `Matrix`. Direct placement is intentional because the serialized column-major representation becomes the mathematical transpose required by the row-vector runtime.
- glTF TRS is `T * R * S` for column vectors. `GltfTransform.FromTrs` constructs the equivalent row-vector matrix `S * transpose(R) * transpose(T)`.
- For a child local matrix `L` and parent global matrix `P`, the row-vector global matrix is `L * P`.
- Quaternion channels use glTF `(x, y, z, w)` order, shortest-path slerp, and normalization.

The final CPU skinning equation is:

```text
skinMatrix[j] = inverseBind[j] * jointGlobal[j] * inverse(meshGlobal)
deformedPosition = sum(normalizedWeight[j] * (position * skinMatrix[j]))
renderWorld = meshGlobal * subjectWorld
```

The inverse mesh transform keeps skinning in mesh-local space and applies the mesh node exactly once during rendering. Normals use the inverse-transpose of the blended linear skin transform and are normalized after deformation.

## Bind-pose proof

The T-Rex has 7,036 vertices, 71 joints, and 71 inverse bind matrices. Evaluating every node at its bind/default transform and passing the source positions through the same CPU palette used for animation reproduces the source in scene space with:

```text
maximum position error: 0.000253
```

This is the regression invariant in `Tests/Program.cs`; the runtime also prints the result at startup. The old path and new path are both measured by the controlled test harness, so the scene scale is not mistaken for a skinning error.

## Asset attribute audit

For the T-Rex primitive:

- `JOINTS_0`: `VEC4`, unsigned byte (`5121`) indices decoded as integers, no normalization, effective stride 4 bytes.
- `WEIGHTS_0`: `VEC4`, component type `FLOAT`, not normalized, effective stride 16 bytes.
- There are four influences per vertex. No zero-total-weight vertices or invalid joint indices were found.
- Weight sums range from `0.894118` to `1.003922`; the evaluator reports this and defensively normalizes non-zero sums rather than silently assuming they are valid.

The accessor reader honors accessor offsets, buffer-view offsets, declared byte strides, normalized integer formats, and the joint index component type.

## Animation evaluator

The T-Rex clips are all `LINEAR` and contain rotation, translation, and scale channels for the 71 skin nodes. `LINEAR` and `STEP` are implemented. Translation and scale use linear interpolation; rotations use shortest-path normalized slerp. Single-key samplers, endpoints, and looping are handled without out-of-range access. `CUBICSPLINE` is rejected explicitly if encountered rather than being silently treated as linear.

The evaluator starts each frame from every node's bind/default TRS, applies only targeted properties, preserves untargeted components, then traverses the cached node hierarchy parent-first. Explicit matrix nodes remain matrix-authored unless an animation channel targets that node, in which case its decomposed default TRS is the starting value for the targeted animated properties. The supplied T-Rex animation targets only TRS-authored joint nodes.

## Playback and diagnostics

- `1` idle
- `2` run
- `3` bite
- `4` roar
- `5` attack_tail
- `Space` pause/resume
- `[` / `]` playback speed down/up
- `B` skeleton debug view
- `R` reset subject/camera

The window title reports clip, time/duration, speed, play state, joint count, optional environment status, and FPS. Skeleton debug draws parent-child lines and three-axis joint markers using the evaluated global pose.

## Root motion

The run clip's candidate root is skin skeleton node `4`, `bn_Spine.4`, which has a translation channel. Its global start-to-end displacement over one `9.267` second cycle is approximately `0.106161` scene units (`{-0.020893, 0.067617, -0.079130}`). The animation is therefore effectively in-place at the current scene scale, with small supplied root translation; Phase 2 preserves the supplied data and does not add a locomotion controller or silently discard root motion.

## Indoraptor portability probe

`Armature|idle` loads and evaluates through the same generic sampler, hierarchy, palette, and CPU skinning code for the 96-joint Indoraptor. It produces finite animated positions. Its bind comparison remains a bounded asset-specific blocker: the GLB combines a `0.01` model container scale with a `100` Armature scale while its inverse-bind data uses the opposite container convention for part of the hierarchy. The evaluator does not hard-code T-Rex node indices, but the Indoraptor asset needs an explicit exporter/container-scale normalization policy before it can be claimed as a bind-pose pass.

## Environment and performance

The procedural green ground is authoritative. Imported rocks are optional; if `environment_models/rocks_set2.glb` is absent or fails to load, startup continues and diagnostics say `procedural ground only`. No optional environment assets are added by Phase 2.

Animation data, node hierarchy, bind TRS, inverse bind matrices, sampler arrays, palette matrices, and CPU vertex buffers are cached. No GLB parsing, texture loading, hierarchy allocation, or large vertex-array allocation occurs per frame. The runtime title's FPS counter remains the performance measurement point while animation is running.
