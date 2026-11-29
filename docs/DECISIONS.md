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
