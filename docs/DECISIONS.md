# JUST BAD — decisions

Numbered, newest last. Each records what was decided and why. Reverse a decision with a new entry, never by editing an old one.

## D1 — Reference repos are read-only (2026-11-29)
Ecosystem repos are cloned into `refs/` (git-ignored) and never modified. JUST BAD consumes their output files through
adapters inside this project. Why: Tom's rule and design doc §13 — don't sacrifice the generators for one game.

## D2 — Godot 4.7.2 .NET, official build, project-local (2026-11-29)
Downloaded from `godotengine/godot-builds` release `4.7.2-stable`, SHA-512 verified, kept in `.tools/godot/`.
Why: design doc engine choice; same version as Thornwake_Rewrite, DeadRecon and river, so their lessons apply directly.

## D3 — Single precision + double world coordinates + floating origin (2026-11-29)
No custom double-precision engine build. World positions are doubles in Core; a single OriginService rebases everything.
Why: Thornwake_Rewrite proved this approach on Godot 4.7.2 at far larger distances than 64 km; a custom C# double build
costs us engine upgrades and export templates forever.

## D4 — Asset visuals are swappable, gameplay data is ours (2026-11-29)
Vehicles, characters, weapons and buildings are gameplay objects that *attach* generator meshes. Why: BadChopShop's
looks are not final; changing a generator later must cost one adapter, not a rewrite.

## D5 — Pure-C# Core with headless tests (2026-11-29)
World math, generation, simulation and manifest parsing live in `Core/` without Godot types. Why: testable without the
editor (river/DeadRecon pattern), and understandable to whichever AI inherits this mess.

## D6 — Vehicle asset contract; adopt BadChopShop's v0.5 vehicle proposal (2026-11-29)
`docs/contracts/VEHICLE_ASSET_CONTRACT.md` states what a car file must contain for JUST BAD: per-panel nodes, mounts with
`fit` keys for swappable parts, entry/IK markers, Recovery Rig anchors, condition visuals, LODs. It adopts BadChopShop's
draft Noor v0.5 vehicle proposal unchanged and lists our additions for upstream instead of diverging.
Why: Tom wants Project-Zomboid-level swappable parts and characters entering cars; the current BadChopShop bodies don't
meet that, and the generator lives in its own repo, so JUST BAD defines the target and stays read-only.

## D7 — Vertical slice island: The Forgotten Keys (2026-11-29)
Tom's pick. The first island polished to slice quality is in the Forgotten Keys (south-east, ~45 km E / 59 km S of the
world origin). Why: small and varied (smugglers, wrecks, coves), and far enough from the origin that floating-origin
precision is exercised from day one. The whole 64 km atlas still exists around it at lower fidelity.

## D8 — World atlas traced from map v1 (2026-11-29)
`docs/map/vardessa_map_v1.webp` is traced semi-automatically (`tools/atlas/trace_map.py`) into paintable masks in
`Game/world/atlas/`: land, shallows, regions, plus `features.json`. Generated files are a starting point; once Tom
repaints a mask by hand, the hand-painted file wins and the tracer is not re-run over it. Elevation is NOT traced
(map shading is art, not data): it comes from region rules in the terrain sampler (M1.3).

