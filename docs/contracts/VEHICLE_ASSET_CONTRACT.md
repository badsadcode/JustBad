# JUST BAD — vehicle asset contract

*What JUST BAD needs from a car file. A target for BadChopShop v2 (or any other car source).*

2026-11-29, Sage. Status: **draft for Tom.**

This document asks; it does not change anything. It builds on BadChopShop's own
[Noor Interchange v0.5 vehicle proposal](https://github.com/badsadcode/BadChopShop/blob/main/docs/VEHICLE_INTERCHANGE_PROPOSAL.md)
(wheels, seats, doors, joints, zones, the `vehicle` block), which JUST BAD adopts **as is**. Everything below is
either a stricter requirement on that proposal or a new addition, collected in §10 so it can go upstream as a spec PR
instead of quietly diverging.

Visual target: Project-Zomboid-level readability — believable, recognisable, period-correct vehicles with chunky
detail — in JUST BAD's "stylised geometry, realistic light" look. Not photoreal, not caricature.

## 1. What the game does with a car

1. **Drive it** (Godot `VehicleBody3D` or a custom raycast controller, Jolt).
2. **Get in and out**: a character walks to a door, opens it, sits, holds the wheel, drives; passengers too.
3. **Take it apart**: every listed part can be damaged, broken, removed, swapped from another car, repaired.
4. **Winch it, tow it, lift it, flip it, drop it from a helicopter** (the Recovery Rig).
5. **Wreck it**: panels dent, glass shatters, doors fall off, wheels detach, the engine catches fire.
6. **Show it at 1 m and at 2 km** (LODs).

## 2. Build approach (recommendation for the generator)

One **hand-shaped base cage per body type**, with the panel cut lines built in, and the generator varying
proportions, trim, bumpers, grilles, lamps, wheels, paint, wear and fitted parts within believable ranges.
Not a fully procedural body from scratch — that's what makes the current output look strange.

Priority body types for Vardessa: **sedan, hatchback, pickup (single/double cab), 4×4/SUV, van, minibus, box truck,
military light utility (jeep), military truck**. Later: bus, tractor, fuel tanker, police/taxi/ambulance liveries
as variants of the above.

## 3. Node hierarchy

Root at the bottom centre, wheels resting on y = 0, front **+Z** (v0.5 proposal §2). Every item below is **its own
node** with its own mesh, named exactly as shown (`_L`/`_R` = vehicle's left/right; left is +X).

```
<Vehicle>                         root, scale 1
├─ Chassis                        part: chassis   (frame, floor pan, underside — never removable)
├─ Body                           part: body      (the shell that's left when all panels are off)
├─ Panel_Roof                     part: panel
├─ Panel_Fender_FL / _FR          part: panel     (front wings)
├─ Panel_Quarter_RL / _RR         part: panel     (rear wings)
├─ Bumper_F / Bumper_R            part: bumper    + mount
├─ Grille                         part: detail    + mount
├─ Hood                           part: hood      door marker (hinge), pivot on hinge line
│  └─ (hood underside detail)
├─ Trunk | Tailgate               part: trunk     door marker
├─ Door_FL / _FR / _RL / _RR      part: door      door marker; pivot on hinge line
│  ├─ Window_FL …                 part: window    (glass, separate node, can drop/shatter)
│  ├─ Mirror_L / _R               part: mirror    (on front doors or body)
│  ├─ Handle_Out / Handle_In      markers (hand IK target, §6)
│  └─ DoorCard                    part: interior
├─ Windshield                     part: windshield
├─ Window_Rear                    part: window
├─ Lamp_Head_L / _R, Lamp_Tail_L / _R, …  part: light (+ light markers, lamps per proposal §7)
├─ Interior
│  ├─ Dashboard                   part: interior
│  ├─ SteeringWheel               part: interior  joint (hinge, role steering) + grip markers
│  ├─ Pedals                      part: interior  (optional animation)
│  └─ Seat_FL / _FR / _RL / _RR   part: seat      seat marker (proposal §3.3)
├─ Engine                         part: engine    mount (engine bay)
├─ Battery                        part: battery   mount
├─ Radiator                       part: detail    mount
├─ Exhaust                        part: exhaust   mount
├─ FuelTank                       part: detail    + vehicle.zone fuel
├─ Wheel_FL … (proposal §3.1)
│  ├─ Wheel_FL_Hub  → Rim, Tyre (separate nodes: tyre can go flat/burst, rim stays)
│  │   └─ Wheel_FL_Disc           part: brakes
│  ├─ Wheel_FL_Caliper            part: brakes
│  └─ Suspension_FL               part: suspension (strut/spring visual; stretches with travel)
├─ Body-convcolonly               collision: convex, without wheels (proposal §5)
└─ markers (entrances, rig anchors, sockets, lights, fx, camera, audio)
```

The engine bay and trunk must be **modelled inside**: opening the hood shows the engine, battery and radiator, and
removing the engine leaves an empty bay — not a hole into the void.

## 4. Mounts: what makes parts swappable

Every removable part sits on a **mount**: an empty node (`extras.noor` marker `mount`, new — §10) at the part's
attachment frame. The part's own node has its origin at the same frame, so swapping is "remove child, add child".

| Mount field | Meaning |
|---|---|
| `id` | `mount.door.fl`, `mount.engine`, `mount.wheel.rr`, `mount.bumper.f`, … |
| `slot` | Part category: `door`, `hood`, `trunk`, `windshield`, `window`, `bumper`, `grille`, `engine`, `battery`, `radiator`, `exhaust`, `wheel`, `tyre`, `brakes`, `suspension`, `seat`, `armour.*`, `roof.rack`, `winch` |
| `fit` | **Compatibility key.** Parts with the same `fit` are interchangeable. Panels: `<platform>.<body>.<position>` (e.g. `sedan_b.4door.door_fl`). Mechanical: shared across platforms where real cars share them (`battery.12v.std`, `wheel.5x114.r15`, `engine.i4.small`) |
| `required` | If missing, can the car still drive? (`engine`, `battery`, `wheel` true; `door` false) |

A part generated **on its own** (a spare door, an engine on a pallet, a tyre in a shop) is a separate small asset
with `kind: "vehicle.part"` (new — §10), the same `fit` key, and its own mass and collision, so it can lie on the
ground, be carried, winched or bolted onto any car with a matching mount.

Armour (Tom's war-wagon progression): armour pieces are parts with slots `armour.window_fl`, `armour.grille`,
`armour.wheel_fl`, … mounted on dedicated mounts placed over the base panels.

## 5. Part data

Every `part` node carries, in `extras.noor.props` (or in a `parts[]` table in the manifest keyed by node name):

| Field | Meaning |
|---|---|
| `mass` | kg — the game adds/subtracts it from the car and gives it to the part when it falls off |
| `material` | `steel`, `aluminium`, `glass`, `plastic`, `rubber`, `fabric` — for damage response, sound, sparks |
| `states` | Which condition visuals exist: `intact`, `damaged`, `broken` (+ `missing` is implicit) |
| `detach` | Can it fall off from damage (doors, bumpers, hood: yes; roof: no) |
| `collision` | Optional own convex hull when detached (`<Name>-convcolonly` child) |

**Condition visuals**, cheapest first — the generator must provide at least the first:

1. **Shader-driven** (required): every exterior panel has UV2 / vertex colour channels the game's shader uses for
   dents (vertex offset mask), scratches, rust, dirt and burn. One mesh, condition is a parameter.
2. **Mesh states** (preferred for glass and tyres): `Windshield` + `Windshield_Cracked` + shatter, `Tyre` + `Tyre_Flat`.
3. **Burnt-out shell**: the whole car's materials switch to the burnt set; no extra mesh needed if (1) exists.

## 6. Getting in and out

Per door, per seat — all markers +Z forward:

| Marker | Where | Used for |
|---|---|---|
| `entrance` (`kind: "vehicle"`, `door` id, `seat` id) | On the ground outside the door, ~0.5 m out | Where the character walks to and stands |
| `ik.hand` on `Handle_Out` / `Handle_In` | Door handles | Hand reaches for the handle while the door animates |
| `seat` (proposal §3.3) | Hip point on the cushion | Sit pose root |
| `ik.hand` on `SteeringWheel` (`grip_l`, `grip_r`) | 10-and-2 | Driver's hands follow the wheel's steering joint |
| `ik.foot` (`pedal_accel`, `pedal_brake`) | Pedal pads | Driver's feet (optional) |
| `ik.look` | Driver's eye point | First-person camera / head aim |
| `exit.emergency` | Roof/side for a flipped car | Crawling out when the door is blocked |

Requirements:
- Door opening angle must clear a **0.55 m wide character** at `entrance` → `seat` (checked by the generator's validator).
- Seat height and steering-wheel position must suit a **1.80 m BadCharacters humanoid** (Hips at its rig height); the
  manifest states `seat_hip_height` so the game can scale the sit pose.
- The game provides the animations (Enter, Exit, Sit_Drive, Sit_Passenger, Steer blend, Thrown_Out); the car only
  provides the points. Cabin interior must be modelled well enough to see from first person.

## 7. Recovery Rig and physics hooks

| Marker | Count | Meaning |
|---|---|---|
| `rig.anchor` | ≥ 4: `tow_f`, `tow_r`, plus `lift_*` on roof/frame corners | Where cables attach. `props.max_load` (N), `props.part` (anchor breaks if this part detaches) |
| `socket` `tow.hitch` | 0–1 | Trailers, towing bar |
| `socket` `winch` | 0–1 | Front winch mount (accessory part) |
| `vehicle.zone` | engine, battery, fuel, transmission (proposal §3.6) | Damage hit boxes |

Plus in the `vehicle` block: `stiffness_n_per_m` alongside the per-kg value (proposal open question 4: **we want both**),
and `inertia` [x,y,z] if the generator can compute it (otherwise the game derives it from the collision hull).

## 8. Materials, paint, liveries

- Shared material slots across all cars (BadGun-style `MAT_<Slot>`): `MAT_Paint`, `MAT_Paint2` (two-tone),
  `MAT_Chrome`, `MAT_Plastic`, `MAT_Rubber`, `MAT_Glass`, `MAT_Interior`, `MAT_Lights*` (proposal §7), `MAT_Underbody`.
- Paint colour is **a parameter, not baked**: the game repaints cars per faction, owner and story.
- A **livery UV set** (UV1, non-overlapping across exterior panels) so police, taxi, Meridian Consortium security and
  Free Vardessa Front graffiti can be decals/livery textures.
- Wear (dirt, rust, scratches) driven by masks the shader reads (§5.1), with defaults from the recipe (`age`, `climate`).

## 9. LODs and budgets

| LOD | Use | Budget (sedan) | Contents |
|---|---|---|---|
| LOD0 | < 25 m, player's car | 25–40k tris | Everything, interior, engine bay |
| LOD1 | 25–80 m | ~8k | Panels merged where intact, simple interior, no engine bay |
| LOD2 | 80–300 m | ~1.5k | Single mesh, wheels separate (still spin) |
| LOD3 / impostor | > 300 m | < 300 | Box-ish silhouette |

LOD1+ must keep the same root, wheels and markers so the game swaps visuals without touching physics.
Separate per-part detail only exists in LOD0; when a car is damaged the game keeps it on LOD0 longer.

## 10. Additions proposed for Noor Interchange (upstream, not done here)

On top of the BadChopShop v0.5 vehicle proposal:

1. Marker `mount` (`id`, `slot`, `fit`, `required`) — §4.
2. Kind `vehicle.part` for standalone parts — §4.
3. Markers `ik.hand`, `ik.foot`, `ik.look` — §6. (Useful for BadGun grips and BadMechs cockpits too.)
4. Marker `rig.anchor` (`max_load`, `part`) — §7. Could be generic `anchor` for any asset you can tie a cable to
   (containers, crates, buildings).
5. Marker `exit.emergency` — §6.
6. Part props `mass`, `material`, `states`, `detach` — §5.
7. `vehicle` block: `stiffness_n_per_m`, `inertia`, `seat_hip_height`.
8. Fixed `MAT_*` slot vocabulary for vehicles — §8.

## 11. How JUST BAD will check a car (acceptance test for the generator)

A `VehicleLab` scene in JUST BAD will load any car that claims this contract and automatically:
- drive it around a test track, brake, steer, jump it, roll it;
- open every door/hood/trunk to its `max` and check the entrance → seat path is clear;
- seat a BadCharacters driver and passenger and check hand/foot IK reach;
- remove and re-fit every part on its mount, swap a door with another car of the same `fit`;
- winch it by each `rig.anchor`; detach panels and wheels with damage;
- render it at each LOD distance next to a Zomboid-style reference board for Tom to judge.

A car passes when all of those work without per-car code in the game.
