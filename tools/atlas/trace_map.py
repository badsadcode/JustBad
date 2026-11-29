"""Trace the Vardessa map proposal into paintable world-atlas masks.

    python tools/atlas/trace_map.py [--map docs/map/vardessa_map_v1.webp] [--out Game/world/atlas] [--force]

Outputs (2048 x 2048, one pixel = 31.25 m, north up, x east, y south; world origin = top-left):
    land.png       255 = land, 0 = sea
    shallows.png   0..255 shallow-water strength (reefs, lagoons, sandbanks), sea only
    regions.png    8-bit region id per land pixel (0 = sea), see regions.json
    regions.json   id -> key, name, colour
    preview.png    review overlay (not used by the game)

Hand-painted files win: an existing output is NOT overwritten unless --force is given (D8).
features.json is hand-authored and never written by this script.

Needs numpy, pillow, scipy.
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage as ndi

SIZE = 2048            # atlas resolution
WORLD_KM = 64.0

# Map v1 frame: grid lines measured from the image (0 km and 64 km lines). The AI-drawn map is slightly
# non-square, so x and y scale differ a little; we stretch it onto the square world.
FRAME_X = (390.0, 1330.0)
FRAME_Y = (34.0, 939.0)

# Region seeds in world km (x east, y south). Region = nearest seed (Voronoi over land), then hand repaint.
REGIONS = [
    # id, key, name, colour, seeds (km)
    (1, "northern_reach", "Northern Reach", (86, 130, 92), [(9, 12), (14, 6), (5, 2), (18, 15)]),
    (2, "cape_meridian", "Cape Meridian", (120, 132, 170), [(53, 9), (59, 6), (47, 8)]),
    (3, "green_spine", "The Green Spine", (52, 120, 52), [(30, 15), (27, 22), (35, 20), (24, 13), (38, 13)]),
    (4, "port_aurora", "Port Aurora", (190, 170, 120), [(52, 26), (48, 29)]),
    (5, "red_basin", "Red Basin", (178, 92, 52), [(12, 32), (8, 37), (16, 29)]),
    (6, "isla_brava", "Isla Brava", (170, 180, 60), [(27, 44), (22, 49), (32, 40), (16, 46)]),
    (7, "saint_orlan", "Saint Orlan", (225, 150, 170), [(54, 40), (58, 45), (50, 36)]),
    (8, "forgotten_keys", "The Forgotten Keys", (60, 190, 200), [(45, 59), (52, 57), (58, 55), (39, 60)]),
]


def classify(rgb: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Per source pixel: 1 land, 0 water, -1 unknown (labels, icons, roads, bridges); plus shallow strength."""
    r, g, b = (rgb[..., i].astype(np.int32) for i in range(3))
    mx, mn = np.maximum(np.maximum(r, g), b), np.minimum(np.minimum(r, g), b)
    water = (b > r + 18) & (b * 100 >= g * 92)
    cls = np.where(water, 0, 1)
    whiteish = (mn > 165) & (mx - mn < 45)                    # labels, icons, white roads, piers
    yellow = (r > 150) & (g > 115) & (b < 110) & (r - b > 70)  # road and bridge lines
    pale_blue = (r > 125) & (b > 175)                          # the sea-coloured "VARDESSA ARCHIPELAGO" lettering
    unknown = whiteish | yellow | pale_blue
    cls[unknown] = -1
    # shallow water: bright turquoise (green channel high relative to deep navy). Anti-aliased label edges are
    # light blue too, so nothing near a label/icon counts.
    near_label = ndi.binary_dilation(unknown, iterations=3)
    shallow = np.clip((g - 70) / 110.0, 0, 1) * (water & ~near_label)
    return cls, shallow


def fill_unknown(cls: np.ndarray) -> np.ndarray:
    """Give unknown pixels the majority class of their known neighbourhood (grows inward until done)."""
    cls = cls.copy()
    for radius in (2, 3, 5, 8, 12, 18):
        unknown = cls < 0
        if not unknown.any():
            break
        known = ~unknown
        size = 2 * radius + 1
        land_frac = ndi.uniform_filter((cls == 1).astype(float), size)
        known_frac = ndi.uniform_filter(known.astype(float), size)
        ok = unknown & (known_frac > 0.05)
        cls[ok] = (land_frac[ok] / known_frac[ok] > 0.5).astype(cls.dtype)
    cls[cls < 0] = 0
    return cls


def to_atlas(field: np.ndarray) -> np.ndarray:
    """Resample a frame-cropped float field (rows=y) to SIZE x SIZE, bicubic."""
    img = Image.fromarray(field.astype(np.float32), mode="F")
    return np.asarray(img.resize((SIZE, SIZE), Image.BICUBIC))


