---
name: rivermarch-unity
description: >
  Use for RiverMarch mobile Unity runtime, scenes, materials, shaders, FBX export and editor changes.
  Apply project constraints and verification gates. Read-only advice and skill edits need no Unity run.
---

# RiverMarch (三国行纪) — Unity 6.7 Mobile Development Workflow

## 1. Project & Toolchain Facts
- **Unity Project Root**: `E:\game-app` (Unity `6000.7.0f1`, URP `17.7.0`, New Input System `6.7.0`, `activeInputHandler: 1` — never use legacy `UnityEngine.Input`).
- **Unity Executable**: Follow `verify_unity.ps1` resolution (UNITY_EDITOR_PATH, Hub default, then F:\unity\unity). Use the version from ProjectVersion.txt.
- **Blender / Python Asset Pipeline**: `e:\game\.asset-env\Scripts\python.exe` (Blender 4.5.3 + NumPy; note: **no PIL/Pillow** — use `bpy.data.images` + `numpy`).
- **Hunyuan3D-2 Mini Standalone**: `E:\Hunyuan3D-2-Mini\` (RTX 5060 8GB, CUDA 12.8).
- **Art Direction**: Preserve existing realistic scenes. Use [the stylized Three Kingdoms guide](../blender-production/references/style.md) for new stylized work. Offline samples under Artifacts/Studio use Blender verification only. Apply Unity gates when publishing into Assets.
- **Target Platforms**: Android/iOS mobile app (plus PC & Android emulators like MuMu 12 / 雷电 9).

## 2. Three-Source Asset Pipeline

**Local stylized battlefield.** With the matching 4012, 4015 and 4030 packs under Assets/RawAssets, run `python Tools/Studio/extract_battle.py`. Unity menu `RiverMarch/Battle art/Apply to MobileBattleSlice` saves direct scene bindings, preview poses, simplified bodies and BAT meshes. SetupAll also applies these when staged. Sources and generated assets stay in ignored Assets/ThirdParty/Synty. Keep the locally bound MobileBattleSlice scene out of public commits. Generate a portable scene via SetupAll in a separate checkout without private art. The original prefabs, rig and animation texture are inputs for rebuilds.

1. **Realistic Environment Base**: Free commercial **CC0 1.0** (Poly Haven / ambientCG 1K/2K PBR maps & skies, stored in `Assets/Art/CC0/` with `LICENSE_CC0.json`). Never build low-poly cone trees or smooth sphere rocks.
2. **Rig & Locomotion**: Standard `Unity Humanoid` base bodies (`MPFB2` / Blender) + **Mixamo / open mocap** clips (avoid hand-keyed procedural animations for final combat).
3. **Unique Three Kingdoms Pieces**: Local **Hunyuan3D-2 Mini** for modular helmets, pauldrons, capes, hero heads, weapons, banners, and signature landmarks — attached to the shared rig rather than monolithic glued statues.

## 3. Mandatory 4-Gate Verification Loop
Every meaningful change to assets, shaders, scripts, or scenes MUST pass:
1. **Scriptable & Reproducible**: Put scene/material/prefab wiring inside `Assets/Editor/RiverMarchSetup.cs` (never rely on manual one-off Inspector clicks).
2. **Process 1 — Build & Save (`SetupAll`)**:
   - Check `Get-Process Unity` first (batchmode fails if the project is open in GUI).
   - Invoke Unity via `Start-Process -Wait -PassThru` (Unity is a GUI-subsystem binary; plain `& Unity.exe` returns early).
   - Run **without `-nographics`** when capturing GPU screenshots.
3. **Process 2 — Cold-Boot Verify (`CaptureOnly`)**:
   - **NEVER trust a screenshot taken in the same Unity process that ran `SetupAll()`!**
   - Launch a **second, completely fresh** Unity process executing `RiverMarch.Editor.RiverMarchSetup.CaptureOnly` (or run `E:\game-app\verify_unity.ps1`).
   - Confirm: `ExitCode == 0`, 0 `error CS`, 0 `warning CS`, 0 `Shader error`, 0 `Exception`, `VolumeProfile validComponents=4/4`, and healthy `meanRGB` with `whiteFrac` near `0%`.
4. **Visual Inspection**: Inspect all current screenshots under the archive path printed by verify_unity.ps1.
   Check diagnostic lines even after a zero exit. Failed runs leave evidence at the project root.
   Combat changes also require a separate CombatPlayModeTests run. Inspect the XML and PNGs,
   then use Tools/Verification/Archive-Results.ps1 -Scope PlayMode after Unity exits.

## 4. Unity 6.7 / URP 17 / Blender Iron Laws (Hard-Won Traps)
- **Persist `VolumeComponent` sub-assets**: Calling `profile.Add<T>(true)` alone does NOT save the component to disk — on reopen it serializes as `{fileID: 0}` and kills ACES tonemapping! Always follow with `comp.hideFlags = HideFlags.HideInHierarchy | HideFlags.HideInInspector; AssetDatabase.AddObjectToAsset(comp, profile);`.
- **Never ship un-clamped HDRI `.hdr` skies directly**: Raw Poly Haven `.hdr` sun pixels can exceed `159,000` (above FP16 `half` max `65,504`), overflowing to `+Infinity` in `ReflectionProbe` / `Bloom` and causing a **full-screen pure white flash** on cold boot. Always ACES-bake offline into an FP16-safe 2K sRGB panoramic PNG (and use `AmbientMode.Trilight` for deterministic ambient without baked GI).
- **Guard custom URP HLSL shaders against `NaN`/`INF`**: Always clamp final HDR color (`min(col, half3(12,12,12))`), use `pow(max(x, 0.0001), p)`, pick a safe tangent axis when `abs(n.x) >= 0.9`, and omit `_MAIN_LIGHT_SHADOWS_SCREEN` unless using `ComputeScreenPos`.
- **Stop runtime `ParticleSystem` before editing `duration`**: `go.AddComponent<ParticleSystem>()` starts playing immediately (`playOnAwake = true`). Always call `ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear)` before writing `main.playOnAwake` or `main.duration`.
- **URP 17 SRP Batcher**: Keep `mat.enableInstancing = false` on normal URP/Lit materials (except explicit `DrawMeshInstanced` foliage like `URP_WindGrass`) to prevent frame-1 constant-buffer scrambling in Unity 6.7.
- **Unity 6.7 API deprecations**:
  - Use `FindAnyObjectByType<T>()` (not `FindFirstObjectByType<T>()`).
  - Use `FindObjectsByType<T>()` (not `FindObjectsByType<T>(FindObjectsSortMode.None)`).
  - Use `TextureImporterAlphaSource.FromInput` (not `FromInputAlpha`).
  - Avoid mutable static fields on `MonoBehaviour`s (`Reload Domain` is disabled by default; triggers `UAL0010`/`UAL0013`).
- **Blender → Unity FBX export checklist**:
  - Import `bpy` **before** `bmesh` and `mathutils`.
  - Delete stray unparented glTF helper meshes (e.g. the 2m `Icosphere` bone display object).
  - After `bpy.ops.object.join()`, immediately run `bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)` so pivot resets to `(0, 0, 0)`.
  - Extend watchtower posts, tent skirts, and brazier legs below `z = 0` so nothing floats on sloped terrain.
  - Export characters with `axis_forward="Z", axis_up="Y"` so Unity forward is `+Z` and right hand stays `+X`.
  - Repack glTF `ORM` (`R=AO, G=Roughness, B=Metallic`) into Unity URP `MetallicSmoothness` (`RGB=Metallic, A=1-Roughness`) + `AO`.
  - Slice FBX animations using `mi.defaultClipAnimations[0].takeName` and `firstFrame` offset (never empty `takeName`).
  - Never use PowerShell 5.1 `Set-Content -Encoding UTF8` on `Packages/manifest.json` (adds BOM `65279`).