## D9 — Project layout and test gates (2026-11-29)
`JustBad.sln` at the root; `Core/` (pure C#, net8.0), `Game/` (the Godot project, `res://` = `Game/`, references Core),
`Tests/Core.Tests/` (xunit). `tools/RUN_TESTS.cmd` is the gate before every push: Core tests, game build, headless smoke
(`--smoke`), and the OriginLab precision test at two cadences. Labs are reachable from the dev launcher and by
`--lab=<name>`; every lab that proves something has a headless `--test` mode that prints one `JUSTBAD_*` line and
exits non-zero on failure. Why: the river/Thornwake habit of scripted, headless evidence instead of "looked fine".

## D10 — Rebasing must not wake sleeping bodies (2026-11-29)
OriginLab found that teleporting bodies during a rebase wakes them (moving the ground wakes everything on it), and a
woken stack re-settles: a 10-crate tower sank ~2.5 mm per rebase and toppled within 100 rebases at a 2 s cadence.
Waking without moving reproduces it, so the shift itself was innocent. Fix in `OriginService.Apply`: record sleepers
before moving anything, move, `ForceUpdateTransform()` every collision object (Godot otherwise defers the physics
transform to just before the step, which re-wakes them), then set sleepers asleep. Result: 0.033 mm drift (float
rounding) over 1000 rebases. Consequence: physics bodies must be direct children of WorldRoot.

## D11 — Terrain is a pure function of (x, z, seed) driven by the atlas (2026-11-29)
`Core/Terrain/TerrainSampler` (revision 1): coast from an exact signed distance field of `land.png` (warped ±70 m by
noise so 31 m pixels never show), per-region rules (rise inland, hills, ridged mountains, cliffs) blended by region
weights blurred over ~1 km, then features from `features.json` (Mount Caldera cone with crater rim at 2,463 m, Red Basin
benched pit, flat Isla Brava plantations, Port Aurora runway), and a sea shelf lifted to 1–3 m where the atlas says
shallow. No state or caches, so any system can ask any point in any order. 2.4 µs per sample on one thread.
Noise is integer-hashed gradient noise (no Sin/Cos in the noise itself) for cross-machine determinism.
Atlas PNGs use Godot's "keep" importer so they ship as raw data; Core decodes them itself (no engine dependency).
Why: Thornwake's macro-raster-plus-noise approach, sized for a map Tom can repaint.

## D12 — First terrain streaming: LOD rings + one far mesh (2026-11-29)
`TerrainField`: 512 m tiles at 4/8/16/32 m spacing by distance within 6 km of the focus (kept inside the 8 km float
guard), built on worker threads, uploaded under a 6 ms/frame budget, skirts hide LOD cracks; plus one 128 m-spacing mesh
of the whole archipelago with a hole under the detailed rings for the horizon. Placeholder vertex colours and a
depth-tinted placeholder sea. Not yet: collision, geomorphing, real materials, vegetation (M1.4–M1.6).

## D13 — Surfaces: one rule set for pixels and physics (2026-11-29)
`Core/Terrain/TerrainSurface`: eight surfaces (sand, grass, jungle, rock, laterite, ash, fields, seabed) with blend
weights from region cover, slope (rock), altitude (ash), beach and waterline. The same weights feed the terrain shader
(per-vertex RGBA8 splats in CUSTOM0/1) and gameplay (`Ground.SurfaceAt` → footsteps, tyre grip, dust), so what you
see is what your tyres feel. The shader (`terrain.gdshader`) has no texture assets yet: colour + procedural detail
from one seamless noise texture at world-anchored scales, height-based blend sharpening, bump from the noise, macro
variation and wet darkening at the waterline. Real PBR textures can replace the per-surface detail without touching
the blend (downloading texture packs needs Tom's OK).

## D14 — Collision where physics happens, and nothing falls through (2026-11-29)
`TerrainCollision`: physics observers (camera/player, vehicles, loose bodies) register; every 512 m tile within 300 m
of one gets a 2 m `HeightMapShape3D` (257², uniform scale 2) built on a worker thread, released after 900 m. A
registered rigid body over a tile without collision is frozen until it arrives. Collision bodies are direct children of
WorldRoot (D10). `Ground` answers height/surface/raycast queries from the sampler anywhere, loaded or not.
Proof: `--lab=terrain --collision-test` drops 25 crates on the slice island (59 km from origin): all rest within
2 cm of the expected height. Lesson: headless `--fixed-fps` simulates faster than workers build, so the safety
freeze is load-bearing, not theoretical.

## D15 — Ocean: one Gerstner sum on CPU and GPU (2026-11-29)
`Core/Water/OceanWaves`: 32 Gerstner waves from a JONSWAP-shaped spectrum, scaled so the measured significant
height equals the requested one (tested at 0.36 / 1.52 / 3.32 m), steepness shared from a fold budget so crests
sharpen without looping (min Jacobian 0.62 in a storm), long waves calmed in shallow water. Phases are reduced mod 2π
in double on the CPU, origin and time included, and handed to the shader each frame, so waves don't jitter 60 km out
or after hours; a GPU-style float evaluation matches the CPU to the millimetre (test). `Ocean` (Game) draws one
camera-following grid (~1 m near, ~0.5 km at 30 km), bakes a 4 km depth field around the camera for shallows and
shore foam, refracts and absorbs what's below, foams on folding crests, switches to underwater fog, and applies
buoyancy from the same sum. Proof: `--float-test`, 12 wooden crates float within 16 cm of the wave surface.
Not yet: wakes, splashes, shore-parallel breaking waves, rivers (port `refs/river` later).

## D16 — Terrain textures: CC0 photos in two texture arrays (2026-11-29)
Tom approved downloading textures. Seven CC0 materials from ambientCG (1K), packed by `tools/textures/pack_terrain.py`
into `Game/assets/textures/terrain/` (albedo+roughness array, normal array; one slice per Surface; licence file
alongside). Each slice is tinted so its average colour becomes the palette colour (regions keep their identity),
two scales per slice against tiling, triplanar rock. Photo roughness made whole hillsides look like wet plastic at
grazing angles, so terrain roughness is clamped to ≥ 0.62 except at the wet waterline. Import step added to the run
scripts (`Game/.godot` is not in git).

## D17 — Sky, time of day and weather (2026-11-29)
`Core/Sky`: `SkyClock` puts Vardessa at 14° N from day 120 (sun rises 5:46, sets 18:15, 89.5° at noon; moon follows
the lunar phase). `Weather` is a pure function of game time and seed: 2–6 h spells of Clear/Fair/Overcast/Rain/Storm
drawn from tropical odds with memory, blended over 90 minutes; ground wetness integrates the last 8 h (rain soaks,
sun and wind dry). Stateless, so saving the clock saves the weather. `Atmosphere` (Game) drives a custom sky shader
(analytic gradient following the sun, sunset glow, sun/moon discs, stars, a world-anchored cloud deck at 1.6 km
drifting with the wind), sun/moon lights, ambient, distance and volumetric fog, rain particles, lightning flashes,
the ocean's sea state (amplitude scaling, no wave rebuild = no pop) and global shader values world_wetness /
world_rain / world_wind. Terrain darkens when wet and grows puddles on flat ground. Forced weather fades in over
~20 s. Clock default: a day in 24 minutes. Namespace is `JustBad.Climate` (`JustBad.Sky` clashes with `Godot.Sky`).
Not yet: volumetric clouds, rain splashes/ripples on the sea, wind on vegetation (no vegetation yet), thunder audio.

## D18 — Graphics presets (2026-11-29)
`GraphicsSettings`: Low/Medium/High/Ultra (shadow atlas and distance, SSAO, SSR, SSIL, volumetric fog, MSAA, render
scale). Default High (the M1 target on Tom's RTX 3080). SDFGI only on Ultra and marked experimental: its cascades live
in world space, and every floating-origin rebase invalidates them; needs measuring on long flights before it can be
trusted.

## D19 — Asset import: Godot draws it, Core understands it (2026-11-30)
`tools/fetch_assets.py` copies each generator from `refs/` into `.tools/gen/` (git-ignored; refs stay untouched, D1),
installs its LOCKED npm dependencies with `npm ci --ignore-scripts`, and runs its CLI with pinned seeds into
`Game/assets/generated/<tool>/`. The outputs are committed, so the game never needs Node or the generators.
Visuals come from Godot's own glTF import (meshes, skins, animations, `-colonly` collision). Meaning comes from
`Core/Assets/AssetReader`, which reads the same .glb (JSON chunk) and .noor.json into one `AssetDescription`:
Noor 0.2–0.4 plus BadGun/BadChopShop drafts (weapon family, vehicle block, wheel/seat/door markers), and the
BadCharacters / BadZoo schemas (`{"socket": true}` on `Socket_*` nodes). Problems become issues on the field
(wrong axes = error), never exceptions. Markers are matched to imported nodes by name. Asset front stays +Z
(Noor = glTF = Godot's `Vector3.ModelFront`). Buildings may reach up to 3 m below y=0 (foundation plinths).
`--lab=assets --test` checks all 9 samples in the gate. Exported builds will need `*.glb` and `*.noor.json` in the
export include filter (Core reads the raw files).

## D20 — Refresh the reference repos before trusting them (2026-11-30)
I told Tom BadCharacters had 6 sockets — twice — reading our shallow clone from 23 Nov, while GitHub already had
`3e86864` with **49 sockets and 197 clips** (and a vendored BadGun submodule). Rule: before answering what a
generator can do, or regenerating assets, fetch its default branch (and submodules) into `refs/`.
`tools/fetch_assets.py` says so at the top. Characters regenerated from `3e86864`; the asset test now expects 49
sockets and the clips later milestones rely on (climb, ledge, swim, dive, enter/drive car, carry, rifle aim,
death, get-up).

## D21 — M1.8 benchmark and the hitch fixes (2026-11-30)
`--lab=terrain --benchmark` flies 169 km over all eight regions at 300 m/s with VSync off and writes a per-frame
CSV + summary (`docs/benchmarks/`, CSVs git-ignored). On Tom's RTX 3080 / Ryzen 9 5950X at 1920×1080 (his monitors
are 1080p, so the plan's 1440p target is measured as a render-scale run later): ~220 fps average, 1% low 144 fps.
Fixes found by the benchmark: (1) the far horizon mesh (392k vertices) was rebuilt every 1.5 km and uploaded in one
frame → built once, its hole under the detail rings is now a vertex sink in the shader; (2) a fragment `discard`
for that hole disabled early-Z for every terrain tile (−40% fps) → never discard in the terrain shader;
(3) .NET full GCs every ~7 s → `GCLatencyMode.SustainedLowLatency`. Open: the run #3 hitches all fell in the minutes
when other work ran on the same PC; a clean idle run (1080p + 1440p-equivalent) is still owed before M1 is closed.

## D22 — Pixel-art PBR terrain is the default look (2026-11-30)
Art direction (Tom): we don't compete on AAA assets; we compete on atmosphere — pixel-art PBR surfaces under modern
light (volumetrics, clouds, water), Valheim-style strategy. Spec: `docs/art/PIXEL_TEXTURE_SPEC.md` (32 px/m, seamless,
albedo/normal/roughness/height on one grid). Batch 1 was made with Codex image generation + code
(`tools/textures/pixel_maps.py`), checked against the spec (exact sizes, ≤16 colours, no baked light, seams within
ordinary neighbour differences, normals green-up), packed by `tools/textures/pack_pixel_terrain.py` into LOSSLESS
texture arrays (GPU block compression smears pixel art). The terrain shader samples them with anti-aliased pixel
filtering (crisp texels up close, smooth blend within one screen pixel of each texel edge, mip-mapped in the
distance; derivatives taken outside the per-surface loop). Photos stay available: F4 in the Terrain Lab, `--photo`.
Tom: "not 100% happy, but let's go with that" — expect a second batch. Open: anti-tiling for pixel art (the 4 m
repeat shows on big flat grass), optional regional palette pull (jungle floor reads brown from the air).

## D23 — Milestone 1 closed on the clean benchmark (2026-11-30)
Clean runs (PC idle, VSync off, High preset, pixel textures, 169 km at 300 m/s; summaries in `docs/benchmarks/`):

| Run | Avg | 1% low | Worst | Frames > 33 ms |
|---|---|---|---|---|
| 1920×1080 native (Tom's monitors) | **280 fps** | 220 fps | 28 ms | **0** |
| 1440p-equivalent (3D at 2560×1440 via render scale 1.333) | **200 fps** | 144 fps | 117 ms | 27, all in the first 42 s |

The M1 targets (≥ 60 fps average; no frame over 33 ms at 300 m/s) are met at Tom's real resolution with 4–5× headroom.
The 1440p-equivalent run's hitches all fall in the first 42 seconds over the sea between the Keys and Saint Orlan and
then never return — most likely first-use pipeline/shader compilation or render-target allocation at the larger size;
logged as a follow-up (warm-up pass / pipeline precompile), not a blocker. Bug found on the way: the graphics preset
overwrote `--render-scale` (first "1440p" run was really native) → `GraphicsSettings.RenderScaleOverride`.

## D24 — Look Dev part 1: one cloud field for sky and ground, caustics, pixel anti-tiling, grading (2026-11-30)
`shaders/include/clouds.gdshaderinc` gives every surface shader the sky's own cloud deck (same noise, offset, cover,
height via global shader parameters set by Atmosphere), so cloud shadows sweep over land and sea exactly under the
clouds you see (terrain: −42% of the light, ocean: dimmer glint). Caustics: two scrolling layers of cellular F2−F1
noise make a moving web of light on the seabed, fading with depth, sun height and cloud shadow. Pixel anti-tiling:
in ~50 m patches the same slice is laid a quarter-turn round and shifted by whole texels (the texel grid stays
aligned); the patch edge follows the texels' brightness, so it reads as a clump edge. Grading: +7% contrast, +8%
saturation (+16% at golden hour). Toggles F5–F8, `--look-off`; global `look_*` parameters. Cost ≈ 0.5 ms/frame.

## D25 — Volumetric clouds (Look Dev part 2) (2026-11-30)
High/Ultra presets ray-march the cloud deck in the sky shader's quarter-resolution pass (64 steps, quadratic spacing
so steps are short near the camera; 4-step light march toward the sun; Henyey-Greenstein phase for silver linings;
"powder" darkening of thin edges; distant clouds fade into the haze) and composite it in the full pass; the radiance
cubemap gets a cheap 12-step version. Shape: the large-scale part of the SAME coverage field as the flat deck and the
ground shadows (so shadows still sit under clouds), tapering with height into domes, eroded by a 64³ 3D cellular
noise with a 3 km period (divides the 12 km offset wrap). Weather sets base (1300 m, lower in storms) and thickness
(700–2700 m). Lessons: `return` is not allowed in sky(); fine noise detail smaller than the step size draws vertical
streaks; a sin-hash of SCREEN_UV is nearly constant down a quarter-res column — use interleaved gradient noise on
FRAGCOORD. Open: seen from inside the layer (flying at ~1.5 km) clouds read as tall pillars — tuning pass later.
Caustics strengthened (multiplicative + additive web, darker gaps) after Tom: "barely visible".

## D26 — Water v2: choppier seas, wave-body colour, glints, reflections, whitecaps (2026-11-30)
Aimed at Tom's references (stormy-sea photos + stylised turquoise seas). Sea states raised (Clear 0.38 … Storm 1.0;
Hs ≈ 1.5 m fair, 3.5 m storm) and the game builds its wave set with choppiness 0.95 (Core default 0.75) for sharper
crests; `OceanTests.CrestsNeverFoldOverThemselves` checks that setting at the largest amplitude scale (min Jacobian
0.52 — crests sharpen but never loop). Shader, all behind F9 / `look_water`: raised water tints turquoise and the
troughs stay navy, with a little sunlit scatter on wave tops; the turquoise needs sunlight, so under a storm deck the
sea goes slate. Looking toward a low sun, thin crests glow (light through the wave). A fine fast ripple layer near
the camera makes the sun path sparkle. Screen-space reflections (view-space march, ~15 km reach, only real geometry
hits, Fresnel and edge fades) reflect islands and coasts; the sky still comes from the environment. Whitecaps start
at ~3 m/s of wind: solid ragged sheets where the Gerstner surface folds on high crests, plus foam streaks trailing
downwind (foam noise stretched along `world_wind`). Open: the camera's near plane can clip a big crest (dark sawtooth
at the screen bottom at 5 m altitude); truly huge breaking-sea foam sheets and spray belong to part 3.
Follow-up (Tom: "waves look flat"): the wave set is built once and weather only scales heights, so calm days had
storm wavelengths (~100 m peak for 1.5 m waves, mean slope 0.065: a heaving plane). Peak wavelength is now
10 + 45·sea state (fetch-limited seas between islands; ~48 m at the reference state): mean slope ~0.12 fair, ~0.24
storm. Fold test still passes (min Jacobian 0.50).
Second follow-up (Tom: big foamy waves, but between them "one big blob"; there should be small waves with their own
crests): two causes. (1) Spectrum: one narrow JONSWAP peak left 3–12 m waves a few cm tall. Now two peaks: swell
plus local wind chop at a quarter of the swell wavelength (30% of the energy), and the fold budget is shared by
√(k·a) instead of k·a, so small steep waves pinch into crests of their own. (2) Mesh: the cubic ocean grid was
already ~12 m coarse at 100 m (the shader assumed ~2 m), so short waves were drawn on too few vertices and smeared.
Now a logarithmic 512² grid (spacing ∝ distance: 0.5 m at the camera, 1.4 m at 30 m, 3.4 m at 100 m), whose
spacing the shader is told exactly (`grid_spacing`) for its wave LOD. Small crests get thin broken "lace" foam
when the wind is up, much lighter than whitecaps. Fold test: min Jacobian 0.44.

## D27 — The FFT sea, ported from Thornwake_Rewrite (2026-11-30)
Tom, with a Sea of Thieves shot: why does it have more detail and sharper crests? Because it is an FFT ocean —
hundreds of thousands of waves, crests allowed to fold (foam hides the fold), foam that lingers — and ours was 32
Gerstner waves kept from ever folding. Thornwake_Rewrite's "experimental 3" already was one; ported (the ref repo is
untouched): `Core/Water/OceanSpectrum.cs` builds the initial spectrum on the CPU (three cascades of 256² wave numbers,
480 / 59 / 7.9 m tiles, JONSWAP wind sea plus a low swell, deterministic per seed, looping every 600 s) and keeps the
strongest ≤ 512 long waves of cascade 0 for buoyancy (≈ 90% of the long-wave height, 0.2 cm inversion error);
`Game/src/Water/OceanFft.cs` + `shaders/ocean_fft/*.glsl` animate it on the GPU every frame (spectrum → inverse FFT →
displacement/slope textures with mipmaps → foam field born where the Jacobian drops below 0.55, fading over seconds).
A new sea state or wind is built on a worker thread and fades in over 4 s; the first sea is built at once. The ocean
shader samples the cascades (vertex: displacement, LOD by our grid spacing; pixel: slopes and foam); the foam field
is broken up by our wind-streaked foam noise. Gerstner stays as the fallback where compute shaders are missing
(headless runs, `--gerstner-sea`).
Stylised, after captures: a random-phase sea of the same height reads far gentler than coherent Gerstner waves, so
the FFT wind sea peaks shorter (8 + 32·s m), choppiness 0.9 + 0.6·s (folds in a blow), and Vardessa's wave heights
are bigger than nature (Hs 0.3 + 5.2·s^1.5: fair ≈ 2.1 m, storm ≈ 5.5 m).
Buoyancy fixed on the way: the water drag pushed against a floater's absolute velocity (holding crates back under
rising crests) and was only ~10% critical (crates resonated with the chop and bounced clear). Now drag acts on the
velocity relative to the surface's rise and fall, at ~half-critical. The float test judges floating over 5 s (mean
offset < 0.35 m, never more than a wave height away) instead of one instant, and runs twice in the gate: headless
(Gerstner) and windowed (FFT). Crates on the FFT sea: mean offset 0.10 m.
Cost: none measurable — fast benchmark flight 1080p 220.8 fps FFT vs 220.2 fps Gerstner (+21 MB VRAM).

