# JUST BAD — Milestone 1 tech plan

*World streaming, terrain, ocean and rendering — plus the foundations everything else stands on.*

**Progress (2026-11-29):** M1.1 ✅ · M1.2 ✅ (OriginLab PASS) · M1.3 ✅ first pass (TerrainLab, D11) · M1.4 ✅ first pass: streaming, surfaces, collision (D12–D14; horizon beyond 72 km and geomorphing still open) · M1.5 ✅ first pass: ocean, buoyancy, underwater, terrain textures (D15–D16) · M1.6 ✅ first pass: sky, time of day, weather, rain, presets (D17–D18) · M1.7 ✅ asset import, 9 samples from 5 generators (D19). · M1.8 ✅ benchmark: 280 fps avg / 0 hitches at 1080p, 200 fps at 1440p-equivalent (D21, D23). **Milestone 1 closed 2026-11-30.**

2026-11-29, Sage. Inputs: [design document](JUST_BAD_Design_Document.md), [map proposal](map/vardessa_map_v1.webp),
[repo survey](REPO_SURVEY.md). Status: **proposal, awaiting Tom's OK.**

## 1. Goal

By the end of M1 you can launch the game, spawn on a real island of the Vardessa Archipelago, and fly a debug camera
from one corner of the 64 × 64 km world to the other at aircraft speed — over streamed terrain, along coastlines with
breaking surf, through a day/night cycle — with **no jitter, no visible rebasing, no seams and no hitches**.

