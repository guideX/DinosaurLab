# Dinosaur Walking Lab

Phase 1 is a small MonoGame WindowsDX inspection scene for the supplied dinosaur assets. The current subject is the T-Rex from `dino_models/trex/source/Rampaging T-Rex.glb`.

The runtime uses a small direct glTF reader rather than converting the asset through a static-only content path. It reads the T-Rex skin, inverse bind matrices, embedded texture, and embedded animation metadata. Phase 1 deliberately displays the validated rest pose: the clips are preserved and audited, but skeletal playback is deferred until the pose evaluator is safe to enable. No procedural walk cycle is used.

## Run

From the repository root:

```powershell
dotnet run --project DinosaurLab.csproj
```

The application targets MonoGame `3.8.5` on `net8.0-windows7.0` and builds a WindowsDX desktop executable.

## Controls

- Right mouse button + drag: orbit the inspection camera
- Mouse wheel: zoom
- `WASD` or arrow keys: translate the subject around the field and face the movement direction
- `R`: reset the subject and camera
- `Escape`: exit

Subject translation is laboratory navigation only; it is not presented as a walking animation.

The window title reports the selected subject, skin/joint counts, embedded clip count, active pose state, and approximate FPS. The full forensic inventory and selection rationale are in [`docs/asset-audit.md`](docs/asset-audit.md).

## Scene

The scene contains a procedural green ground plane, blue clear background, directional daylight, and three lightweight rock props loaded from `environment_models/rocks_set2.glb`. The large grass-chunk and monolithic night forest packages were not required for this milestone.