## D28 — FFT sea checked at the shore and from the air; foam threshold follows the sea state (2026-11-30)
Captured every TerrainLab viewpoint in fair weather and in a storm, plus two new ones: "On the beach, looking out to sea"
(Saint Orlan lagoon, standing on the sand) and "High over the open sea" (2 km up). Shore: water meets sand cleanly,
the shore foam line holds, shallow water calms as designed (cascades fade with depth); no surf yet (part 3). Air: no
visible repeat of the 480 m tile even from 2 km. The bug: foam. Thornwake births foam where the Jacobian drops below
0.55, but our seas are much choppier (0.9 + 0.6·s), so in steady state a storm was 79% foam on the 59 m cascade
(60% on the 7.9 m one) and the averaged mip levels painted the whole sea grey-white from the air; fair days were 7%
(white speckle). The first captures after start-up looked fine only because the foam field had not filled yet.
Now `OceanFft.FoamThreshold(s) = clamp(0.675 − 0.45·s, 0.2, 0.55)` and foam fades at 0.5/s (was 0.3). The float
test now also prints `JUSTBAD_OCEAN_FOAM` on the FFT sea (share of each cascade's foam over 0.2, read back from the
GPU): clear 0.2%, fair 1.3%, rain 5.2%, storm 13.9% on the 59 m cascade. Noted, not fixed: the world ends in a hard
straight line at the 64 km map edge (visible from high up: no seabed falloff beyond it).