def save_png(path: Path, arr: np.ndarray, force: bool, mode: str = "L") -> None:
    if path.exists() and not force:
        print(f"  keep {path} (exists; use --force to overwrite a hand-painted file)")
        return
    Image.fromarray(arr.astype(np.uint8), mode=mode).save(path, optimize=True)
    print(f"  wrote {path}")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--map", default="docs/map/vardessa_map_v1.webp")
    ap.add_argument("--out", default="Game/world/atlas")
    ap.add_argument("--force", action="store_true")
    args = ap.parse_args()
    out = Path(args.out)
    out.mkdir(parents=True, exist_ok=True)

    src = np.asarray(Image.open(args.map).convert("RGB"))
    x0, x1 = (int(round(v)) for v in FRAME_X)
    y0, y1 = (int(round(v)) for v in FRAME_Y)
    crop = src[y0:y1, x0:x1]

    cls, shallow = classify(crop)
    cls = fill_unknown(cls)
    # remove specks: lone land pixels in the sea and lone sea pixels in the land (< ~0.02 km2)
    land = ndi.binary_opening(cls == 1, iterations=1)
    land = ndi.binary_closing(land, iterations=1)
    # fill only tiny enclosed sea specks (text remnants); real enclosed lagoons stay water
    holes = ndi.binary_fill_holes(land) & ~land
    lbl, n = ndi.label(holes)
    if n:
        sizes = ndi.sum(holes, lbl, range(1, n + 1))
        # dark shading, rivers and roofs read as water: enclosed dark 'lakes' are filled (map v1 shows no lakes;
        # Tom paints real ones by hand). Turquoise enclosed water is a real lagoon (Saint Orlan) and stays.
        mean_shallow = ndi.mean(shallow, lbl, range(1, n + 1))
        land |= np.isin(lbl, 1 + np.flatnonzero(np.asarray(mean_shallow) < 0.3))

    # smooth coast at atlas resolution
    land_f = to_atlas(ndi.gaussian_filter(land.astype(float), 0.8))
    land_a = land_f > 0.5
    lbl, n = ndi.label(land_a)
    sizes = ndi.sum(land_a, lbl, range(1, n + 1))
    land_a &= ~np.isin(lbl, 1 + np.flatnonzero(sizes < 40))   # drop islets under ~0.04 km2 (tracing noise)

    sh = to_atlas(ndi.gaussian_filter(shallow, 1.2))
    sh = np.clip(sh, 0, 1) * ~land_a
    # shallows always fringe the coast a little
    dist_sea = ndi.distance_transform_edt(~land_a)
    sh = np.maximum(sh, np.clip(1 - dist_sea / 6.0, 0, 1) * 0.6) * ~land_a

    # regions: nearest seed over land
    px_per_km = SIZE / WORLD_KM
    seeds, seed_ids = [], []
    for rid, _key, _name, _col, pts in REGIONS:
        for (kx, ky) in pts:
            seeds.append((ky * px_per_km, kx * px_per_km))
            seed_ids.append(rid)
    seeds = np.array(seeds)
    seed_ids = np.array(seed_ids)
    yy, xx = np.mgrid[0:SIZE:4, 0:SIZE:4]  # coarse grid, then upsample (fast and good enough)
    d = (yy[..., None] - seeds[:, 0]) ** 2 + (xx[..., None] - seeds[:, 1]) ** 2
    coarse = seed_ids[np.argmin(d, axis=-1)].astype(np.uint8)
    regions = np.kron(coarse, np.ones((4, 4), np.uint8))[:SIZE, :SIZE]
    regions = np.where(land_a, regions, 0).astype(np.uint8)
    # an island is one region: everything except the big joined landmass takes its majority region
    lbl, n = ndi.label(land_a)
    for i, sl in enumerate(ndi.find_objects(lbl), start=1):
        part = lbl[sl] == i
        if part.sum() * (WORLD_KM / SIZE) ** 2 > 150:
            continue
        ids, counts = np.unique(regions[sl][part], return_counts=True)
        regions[sl][part] = ids[np.argmax(counts)]

    save_png(out / "land.png", land_a * 255, args.force)
    save_png(out / "shallows.png", sh * 255, args.force)
    save_png(out / "regions.png", regions, args.force)
    legend = {"cell_m": WORLD_KM * 1000 / SIZE, "size": SIZE,
              "regions": [{"id": rid, "key": key, "name": name, "colour": list(col)}
                          for rid, key, name, col, _ in REGIONS]}
    (out / "regions.json").write_text(json.dumps(legend, indent=2) + "\n", encoding="utf-8")

    # preview overlay (always rewritten)
    pal = np.zeros((256, 3), np.uint8)
    for rid, _k, _n, col, _ in REGIONS:
        pal[rid] = col
    sea = np.stack([12 + sh * 40, 40 + sh * 150, 70 + sh * 120], -1)
    rgb = np.where(land_a[..., None], pal[regions], sea).astype(np.uint8)
    edge = land_a & ~ndi.binary_erosion(land_a)
    rgb[edge] = (240, 240, 230)
    for i in range(0, SIZE, SIZE // 8):
        rgb[i, :] = rgb[:, i] = (60, 80, 100)
    Image.fromarray(rgb).save(out / "preview.png", optimize=True)

    # stats
    cell_km2 = (WORLD_KM / SIZE) ** 2
    lbl, n = ndi.label(land_a)
    sizes = np.sort(ndi.sum(land_a, lbl, range(1, n + 1)))[::-1] * cell_km2
    print(f"land {land_a.sum() * cell_km2:.0f} km2 of {WORLD_KM ** 2:.0f}; islands {n}; "
          f"largest {', '.join(f'{s:.1f}' for s in sizes[:8])} km2")
    for rid, key, *_ in REGIONS:
        print(f"  {key:15s} {np.count_nonzero(regions == rid) * cell_km2:7.1f} km2")


if __name__ == "__main__":
    main()
