# Dinosaur Walking Lab — Phase 1 Asset Audit

This report records direct inspection of every supplied dinosaur candidate and the environment candidates considered for the first scene. GLB files were parsed directly as glTF 2.0 containers, including JSON and binary buffer accessors. FBX files were imported with the locally available AssimpNetter tooling. Counts below are from the files, not filename or file-size guesses.

## Selection summary

| Candidate | Renderable | Meshes | Skin | Bones / joints | Animations | Materials | Suitability |
| --- | ---: | ---: | :---: | ---: | ---: | ---: | --- |
| Deinonychus GLB | yes | 3 | no | 0 | 0 | 3 | Static-only; no skin or clips |
| Deinonychus FBX | yes | 3 | no | 0 | 0 | 3 | Static-only; clean import but no rig |
| Indoraptor GLB | yes | 8 primitives | yes | 96 | 3 | 5 | Strong rig and clips; heavier multi-mesh asset |
| Indoraptor FBX | yes | 8 | yes | 80 per mesh reference | 3 | 5 | Equivalent animated source; external/missing texture references |
| T-Rex GLB | yes | 1 | yes | 71 | 5 | 1 | **Selected**; clean single skinned mesh with idle/run and embedded textures |

The primary subject is the T-Rex GLB. It is the strongest technical path for later locomotion because it has a valid skin, 71-joint skeleton, inverse bind matrices, a single renderable primitive, embedded texture data, and genuine `idle` and `run` clips. This choice is based on inspected structure rather than appearance or package size.

## Dinosaur candidates

### Deinonychus GLB

Source: `dino_models/deinonych/source/dinosaur.glb`

- One scene (`Sketchfab_Scene`), 7 nodes, 3 meshes/primitives.
- Approximately 16,968 vertices and 78,015 indices.
- Three materials, six textures, and six embedded images.
- Primitive attributes contain positions, normals, and texture coordinates only; there are no `JOINTS_0` or `WEIGHTS_0` attributes.
- No skins, joints, inverse bind matrices, skeleton root, morph targets, or animations.

This is a usable static render asset, not a proven rigged dinosaur.

### Deinonychus FBX

Source: `dino_models/deinonych/source/deino-low.fbx`

- Assimp import completed cleanly: one scene root, 4 nodes, 3 meshes.
- Approximately 16,968 vertices and 26,007 faces.
- Three materials, zero bones, zero animations, and no embedded textures in the FBX.
- The import exposed external texture references but did not resolve them from the source FBX in the audit utility.

The FBX is substantially the same static geometry as the Deinonychus GLB, but the GLB is technically superior for this repository because it embeds its images and is directly inspectable without external path resolution.

### Indoraptor GLB

Source: `dino_models/raptor_indoraptor/raptor_dinosaur_indoraptor.glb`

- One scene, 126 nodes, 8 mesh primitives.
- Approximately 48,170 vertices and 252,330 indices.
- Five materials, two textures, and two embedded images.
- One skin with skeleton root node 10 (`_rootJoint`), 96 joints, and an inverse-bind-matrix accessor with 96 matrices.
- The skinned primitives include `JOINTS_0` and `WEIGHTS_0`; mesh nodes 0–3 and node 121 reference the skin.
- No morph targets were reported.

Embedded animations:

| Clip | Duration | Channels | Track paths | Target nodes |
| --- | ---: | ---: | --- | ---: |
| `Armature\|eat` | 3.417 s | 94 | rotation 54, scale 15, translation 25 | 54 |
| `Armature\|idle` | 3.333 s | 115 | rotation 66, scale 10, translation 39 | 70 |
| `Armature\|roar` | 3.375 s | 81 | rotation 50, scale 7, translation 24 | 50 |

This is a valid animated candidate and remains a useful fallback or comparison asset for Phase 2.

### Indoraptor FBX

Source: `dino_models/raptor_indoraptor/source/raptorfbx.fbx`

- Assimp import completed cleanly: one scene root, 105 nodes, 8 meshes.
- Mesh vertex counts were 14,334; 964; 12,298; 12,298; 3,354; 3,354; 1,116; and 452, totalling 48,170 vertices.
- Five materials. Each mesh exposed 80 bone references, for 640 mesh-level bone references across the eight meshes.
- Three animations, with the same timing as the GLB: `Armature|eat` 82 ticks at 24 ticks/s = 3.417 s, `Armature|idle` 80 ticks at 24 = 3.333 s, and `Armature|roar` 81 ticks at 24 = 3.375 s.
- The FBX contains external references to `rap1.png` and `raptor.png`, plus a missing absolute reference to `C:\Users\New\Documents\glasss8s.jpg`; no embedded textures were available to the audit import.