## D29 — Clouds were pine trees: cumulus shape, thinner fair-weather layer, half-resolution pass (2026-11-30)
Tom: "Clouds look like pine trees." Two causes. (1) Shape: the coverage a cloud needed to reach height h grew linearly
with h, so every coverage bump became a cone; and the fair-weather layer was 900 m thick under bumps only a few hundred
metres wide, so the cones were tall. Now the need grows with h² (steep sides, rounded dome, flat base with a slightly
tucked-in rim) and the layer is 420 + 2300·darkness² m: ~440 m on fair days (cumulus about as tall as wide), ~2.2 km
towers in a storm. (2) Thin horizontal stripes through every cloud, like branches: not the step count (192 steps
looked the same) nor the dither (another hash looked the same), but the quarter-resolution pass; at half resolution
they are gone. Cost on the fast benchmark flight at 1080p: 208.9 fps vs 216.8 fps quarter-res (≈ 0.2 ms).
New viewpoint 14, "Looking up at the clouds". Looked at Baltic Drive's clouds (Thornwake's renderer: Perlin-Worley 3D
noise, per-cloud heights from the map, 3D-warped sides, multiple scattering, blue-grey sky-lit bases, distance-scaled
steps, also a half-resolution pass) and Dead Recon's (a flat painted deck): the Thornwake renderer is the candidate if
we want richer cloud light next.

