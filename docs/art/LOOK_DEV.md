# JUST BAD — Look Dev

*Making Vardessa beautiful on purpose. Art direction: D22 (pixel-art PBR surfaces under modern light and realistic water).*

2026-11-30, Sage. Every feature here is **switchable** in the Terrain Lab (before/after is how Tom and Noor judge).

## Pillars

| Pillar | Features | Status |
|---|---|---|
| **Surfaces** | Pixel-art terrain set, anti-aliased sampling | ✅ batch 1 (D22) |
| | Pixel-safe anti-tiling (no visible 4 m rhythm) | ✅ part 1 (F7) |
| | Regional palette pull (optional slider) | later, if Tom wants it |
| **Light** | Cloud shadows sweeping over land and sea (same clouds as the sky) | ✅ part 1 (F5) |
| | Colour grading (contrast/saturation per time of day), glow tuning | ✅ part 1 (F8) |
| | God rays: volumetric fog lit through cloud gaps and, later, trees | part 2 |
| | GI choice (SSIL now; SDFGI only if it survives floating-origin rebases) | part 2 |
| **Sky** | Volumetric (ray-marched) clouds you can fly through | ✅ part 2 (D25; pillar tuning open) |
| **Water** | Caustics dancing on the seabed in the shallows | ✅ part 1 (F6) |
| | Reflections with proper Fresnel; screen-space reflections of islands | ✅ part 2 (F9, D26) |
| | Light through wave crests (subsurface glow), turquoise wave bodies, sun sparkle | ✅ part 2 (F9, D26) |
| | Choppier seas and wind-streaked whitecaps | ✅ part 2 (F9, D26) |
| | FFT sea: 3 cascades, crests that fold, lingering foam (from Thornwake) | ✅ part 2 (D27) |
| | Breaking shore waves, living foam, wakes and splashes | part 3 |
| | Underwater god rays and caustics on everything | part 3 |
| | Rain ripples on water | part 3 |

## Rules

- Same world positions everywhere: clouds, their shadows and their reflections must agree (one cloud function, shared
  by the sky, terrain and ocean shaders through global shader parameters).
- Nothing may cost more than a couple of milliseconds at 1080p on the reference PC without a toggle and a measurement
  (benchmark after each part; 1080p only).
- Pixel art stays pixel art: effects that touch surfaces (caustics, cloud shadows, puddles) work in light, not by
  smearing the texels.

## Part 1 results (2026-11-30)

Cloud shadows, caustics, pixel anti-tiling and grading together: 227 → 205 fps on the fast benchmark flight
(1500 m/s, 1080p) ≈ +0.5 ms per frame, no hitches. Captures in `docs/img/lookdev/`. `--look-off` turns everything off
for before/after shots; viewpoint 11 is a shallow reef in Saint Orlan for caustics.

## Part 2 results (2026-11-30)

Volumetric clouds (D25) and water v2 (D26), aimed at Tom's sea references. Captures: `docs/img/lookdev/water_v2_*.webp`
(view 9, open sea: 07:00 fair, storm, and everything off). Not benchmarked yet (Tom: later).

FFT sea (D27): `docs/img/lookdev/water_fft_*.webp`. Fast benchmark flight at 1080p: 220.8 fps (FFT) vs 220.2 fps
(Gerstner fallback, `--gerstner-sea`): no measurable cost.