The FBX confirms the GLB is not merely a static export: the two representations carry equivalent animated content. The GLB is preferable for the application because its skin data and images are self-contained and its glTF accessors expose the inverse bind matrices directly.

### T-Rex GLB

Source: `dino_models/trex/source/Rampaging T-Rex.glb`

- One scene, 75 nodes, one mesh/primitive.
- Approximately 7,036 vertices and 35,814 indices.
- Primitive attributes include `POSITION`, `NORMAL`, `TANGENT`, `TEXCOORD_0`, `JOINTS_0`, and `WEIGHTS_0`.
- One material with four embedded images. The material uses the `KHR_materials_pbrSpecularGlossiness` diffuse texture extension; the runtime handles that extension as the diffuse map.
- One skin with skeleton root node 4 and 71 joints (nodes 4–74).
- The inverse-bind-matrix accessor contains 71 matrices.
- No morph targets were reported.

Embedded animations:

| Clip | Duration | Channels | Track content |
| --- | ---: | ---: | --- |
| `run` | 9.267 s | 213 | 71 rotation, 71 translation, 71 scale tracks |
| `bite` | 10.967 s | 213 | 71 rotation, 71 translation, 71 scale tracks |
| `roar` | 9.000 s | 213 | 71 rotation, 71 translation, 71 scale tracks |
| `attack_tail` | 6.000 s | 213 | 71 rotation, 71 translation, 71 scale tracks |
| `idle` | 11.867 s | 213 | 71 rotation, 71 translation, 71 scale tracks |

These are genuine embedded skeletal clips. The application preserves all five clips and reports their count in the window title. A conservative CPU skinning path renders the T-Rex in a validated rest pose; animation playback is intentionally disabled in Phase 1 because the first evaluator attempt produced visibly incorrect deformation and should not be presented as a working walk/run system. No procedural walk cycle has been added.

## Environment candidates

### Rocks

- `environment_models/rocks_set2.glb`: one scene, 28 nodes, 12 meshes/primitives, approximately 21,311 vertices and 120,123 indices, two materials, six embedded PNG images, no skin or animation. Meshes 1, 2, and 3 are small rock/prop variants and are used in the scene.
- `environment_models/rocks-set2/source/rocksset2.fbx`: Assimp import completed cleanly with 14 nodes, 12 meshes, approximately 21,311 vertices and 40,041 faces, two materials, no bones/animations, and external absolute texture paths from the original authoring environment. The GLB is used because its images are embedded.

### Grass

`environment_models/simple_grass_chunks.glb` is valid but unnecessarily large for Phase 1: one scene, 20 nodes, 8 meshes, approximately 79,557 vertices and 233,898 indices, four materials, and 11 embedded images. It was not imported into the first scene; a procedural ground plane is cheaper and clearer for inspection.

### Forest

- `environment_models/forrest/a_forest_3_with_a_road_at_night_for_game.glb`: one scene, 2,878 nodes, 1,480 mesh primitives, approximately 141,546 vertices and 455,862 indices, three materials, five embedded images, and no skin/animation.
- `environment_models/forrest/source/лес3 crtn vjlba.fbx`: Assimp import completed with 1,396 nodes and 1,480 meshes, approximately 140,118 vertices and 151,954 faces, three materials, five embedded textures, and no bones/animations.

The forest is monolithic and dense for a small inspection lab, and the named package is night-oriented. It was intentionally omitted rather than allowed to dominate or block the milestone. The initial scene uses the procedural field and three rock variants instead.

## Runtime architecture

- `DinosaurGame.cs`: MonoGame shell, asset lookup, update/draw loop, title diagnostics, and disposal.
- `Assets/GltfAsset.cs`: direct GLB/glTF reader for buffers, accessors, materials, images, skins, nodes, and animation tracks.
- `Assets/SkinnedDinosaur.cs`: reusable CPU-skinned vertex buffer, rest-pose hierarchy evaluation, model placement, lighting, and preserved animation metadata.
- `Assets/StaticGltfProp.cs`: small static glTF mesh renderer used for rock variants with a shared decoded texture.
- `EnvironmentRenderer.cs`: procedural 90×90 green ground plane, blue clear background, directional daylight, and optional rock props.
- `OrbitCamera.cs` and `InputState.cs`: third-person inspection camera and edge/held input handling.

The project is a direct WindowsDX MonoGame application. It does not depend on Adam’s Lab and does not route the selected model through a static-only content conversion that would discard skinning or animation information.

## Outcome

**Outcome B — Strong foundation.** The supplied T-Rex has a proven valid skin/skeleton and five embedded animations, including `idle` and `run`. It renders correctly at a sensible scale and orientation in the first outdoor lab scene. Genuine skeletal playback is intentionally deferred after the audit and conservative rest-pose renderer were established; the exact clips, channels, durations, joints, and inverse bind matrices are preserved for the next phase.