## D30 — Baltic Drive's volumetric clouds (Thornwake's renderer), ported (2026-12-01)
Tom: "Look at Baltic Drive and Dead Recon repos for clouds", then "Yes, port it". Dead Recon has a flat painted deck;
Baltic Drive has Thornwake's cloud renderer, tuned with Tom over ~30 rounds. Ported (refs untouched):
`Game/src/Sky/CloudNoise3D.cs` (the 2D cloud map: where cloud is and how high it grows; a 64³ Perlin-Worley noise and
a 128³ finer Worley noise for the billows), `shaders/include/cloud_volume.gdshaderinc` (SkyCommon's cloud field and
march, trimmed), the sky's half-resolution pass marching it, and `shaders/clouds_near.gdshader` (Baltic's CloudsNear:
the same volume in front of the scene on a camera quad, so clouds hang in front of islands and can be flown into; it
also draws them below the horizon and, near the cloud base, the whole sky in one pass). Baltic Drive's settings are
fixed at the values it ships (Tom's Thornwake settings): cloud look "reference" (bright tops, flat blue-grey bases,
fogged once via FOG_UNDO_K), rounded shape, fine detail, smooth shading, two density samples per step, cost "Low",
turbulence within 600 m. Not ported: the simulated weather map, mountains catching cloud, fronts, the cloud sea, far
storm cells and towers on the horizon, cirrus/mackerel layers, sun shafts.
Ours: the weather drives cover (Clear 0.12 … Storm 1.0), storm = 1.1·darkness − 0.1, towers 0.35 (+0.3 with
lightning), base 1500 − 400·darkness m above the sea; lit by our sun colour and our sky gradient (the ambient), the sea
as the ground bounce. Ground shadows read the same map (clouds.gdshaderinc, no 3D warp). Low/Medium presets and the
reflection cubemap get a flat deck from the same map. Coordinates are Baltic's (camera-relative, cloud_state.xy =
camera world x/z + drift); the drift wraps at 600 km, where the 3D noises don't tile (a jump every few hours of storm).
Cost: fast benchmark flight 1080p 137.2 fps (1% low 80, worst 24 ms, nothing over 33 ms) vs 208.9 fps with the
previous clouds (D29), ≈ +2.5 ms. Room to trim (fewer light samples far away, the 128³ noise only near) if needed.

