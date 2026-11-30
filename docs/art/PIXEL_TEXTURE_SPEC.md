# JUST BAD — pixel-art PBR texture spec

*For whoever makes textures for JUST BAD: Codex, Noor, Tom, a future tool. Read all of it once.*

2026-11-30, Sage. Status: v1, batch 1 requested.

## The look in one paragraph

Stylised, deliberately simple surfaces with **detailed pixel art** on them, lit by **modern, physically based
light**: volumetric fog, god rays, glossy wet surfaces, reflective water. The pixels must react to light like real
materials: wet cobbles shine, rust stays matte, a cliff's cracks catch shadow. So every material is a full PBR set
(colour, normal, roughness, height) drawn on **the same pixel grid**. Tropical island nation: warm sun, saturated
greens, red laterite earth, turquoise water, sun-bleached concrete, rust. Original work only: no copying or close
imitation of textures from existing games.

## Hard rules (technical)

| Rule | Value |
|---|---|
| **Texel density** | **32 pixels per metre** for the world (terrain, buildings, roads, vehicles' big panels). 64 px/m only for hero props held close to the camera (weapons, tools). Never mix densities on one surface. |
| **Tile size** | Texture side = metres covered × 32. Most materials: **128×128 px = 4×4 m**. Big-pattern materials (rock cliffs, field rows, roof tiles at distance): **256×256 px = 8×8 m**. Powers of two only. |
| **Seamless** | Every map tiles **perfectly in both directions** (no seam when repeated 3×3). Check by wrapping the image by half its size. |
| **Format** | PNG, 8 bits per channel, no embedded colour profile, no metadata beyond size. |
| **No baked lighting** | No painted sun direction, no cast shadows, no specular highlights. Small crevice darkening (ambient occlusion feel) is fine and wanted, but subtle. The engine does the light. |
| **Readable when mipmapped** | Avoid isolated 1-pixel high-contrast noise and 1-px checkerboard dithering: it shimmers when the camera moves at 300 m/s. Detail lives in **clusters of 2+ pixels**. Ordered dithering is fine in large soft gradients only. |
| **Palette** | 8–16 colours per material for albedo, **hue-shifted shading** (shadows cooler/bluer, lights warmer), no pure black (min ~0x14) or pure white (max ~0xF0). Materials that sit next to each other (sand → grass → jungle) should share a few colours so blends look intentional. |
| **Licence** | Original work, released CC0 (or owned by Bad Ideas Works). State the generator/tool used in the manifest. |

## Maps per material

All four maps share the exact same pixel grid (same features in the same pixels).

| Map | File suffix | Content | Colour space |
|---|---|---|---|
| Albedo | `_albedo.png` | RGB colour, final colours (see palette notes per material). No alpha unless the material needs cutouts (then RGBA and say so in the manifest). | sRGB |
| Normal | `_normal.png` | Tangent-space normal map, **OpenGL convention (+Y / green = up)**, derived from the height map, moderate strength (pixel bevels, not noise). Flat = (128, 128, 255). | linear |
| Roughness | `_roughness.png` | Greyscale, 0 = mirror-smooth, 255 = fully rough. Most ground is 170–240; wet/polished/metal bits lower. | linear |
| Height | `_height.png` | Greyscale, brighter = higher (pebbles, grass tufts, stones above mud). Used to blend materials (high bits win at the borders) and for the normal. | linear |

Optional `_ao.png` is NOT needed (crevice darkening goes into albedo, lightly).

## Folder and naming

```
Game/assets/textures/pixel/<set>/<set>_<name>_<map>.png       e.g. terrain/terrain_sand_albedo.png
Game/assets/textures/pixel/<set>/<set>_contact_sheet.png      every material's albedo 2×2 tiled, labelled (for review)
Game/assets/textures/pixel/manifest.json                      one entry per material (below)
tools/textures/gen_pixel_textures.py                          the generator, if made by code (preferred)
```

`manifest.json` entry:

```json
{
  "id": "terrain_sand",
  "set": "terrain",
  "size": 128,
  "metres": 4.0,
  "px_per_metre": 32,
  "maps": ["albedo", "normal", "roughness", "height"],
  "alpha": false,
  "palette": ["#e8d6a8", "#d9c28c", "..."],
  "seed": 1890,
  "generator": "tools/textures/gen_pixel_textures.py (or tool name)",
  "notes": "dry beach sand, faint wind ripples, a few shell fragments"
}
```

**Preferred method: a deterministic script** (Python + Pillow/numpy) with a seed per material, so we can tweak a
parameter and regenerate the whole set. If an image model is used instead, the files must still meet every rule
above (seamless, exact sizes, matching grids across maps).

## Batch 1 — terrain + basic ground (needed now)

Slices 0–7 replace the terrain's current photo textures, **in this order** (it matches the engine's `Surface` enum).

