# Bad Ideas ecosystem — survey for JUST BAD

2026-11-29, Sage. Read-only survey of the repos cloned into `refs/`. Nothing in them was modified.
JUST BAD consumes their **output files** through adapters inside this project; their code is a reference only.

## Verdicts at a glance

| Repo | Stack | Output | Noor Interchange | Verdict |
|---|---|---|---|---|
| BadCharacters | TS/Node CLI + web | GLB + `.badchar.json` | ❌ own `extras.badcharacters` | **Nearly game-ready** NPCs. Adapter builds the manifest. |
| BadZoo | TS/Node CLI + web | GLB + `.badzoo.json` | ❌ own `extras.badzoo` | **Adapter-ready** wildlife and mounts. |
| BadGun | TS/Node CLI | GLB + `.noor.json` v0.4 + recipe | ✅ (weapon kind via `prop`) | **Strongest repo.** Near game-ready. |
| BadChopShop | TS/Node CLI | GLB + `.noor.json` v0.4 + recipe | ✅ + draft vehicle schema (v0.5) | **Data great, looks poor.** Use for wheels/seats/doors/physics; bodies are placeholders. |
| BadBuilding | C# .NET 8 lib + CLI | GLB + LOD1/2 + `.noor.json` v0.2 | ✅ | **Exteriors adapter-ready**, but Central European styles only. Interiors prototype. No settlement layout. |
| BadLevel / NoorLevel | Python + C# port | `.map`, GLB, Noor export | ✅ (NoorLevel) | **Ideas**, maybe bunker/facility interiors later. Not open-world. |
| river | Godot 4.7.2 C# game | runtime only | — | **Lift ideas/code**: flow-map river shader, CPU-mirrored waves for buoyancy, floating origin. |
| DeadRecon | Godot 4.7.2 C# game | runtime only | — | **Faction-sim blueprint**: hourly tick + catch-up, standing/relation/mood, acts with claim/foil, dots-far/real-near. |
| Thornwake_Rewrite | Godot 4.7.2 C# game | runtime only | — | **Large-world blueprint**: double world coords, floating origin rebase every ~1.5 km, ring streaming, horizon land. |
| NoorEngine | C++/Vulkan engine | — | owns the spec | Engine irrelevant to Godot; **spec v0.4 + C++ importer/validator** are the model for our Godot importer. |

## Details that matter

**Update 2026-11-30 (BadCharacters `3e86864`):** now **49 sockets** — the 6 below plus oriented
`Left/RightHand_Tool` and `Left/RightHand_Weapon` mounts (the weapon mount uses BadGun's grip-origin, +Z-muzzle
convention), 35 gear sockets on the skin (+Z out of the body: chest, belt, back, shoulders, arms, thighs, knees,
shins, ankles, ears, forehead, head back) and 4 face sockets (scalp, eyes, mouth, chin) — and **197 clips**:
locomotion with moods, crouch/strafe/turns, climbing, ledges, ladders, swimming/diving, crawling, carrying,
doors, entering/exiting/driving cars, riding, tools, melee, rifle/bow, sitting and idle life, hit reactions,
deaths, corpses and get-ups. It vendors BadGun as a git submodule (`vendor/BadGun`). The "6 sockets, 6 clips"
notes below describe the 23 Nov version.

**Characters (BadCharacters).** 25-bone Unity-HumanBodyBones skeleton, identity rest pose, 6 sockets (hands, head, back, hips),
clips Idle/Walk/Run/Jump/Wave/Punch (in place, 30 fps). 12 clothing slots, 12 themes, fat/muscle morphs, 3k–9k tris, no LOD chain,
no fingers, no facial animation. +Z forward, soles at y=0. Its README says "never opened in Godot", but Tom confirms it is
used extensively in Godot (the README is stale; the same goes for BadZoo). Needs: Godot BoneMap, loop modes, and our own
animation set (climb, swim, parachute, rig-fire, ragdoll) — retargeted onto its skeleton.

**Animals (BadZoo).** Fixed generic 33-bone rig shared across species (clips transfer), 46 presets, rich clip set incl. Death/Hit,
clip `speed` in m/s for locomotion matching, saddle socket. Budgets 300–4k tris (LOD = regenerate at lower budget).

**Guns (BadGun).** Sockets for muzzle/optic/ADS/hands/magazine/eject/shoulder/underbarrel, motion-annotated parts, Fire/Reload/Draw
clips with timed `shot`/`magIn` events, attachments that snap to sockets, `--faction` arsenals (useful: one per JUST BAD faction).
Committed examples are stale — regenerate via CLI.

**Cars (BadChopShop).** Per-wheel steer pivot + spin hub, `vehicle.wheel` radius/width/driven, hinged doors, seats with entry points,
damage zones (engine/battery/fuel), convex collision, and a `vehicle` block tuned for Godot `VehicleBody3D` (mass, COM, suspension).
Only hatchback/sedan/estate/van. Wheel/seat markers are **not in Noor v0.4** — they're BadChopShop's v0.5 proposal.
Tom's verdict: the output is "pretty weird". The target is Project-Zomboid-level detail with **every part swappable**
(engine, battery, doors, windshield, windows, trunk, hood, wheels, suspension, brakes…) and **characters entering
the cars** — i.e. a body split into separate panel meshes along real cut lines, not one shell.
Target spec: [VEHICLE_ASSET_CONTRACT.md](contracts/VEHICLE_ASSET_CONTRACT.md).

**Buildings (BadBuilding).** One node per module (good for modular destruction — to verify per wall/slab), LOD0–2, collision mass,
entrance markers, ships a **Godot post-import addon** (`godot/addons/noor_interchange/`) we can learn from. Styles are Polish/Central
European (kamienica, PRL block, church…) — Vardessa needs tropical, colonial, resort, military and industrial styles.

## Gaps JUST BAD must fill itself (for now)

- **Terrain / archipelago generation** — none of the asset tools do it; Thornwake/DeadRecon world-gen are references.
- **Roads, bridges, railways** (NoorRoads and BadStructures do not exist).
- **Settlement layout** (footprints, plots, streets) — BadBuilding needs footprints handed to it.
- **Aircraft, helicopters, boats** — no generator exists. (BadShip may cover boats; not surveyed yet.)
- **Tropical building styles and interiors.**
- **Economy/infrastructure layer** of the faction sim (DeadRecon has supplies-per-place only).
- **Character animation set** beyond the 6 basic clips.

## Spec divergences to raise (not fix here)

- BadCharacters and BadZoo don't emit Noor manifests at all.
- BadGun uses `kind: prop` because v0.4 has no `weapon` kind (proposal in `BadGun/docs/NOOR_INTERCHANGE_PROPOSALS.md`).
- BadChopShop's wheel/seat/vehicle markers are a draft v0.5 proposal.
- BadBuilding writes v0.2 manifests (still readable by v0.4 rules).

Our importer will read v0.2–v0.5-draft tolerantly, plus the two non-Noor `extras` schemas, and normalise everything
into one internal asset description.