## D31 — Light model after Dead Recon: a silver moon opposite the sun, blue nights, keyed light, a split-tone grade (2026-12-01)
Tom: Dead Recon's light "reminds me of Valheim … on one side a blueish silver glow from the moon, from the other warm
sun light". What Dead Recon's TimeOfDay does, ported as `Core/Sky/LightModel.cs` (pure, LightModelTests) and applied by
Atmosphere.cs:
* the moon is a second sun: placed opposite the sun's azimuth, 8° up at sunset, highest at midnight; cold silver-blue
  (0.62, 0.72, 1.0), 0.4 × (0.6 + 0.4 × full) — phases kept but subtle, as Tom agreed — casting shadows (400 m), lit
  in the volumetric fog; it starts lighting while the sun is still 5° up, so at dusk both light the world: gold toward
  the sunset, silver toward the moon (viewpoint 15 faces west, 14 east-north-east). The sky draws the moon there too
  (no longer SkyClock's real moon path);
* nights are blue and readable: the sky's night colours (0.03, 0.05, 0.12) / (0.07, 0.10, 0.18), fog likewise, ambient
  0.28–0.32, exposure 1.2;
* sun colour, strength, ambient and exposure keyed by the sun's elevation, mornings (pinker) and evenings (more
  orange) apart; noon is exactly the light before;
* the grade as a 32³ lookup table on the environment (Game/src/Sky/ColorGrade.cs, rebuilt only when it moves): cool
  shadows / warm highlights always, golden at golden hour, blue and desaturated (0.55) at night, flat in rain — Dead
  Recon's numbers. Replaces the fixed +7% contrast / +8% saturation (F8 still compares).
Not ported: Dead Recon's post pass (haze glow toward the sun, screen-space god rays, vignette, grain) — the god rays
wait for the sun shafts.

## D32 — The tree palette: 43 tropical species from Tom's vegetation packs, and the Vegetation Lab (2026-12-01)
Tom dropped four packs (Vegetation_Pack, Tree_Expansion, Jungle_Trees, Taiga_Tundra_Islands: 96 species, forms A/B,
LOD0/LOD1, stylised procedural GLBs). Vardessa is tropical (14° N), so 43 are kept, each tagged with the zones it will
grow in: beach, strand, mangrove, jungle_emergent/canopy/gap/under, plantation, town, dry, pine (Italian stone pine
standing in for Caribbean pine), montane, ground. Left out: Siberian taiga, tundra, the Polish forests, redwoods and the
temperate/boreal species. `tools/vegetation/import_vegetation.py` (deterministic, re-runnable) writes
Game/assets/vegetation: GLBs with the geometry only (every file embedded the same textures; the game uses its own
shaders), each species' bark and leaf textures once — the original and a pixel-art version at ~34–36 px/m (box-down
-scaled 4–5×, 1-bit alpha, ≤16 colours for leaves, ≤12 for bark, colour bled into the cut-out so mipmaps don't fringe) —
and vegetation.json (names, zones, heights, triangles, materials). 39 MB, mostly geometry.
Shaders: vegetation_bark / vegetation_leaves (one include, two shaders: writing ALPHA anywhere would put the bark in
the transparent pass). The terrain's anti-aliased pixel filter; the whole tree bends downwind and sways (more the taller
and windier, world_wind), leaves flutter; leaf normals bent outward from the crown (shades as a rounded mass, not cards);
light through the leaves (backlight); alpha boosted with the mip level so distant crowns don't thin out; cloud
shadows. `World/Vegetation.cs` loads species, meshes and shared materials; F4 switches pixel art / original like the
terrain. `--lab=vegetation`: every species in rows by zone, both forms, named; LOD auto/near/far (L); `--test` checks
every species loads, matches its catalogue height, stands on y = 0 and got our materials (in RUN_TESTS).
Next: Tom approves the look; then the scatter (by surface, height, slope, region; deterministic per cell), far
impostors (Baltic Drive's tree system from Thornwake is the candidate), trunk collision, a benchmark.

## D33 — Leaves get their own light: through the leaves, wrapped, crown shade (2026-12-01)
Tom, on the Vegetation Lab: the shapes are good, but the foliage needs a proper shader, "like subsurface scattering".
The leaves (vegetation_leaves via include/vegetation.gdshaderinc) now light themselves in light():
* a wrapped diffuse (0.45): a crown is a translucent mass, light reaches round its edge;
* transmission: light coming through the leaves toward the eye — a tight lobe looking toward the light and a broad
  one from any lit back side — tinted yellow-green, strongest on the crown's outer leaves (thin) and weak in its core;
  backlit crowns glow lime against a low sun (new viewpoint 9 looks west along the jungle giants);
* a small waxy sheen (0.05, exponent 64; 0.18/36 painted whitish blotches: the bent normals catch one highlight over
  big areas);
* normals bent 70% toward "out of the crown", using each species' real crown (centre and half size of its leaf
  surface, measured from the near mesh by Vegetation.cs), the same normal on both sides of a card (the old code
  flipped it on back faces, undoing the rounding);