Nothing gameplay-shaped yet (no character, vehicles or Rig — that's M2–M4), but every system that comes later plugs into
what M1 builds: coordinates, streaming, terrain height/collision queries, water queries, asset import.

## 2. Baseline platform

| Item | Decision |
|---|---|
| Engine | Godot **4.7.2 .NET** (official build, in `.tools/godot/`, verified SHA-512) |
| Language | C#, .NET 8 target (what `Godot.NET.Sdk/4.7.2` ships with; .NET 9/10 SDKs installed build it fine) |
| Renderer | Forward+ |
| Physics | **Jolt** (built into Godot 4.4+, used by `river`) |
| Precision | **Standard single-precision Godot + double world coordinates + floating origin** (Thornwake's proven approach). No custom engine build. |
| Reference PC | Tom's: RTX 3080, Ryzen 9 5950X, 32 GB. Target **60 fps at 1440p, High preset** for M1 scenes. |

## 3. Project layout

```
JustBad/
  docs/                  design, plans, DECISIONS.md, survey, map
  JustBad.sln
  Core/                  pure C#, NO Godot types — world math, generation, simulation, asset manifests
    JustBad.Core.csproj
  Game/                  the Godot project (project.godot, scenes, shaders, Godot-side C#)
    JustBad.csproj
  Tests/Core.Tests/      headless tests for Core (dotnet run / dotnet test, no editor needed)
  tools/                 bake scripts, asset fetch/convert scripts, launch .cmd files
  assets/                imported generator output (GLB + .noor.json + recipe), versioned
  refs/                  read-only reference clones (git-ignored)
  .tools/                Godot binaries (git-ignored)
```

Rule borrowed from `river` and DeadRecon: **anything that can be pure C# lives in `Core/`** and gets headless tests.
`Game/` is the thin Godot layer that draws and plays it. That keeps world generation, simulation and the faction sim
testable without opening the editor — and understandable to whichever AI inherits this mess.

## 4. Work packages

Ordered; each ends with something Tom can run and look at.

### M1.1 — Skeleton and tooling
- `git init`, `.gitignore` (refs, .tools, .godot, bin/obj), solution with Core / Game / Tests.
- Launch scripts in `tools/` (`RUN_GAME.cmd`, `RUN_LAB.cmd <scene>`, `RUN_TESTS.cmd`) using the local Godot.
- `docs/DECISIONS.md` (numbered decisions with reasons, studio habit).
- Headless smoke: the game starts with `--headless`, loads a scene, prints a pass marker, exits 0.

### M1.2 — World coordinates and the Origin Service
The single most important foundation. Built once, correctly, so the Recovery Rig never launches a tractor into orbit.

- `Core/World/WorldPos` — double X/Y/Z world position (metres; +X east, +Z south, +Y up — matches glTF/Godot and BadBuilding).
- `Core/World/WorldCell` — integer cell addressing (512 m terrain tiles, 64 m snap grid).
- `Game/World/OriginService` — owns the current origin. **Every** positioned thing that persists across frames
  (streamed tiles, physics bodies, cables, particles, decals, NPC dots) registers an `IOriginShiftable` once.
  Rebase when the camera/focus is > 1 024 m from origin, snapping to 64 m; the shift happens in one place, in one
  physics-safe step (between physics ticks), for everyone.
- Shader global `world_origin` (double split into hi/lo floats) so ocean, clouds, noise and terrain textures use
  absolute coordinates and never jump.
- Conversion guard: converting a world position more than 8 km from origin into engine floats throws (Thornwake's rule —
  precision bugs fail loudly instead of jittering quietly).
- **Improvement over Thornwake:** Thornwake hand-shifts `_originX` in ~22 files. We centralise it from day one.
- Tests: round-trips at 0 / 32 / 64 km and negative coordinates, rebase correctness, 10 000 random rebase sequences.
- Lab: `OriginLab` — a rigid-body stack and a spinning pendulum at the far corner (60 km, 60 km) while the camera
  orbits and forces rebases every second. Pass = nothing twitches.

### M1.3 — World definition: from Tom's map to data
The map proposal is a picture; the game needs numbers. We author the archipelago as **layered masks + rules**,
not a giant hand-sculpted heightmap.

- `docs/map/vardessa_map_v1.webp` → traced into a **World Atlas** source (`Game/world/atlas/`):
  - `land.png` — land/sea mask (2048² for 64 km → 31.25 m/px).
  - `regions.png` — region ID per pixel (Port Aurora, Green Spine, Isla Brava, Red Basin, Saint Orlan, Northern Reach,
    Forgotten Keys, Cape Meridian).
  - `relief.png` — coarse elevation intent (sea floor, coast, lowland, hills, mountain, Mount Caldera's 2 463 m peak).
  - `features.json` — towns, airfields, ports, peaks, restricted zones, with world coordinates.
- First pass: Sage traces these semi-automatically from the map image (colour segmentation + hand cleanup), then Tom
  can repaint any PNG in any paint tool and the world regenerates.
- `Core/WorldGen/TerrainSampler` — deterministic `Height(x, z)`, `Normal`, `Biome`, `Slope` as a **pure function of
  world position + seed**: bicubic macro relief from the atlas + region-specific noise (ridged for the Spine, terraced
  pits for Red Basin, flat paddies for Isla Brava, cliffs for Northern Reach) + beach/reef shaping near the coast.
  Same approach Thornwake validated (macro raster + noise octaves; ~µs per sample).
- **Bake cache**: tiles sampled once into `user://cache/terrain/` (heights + splat), versioned by atlas hash + generator
  revision. Runtime never regenerates what it already has.
- Determinism: no `Math.Sin`-dependent results in persisted data (Thornwake's D-record on cross-platform drift) — integer
  hashing for noise seeds, tests freeze fingerprints per generator revision.

### M1.4 — Terrain streaming and rendering
- **Tiles:** 512 m terrain tiles in concentric LOD rings around the focus (Thornwake's ring streaming): high detail
  1 m spacing near the camera, geometric falloff outward; ~20 km of streamed rings.
- **Horizon land:** a single cheap far mesh to the world edge and beyond (the whole archipelago is visible from Mount
  Caldera — that view has to work).
- Workers: generation/meshing on background threads with a per-frame budget (ms, not count); main thread only uploads.
- **Collision residency:** HeightMapShape3D only for tiles near *physics observers* (player, active vehicles, active
  cables), not just the camera. Far vehicles become simulation "dots" (DeadRecon's rule), so they never fall through
  unloaded ground.
- **Material:** splat-blended PBR terrain shader (sand, wet sand, grass, jungle floor, rock, red laterite, mud, road
  dirt), triplanar on steep slopes, macro-variation to kill tiling, wetness parameter reserved for M1.6 rain.
- Queries API for later milestones: `Ground.HeightAt`, `Ground.Raycast`, `Ground.SurfaceAt` (for tyres and footsteps).

### M1.5 — Ocean and coast
- **Open ocean:** spectrum-based Gerstner waves (JONSWAP, as in Thornwake D48) with sea state from weather; anchored
  to world coordinates via `world_origin`.
- **CPU mirror** of the wave function (`Core/Water/Waves`) so buoyancy in M3 floats boats on the same surface you see
  (the `river` rule).
- **Coast:** shoreline foam, shoaling waves from a baked distance-to-shore + depth field; turquoise shallows over
  sand/reef, deep blue offshore — the archipelago's look depends on this.
- **Underwater:** fog/absorption, caustics on the seabed near shore (diving comes later; the view must not break).
- Rivers/lakes: **not M1** (the map shows few). Port the `river` flow-map approach when needed.

### M1.6 — Sky, light and weather
- Physical sky + sun/moon, **dynamic time of day** (accelerated clock, settable).
- Volumetric fog, layered clouds (Thornwake's tiered approach; volumetric clouds as High/Ultra option).
- Weather states: clear, overcast, rain (wet surfaces, puddles in terrain shader), storm. Wind vector exposed to
  vegetation, water and later aircraft.
- GI: **SDFGI** as the scalable default (open world, dynamic time of day), SSAO, SSR, cascaded shadows (4 cascades).
  VoxelGI/LightmapGI later for interiors only.
- Graphics settings scaffold: Low/Medium/High/Ultra presets controlling the above. Accessibility and the full menu are M11.

### M1.7 — Noor asset importer
Needed before M2, built now because it's isolated and unblocks everything.

- `Core/Assets/NoorManifest` — tolerant reader: Noor v0.2–v0.4 + v0.5 drafts (BadChopShop vehicle block, BadGun
  weapon block) + the two non-Noor schemas (`extras.badcharacters`, `extras.badzoo`). Issues reported per field,
  never crashes (NoorEngine `interchange.cpp` behaviour).
- `Game/Assets/NoorImporter` — Godot side: `EditorScenePostImport` for assets committed to `assets/`, turning
  markers into `Marker3D` with metadata, collision nodes into shapes (Godot's `-colonly`/`-convcolonly` handles most),
  LOD files into `VisibilityRange` chains. BadBuilding's `godot/addons/noor_interchange` is the reference.
- `tools/fetch_assets` — runs the generator CLIs (BadGun, BadCharacters, BadChopShop, BadZoo, BadBuilding) from
  `refs/` with pinned seeds into `assets/`. Generator repos stay untouched; their outputs are ours.
- Proof: an `AssetLab` scene showing one of each (character, gun, car, animal, building) correctly scaled and
  oriented, markers visualised.

### M1.8 — Flythrough and benchmark
- Debug free-fly camera (walk / 50 / 300 m/s / teleport to named places from `features.json`).
- Debug overlay: fps, frame-time graph, rebase count, resident tiles, worker queue, memory.
- `--benchmark` mode: scripted flight path across all eight regions, writes a CSV/summary (Thornwake BENCHMARK habit).

## 5. M1 acceptance (definition of done)

1. Full-speed (300 m/s) flight corner-to-corner across 64 km: no jitter, no visible origin shifts, no pop-in holes,
   no frame spikes > 33 ms on the reference PC.
2. Stack/pendulum `OriginLab` at (60 km, 60 km) stays perfectly still through 1 000 rebases.
3. All eight regions visibly distinct and recognisable from the map proposal; Mount Caldera view of the whole archipelago.
4. Ocean with breaking surf and foam on beaches; underwater view doesn't break.
5. Day/night cycle and rain run without seams or popping.
6. AssetLab shows one asset from each generator, correct scale/orientation.
7. Headless Core tests pass; headless game smoke passes.
8. Benchmark run ≥ 60 fps average at 1440p High on Tom's RTX 3080.

## 6. Out of scope for M1

Character/camera (M2), vehicles and aircraft (M3), Recovery Rig (M4), settlements and roads (M5), NPCs/factions (M6),
combat/destruction (M7), missions/cinematics (M8+). Vegetation: only a **placeholder scatter** (grass + simple palms/jungle
cards) so the world doesn't look bald; real vegetation needs its own design pass.

## 7. Risks

| Risk | Mitigation |
|---|---|
| Physics bodies across rebases (Jolt) | Centralised OriginService, shift between physics ticks, OriginLab acceptance test from day one. |
| 64 km of terrain memory | Streaming rings + bake cache + horizon mesh; never hold the whole world at full res. |
| Map-to-terrain looking procedural/bland | Region-specific shaping rules + paintable atlas masks Tom controls. |
| SDFGI quality/perf over a big world | Measure early in M1.6; fall back to tuned ambient + SSAO if needed. |
| Generator outputs never tested in Godot | AssetLab in M1.7 catches axis/scale/skin problems before M2 depends on them. |
| Scope creep (Noor 💜) | M1 acceptance list above is the contract; new ideas go to a backlog. |

## 8. Decisions for Tom

1. **Vertical-slice island.** Design doc §14 wants a small island with village, military installation, harbour, airfield.
   Proposal: build M1 on the **full 64 km atlas**, but polish one island first — candidate: a **northern part of Cape
   Meridian or a Forgotten Keys island** (small, varied, far from origin → precision tested for free). Your pick.
2. **Git/GitHub:** new repo `badsadcode/JustBad` (public or private?).
3. **Map:** OK for Sage to trace the atlas masks from `vardessa_map_v1.webp`, with you repainting later?