| # | id | Size | What it is | Palette / notes |
|---|---|---|---|---|
| 0 | `terrain_sand` | 128 | Dry tropical beach sand | Warm cream/beige; faint wind ripples (soft, 2–3 px wide), rare shell/coral bits; roughness high (~220). |
| 1 | `terrain_grass` | 128 | Short meadow grass, open ground | Saturated tropical green with yellow-green highlights, darker blue-green clumps; tufts as 2–4 px clusters; a few earth specks. |
| 2 | `terrain_jungle` | 128 | Jungle floor: leaf litter, moss, roots | Deep greens + olive + brown leaf shapes (3–6 px), tiny roots; darker and busier than grass. |
| 3 | `terrain_rock` | 256 | Grey volcanic cliff rock | Blue-grey with warm grey lights, strong cracks and ledges (height map matters most here), a little lichen. Used on steep slopes, projected from the side too, so no "up" direction. |
| 4 | `terrain_laterite` | 128 | Red tropical laterite soil (mines, red earth) | Rust red / orange / ochre, small pebbles, dry cracks; Red Basin's signature. |
| 5 | `terrain_ash` | 128 | Volcanic ash and gravel near Mount Caldera | Dark charcoal grey with brown/purple hints, fine gravel clusters, a few lighter pumice stones. |
| 6 | `terrain_fields` | 256 | Cultivated plantation soil with crop rows | Rows of green crops on brown soil, rows running along the texture's V axis, ~1 m apart (32 px). |
| 7 | `terrain_seabed` | 128 | Shallow sandy seabed | Paler, slightly greener sand than the beach, ripple marks, scattered pebbles/coral bits; seen through water. |
| 8 | `ground_asphalt` | 128 | Road asphalt | Dark warm grey, aggregate specks in clusters, roughness ~200; a little sun fading. |
| 9 | `ground_asphalt_cracked` | 128 | Worn asphalt with cracks and patches | Same palette as 8 (they must blend), cracks and a patched square. |
| 10 | `ground_dirt_road` | 128 | Packed dirt track | Brown/ochre, tyre-packed, small stones; must blend with grass and laterite. |
| 11 | `ground_concrete` | 128 | Concrete paving slabs (airfield aprons, harbour, plazas) | Warm light grey, slab joints every 2 m (64 px), stains; runway-friendly. |

## Batch 2+ — what's coming (ideas for later, don't make yet unless asked)

- **Buildings:** painted plaster (several colours), bare concrete, brick, corrugated metal (clean + rusty), terracotta
  roof tiles, wooden planks/siding, shutters, glass (with alpha), tiled floors, chain-link fence (alpha).
- **Infrastructure:** runway tarmac + markings decals, harbour concrete + bollard rust, rail sleepers/ballast,
  sandbags, concrete barriers, camouflage netting (alpha), Meridian Consortium corporate panels.
- **Vehicles:** car paint underlayer (neutral, tinted in engine), rust overlay, dirt/mud overlay, tyre rubber,
  interior fabric, dashboard plastic.
- **Nature extras:** wet sand, mud, river stones, coral reef, cliff with strata, palm bark, tropical leaves (alpha
  cards, for the tree generator if it wants them), flowers.
- **Decals (RGBA, alpha):** oil stains, cracks, tyre marks, puddle masks, bullet holes, scorch marks, graffiti and
  posters for the Free Vardessa Front and the Civic Coalition (original designs), road markings.
- **Effects:** water foam pattern, caustics pattern (tileable, greyscale), rain ripple sprite sheet, dust and smoke
  puffs (pixel-art flipbooks), muzzle flashes.

## How it gets used (so the art makes sense)

- Terrain: world-space planar UVs (top-down), each material repeats every `metres`; rock is also projected from the
  side on slopes (triplanar). Materials are blended per vertex; the **height map decides who wins** at borders.
- The shader samples with **anti-aliased pixel filtering**: crisp pixel edges up close, smooth at a distance.
  So pixel edges should look good when crisp: avoid sub-pixel smudges.
- Weather makes everything wetter and darker; puddles collect on flat ground. Roughness maps should leave room for
  that (don't make ground already shiny).