* crown shade: ambient occlusion from the depth in the crown and its underside (0.5 at the core);
* colour variation per leaf cluster (lighter/yellower ↔ darker/bluer) and per tree.
Bark keeps Godot's lighting.

## D34 — Trees planted across Vardessa: placement, streaming, impostors (2026-12-01)
Tom: "Plant them". Ported Baltic Drive's tree system (from Thornwake) onto our own placement:
* **Placement** (`Core/World/VegetationScatter.cs`, VegetationScatterTests): a pure function of the world — the same
  tree whichever cell asks. Three world-aligned jittered grids: Big 24 m (jungle giants, forest pines, big town and
  meadow trees), Mid 11 m (canopy, palms, mangroves, strand, dry-land thorn trees) and Small 6 m (undergrowth, shrubs,
  ground plants; near the camera only); plantations grow in rows (5 × 6 m, one crop per 160 m block, a quarter of the
  blocks open fields). Each point reads height, slope, surface weights, region, coast distance and nearby sites and
  picks a zone (mangrove, beach, strand, jungle, pine, meadow, town, plantation, dry, montane, none) and a species by
  weight. Nothing in the sea (mangroves at the waterline excepted), on cliffs, ash, the airport, the mine, the
  harbour, industrial or military sites. Zones per region (test): Green Spine 60% jungle, Isla Brava 85% plantation,
  Red Basin 84% dry, Cape Meridian 54% pine.
* **Streaming** (`World/VegetationField.cs`, under the world root): near cells 128 m — 3D trees, one MultiMesh per
  species, form and model; the detailed model with shadows to 110 m, the lighter one to 450 m; shrubs to 170 m; trunk
  collision (cylinders) within ~150 m. Far cells 1 km — impostors to 3 km. Hand-overs dithered on circles around the
  camera (`include/vegetation_fade.gdshaderinc`, Baltic's TreeFade): no rings, no popping. Near and far cells have
  their own worker pools.
* **Impostors** (`World/VegetationImpostors.cs`, `vegetation_impostor(_bake).gdshader`): every species baked at start-up
  from 8 sides and from above (colour with the crown shade baked in, and the crown-bent normal), 128², ~1.3 s; lit with
  the leaves' light model; sway with the wind.
* In the Terrain Lab and the benchmark (`--no-trees` to compare); HUD: trees 3D / impostors / cells pending.
Found while testing (Tom's screenshots):
* a ring with no trees from a little height: Godot's visibility range (3D distance) cut the 3D trees before the
  impostors (horizontal distance) took over → no far cut-off on 3D trees (streaming drops the cells anyway);
* the dithered bands read as a checkerboard ring without TAA → bands narrowed (60 → 20 m, 30 → 12 m);
* impostors lighter than the 3D crowns → the crown shade is baked into them;
* old cells were only cleared once nothing was missing, which never happens in flight: 175 000 3D trees and 800 000
  impostors piled up (the fast flight's 148 stutters, physics and process time inflated by the stalls) → cells well
  outside their ring go at once;
* an empty ring under the camera: the near cells waited behind 1 km impostor cells in one worker pool → separate
  pools; plantation rows skip the slope test (one terrain sample instead of five; far cells ~2–4× faster);
* every new model's first draw compiles its pipeline mid-flight → all species, forms and models drawn once at start-up.
Cost (1080p, PC idle): fast flight (1500 m/s) 117.8 fps, 4 frames > 33 ms; standard flight (300 m/s) 106.7 fps
(1% low 46.9), 31 frames > 33 ms in a few bursts (worst 143 ms), Isla Brava the slowest region (60.7 fps: dense
plantation rows in 3D out to 450 m). Before the trees: 137 fps, 0. Open: the bursts are mostly not CPU (normal process
time, only 8 of 33 near an origin rebase) — a GPU-side profiling pass; plantation 3D range; impostors should stay until
their 3D cell exists (no hole at any speed); the far terrain gets a painted forest/colour/normal map (Tom: how Just
Cause has no bald distance), then impostors further out.

## D35 — The far map: the archipelago painted once (2026-12-01)
Tom: how does Just Cause have no bald land in the distance — and "the distant mountains' texture changes as you get
closer". Big open-world games paint the far land once (colour + normal map of the whole world) and blend to tiling
materials up close. `Terrain/FarMap.cs` bakes Game/world/far (`--lab=terrain --bake-far-map`, headless, 3.8 s;
re-bake when the terrain or the scatter rules change): 2048² over 64 km (31.25 m a pixel) —
* far_colour (sRGB): the ground materials' recorded averages by Core's surface weights, with the forest canopy painted
  over where VegetationScatter grows trees (zone canopy cover from `VegetationScatter.CanopyCover`, the zone's leaf
  colour from its species' pixel-art leaves × 0.72 crown shade, clumps and gaps by noise; plantation open fields and
  tracks bare); alpha = canopy cover;
* far_normal: world normals from heights 31 m apart (the far mesh has 128 m between vertices), plus a lumpy canopy.
terrain.gdshader: the ground under forest in shade from 120–320 m (where the lighter trees stop casting shadows),
the far colour from 800 → 2500 m, the baked normals from 300 → 1500 m (tiling normal detail fades out with them).
`--no-far-map` to compare. Cost: none measurable (fast flight 116.4 fps vs 117.8).
Core: `ZoneFrom(x, z, sample, normalY)` (the scatter's zone rules for a sample already taken), `CanopyCover`,
`ZoneTrees`, `PlantationOpen`.
Next ideas: impostors to stay until their 3D cell exists; cluster impostors further out; a GPU-driven scatter.

## D36 — Impostors stay until their 3D trees arrive (2026-12-01)
The impostors stepped aside inside the 3D range (450 m) whether or not the 3D cell had been built yet: when the
camera outran the workers (Tom over Isla Brava), an empty ring under the camera. Now VegetationField keeps a 16×16 map
of the 128 m cells around the camera (R8 texture, global `tree_ready` + `tree_ready_frame`: corner, cell size, on),
1 where the cell's 3D trees are in; the impostor shader asks it per tree (`tree_cell_ready`,
include/vegetation_fade.gdshaderinc) and only fades out where its 3D cell is ready — elsewhere it stays, even right
under the camera. Updated only when it changes. `--no-3d-trees` (debug: never build 3D cells) shows the impostors
covering everything. Fast flight: 111.8 fps, 1 frame > 33 ms (worst 37.5 ms).

## D37 — Ground cover: grass and ferns near the camera (2026-12-01)
Tom: "Ground cover, because I believe this will eat up a lot of frames." `World/GroundCover.cs` +
`ground_cover.gdshader`, Baltic Drive's GrassField (from Thornwake) on our zones, on a budget: within 60 m of the
camera and only when it is within 30 m of the ground; 24 m cells on worker threads, two uploads a frame; two tiny meshes
as MultiMeshes without shadows — a grass clump (14 bent blades, 42 triangles) in four kinds by colour and height (lush,
lawn, dune, dry) and a fern (7 arching fronds × 8 leaflet pairs, 112 triangles); density by the scatter's zones read on a
4 m grid (meadow thick grass, jungle floor ferns with a few tufts, pine forest grass and ferns, plantations short grass,
beach sparse dune grass above the wet sand, dry land and highlands straw; nothing on rock, ash, mangrove mud, the
waterline or keep-outs), thick and thin patches by noise, zone borders dithered between the four nearest grid nodes;
each clump stands on the rendered ground (the terrain mesh's own 4 m triangles); the far part of the range thins out
clump by clump; wind leans the tips with gust waves; light through the blades. Grass starts from the terrain's grass
colour so blades and ground agree; ferns their own green (the jungle ground's average is leaf litter: grey ferns).
G toggles it, `--no-cover` starts without. New viewpoint 17: on foot in the Green Spine jungle (the placement test now
prints the jungle square it found).

## D38 — Sun shafts (2026-12-01)
Baltic Drive's screen-space sun shafts (Tom's settings there were strength 0.6, contrast 0.15): `shaders/sun_shafts.gdshader`,
a full-screen quad on the camera beside the near clouds (Atmosphere.cs). From each pixel, a march toward the sun's
screen position gathers the bright, unobstructed sky (sky pixels within ~8° of the sun, above a brightness threshold);
whatever stands in front of the sun — crowns (the leaves write depth), ridges, clouds — cuts it into beams; the contrast
step brightens gaps and darkens the shadow lanes. Ours: 24 + 3 × 10 samples instead of 32 + 3 × 16 (full resolution,
every frame the sun is on screen), strength 0.9, contrast 0.35 to keep the beams defined. Sun colour from the light model.
`--no-shafts` to compare. Not this: beams *inside* a forest with the sun overhead and off screen — that needs hazy air
lit through the canopy (Godot's volumetric fog with a local fog volume in the jungle) — next on the light list.

## D39 — M2 begins: Adrian Vale on foot (2026-12-01)
Adrian's look (Tom's pick from the new Lineup Lab, `--lab=lineup --dir=…`: seven BadCharacters styles side by side,
same seed): **PS1** — late-90s console 3D, 6-sided limbs, a chunky pixel face, 1,784 triangles; Tom leaned Chibi, and
since every style shares the same 25-bone skeleton and clips, re-dressing him is one line. `tools/characters/adrian.ts`
holds his recipe as code (BadCharacters seed 221, "explorer" outfit for now, a sun-tanned skin: he was born in Vardessa
and the roll came out pale); `make_adrian.py` runs it in a work copy of the read-only generator →
Game/assets/characters/adrian (adrian.glb with all 197 clips, adrian.badchar.json).
`Player/Walker.cs`, after Baltic Drive's walker (its capsule, spring arm, step-up and waiting for the ground; without
guns, ragdoll, survival and leaning — later milestones): a 1.8 m capsule; WASD, Shift sprint, Alt walk, Ctrl crouch,
Space jump; mouse look (captured, Esc frees it), wheel camera distance; a spring-arm camera over the right shoulder
(pulled in by terrain and trunks, a little further out at a sprint); the body turns toward where it moves (Just Cause
style); clips Idle/Walk/Run/Sprint/Crouch/CrouchWalk/Jump/Fall cross-faded, playback scaled to the real speed so the feet
don't slide; deeper than his chest in the sea he swims (Swim/Float), a stiff spring keeping his chest at the moving
surface. Terrain Lab: F switches between the fly camera and Adrian (dropped on the ground below, or afloat); terrain,
trees, ground cover, collision and clouds follow whoever has the view; `--on-foot` for captures. `--walk-test`
(headless, in RUN_TESTS): an autopilot runs him uphill on the slice island (moved 24 m, on the ground, never below it),
then swims him at sea (feet 0.75–1.95 m under the surface). Note: a rebase keeps nodes at their world positions, so
the test moves the fly camera along too (else collision got built at world 0, out of range).
Next: Adrian's outfit and details, ledge grab and climb, vault, slide, dive, camera polish.
