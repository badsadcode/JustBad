"""Rebuild the Batch 1 pixel materials with Pillow and NumPy."""
import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont


ROOT = Path(__file__).resolve().parents[2] / "Game/assets/textures/pixel"

LUMA = np.array([0.2126, 0.7152, 0.0722])


def stitch_axis(rgb):
    """Quilt a continuous donor strip over the half-wrapped vertical seam."""
    size = len(rgb)
    mid = size // 2
    wrapped = np.roll(rgb, mid, axis=1)
    left, right = mid - 6, mid + 6
    target = wrapped[:, left:right].astype(float)
    # Select a strip with close colours in both overlap regions.
    def cost(start):
        delta = target - rgb[:, start:start + 12]
        return np.square(delta[:, [0, 1, 2, 9, 10, 11]]).mean()

    start = min(range(6, size - 17), key=cost)
    donor = rgb[:, start:start + 12]
    error = np.square(target - donor).sum(axis=2)
    # Minimum-error cut down each three-pixel overlap.
    def cut(costs):
        total = costs[0].copy()
        parent = np.zeros_like(costs, dtype=int)
        for y in range(1, size):
            pad = np.pad(total, 1, constant_values=np.inf)
            options = np.stack([pad[i:i + 3] for i in range(3)])
            parent[y] = np.arange(3) + options.argmin(axis=0) - 1
            total = costs[y] + options.min(axis=0)
        path = np.empty(size, dtype=int)
        path[-1] = total.argmin()
        for y in range(size - 1, 0, -1):
            path[y - 1] = parent[y, path[y]]
        return path

    lo, hi = cut(error[:, :3]), 9 + cut(error[:, -3:])
    for y in range(size):
        wrapped[y, left + lo[y]:left + hi[y]] = donor[y, lo[y]:hi[y]]
    return wrapped



# Earth and mineral accents are shared across the surfaces they interrupt.
EARTH = [(151, 124, 78), (165, 141, 90)]
RUST = [(160, 93, 55), (184, 121, 69)]
SHARED = {
    "terrain_sand": EARTH, "terrain_grass": EARTH, "terrain_jungle": EARTH,
    "terrain_laterite": RUST, "ground_dirt_road": RUST + EARTH,
}
# Base height, relief amplitude, roughness at dark / mid / light / palest tones.
PROFILE = {
    "terrain_sand": (85, 54, [211, 226, 222, 184]),
    "terrain_grass": (65, 82, [213, 230, 218, 201]),
    "terrain_jungle": (62, 75, [185, 222, 210, 192]),
    "terrain_rock": (48, 125, [216, 196, 180, 173]),
    "terrain_laterite": (63, 80, [225, 235, 213, 182]),
    "terrain_ash": (75, 56, [229, 238, 218, 192]),
    "terrain_fields": (65, 48, [208, 230, 212, 197]),
    "terrain_seabed": (85, 48, [173, 190, 176, 149]),
    "ground_asphalt": (91, 40, [205, 206, 193, 178]),
    "ground_asphalt_cracked": (65, 65, [222, 205, 193, 178]),
    "ground_dirt_road": (78, 61, [218, 210, 198, 176]),
    "ground_concrete": (77, 52, [220, 211, 196, 186]),
}


def remove_singletons(rgb):
    size = len(rgb)
    for y, x in np.ndindex(size, size):
        neighbours = np.array([rgb[(y+j) % size, (x+i) % size]
                               for j in (-1, 0, 1) for i in (-1, 0, 1) if i or j])
        distances = np.square(neighbours.astype(float) - rgb[y, x]).sum(axis=1)
        if distances.min() > 0:
            rgb[y, x] = neighbours[distances.argmin()]


def source_tile(entry):
    size = entry["size"]
    with Image.open(ROOT / "_source" / (entry["id"] + ".png")) as source:
        return source.convert("RGB").resize((size, size), Image.Resampling.BOX)


def quantize(tile, name, asphalt_palette):
    if name.startswith("ground_asphalt"):
        img = tile.quantize(palette=asphalt_palette, dither=Image.Dither.NONE)
    else:
        img = tile.quantize(16, Image.Quantize.MEDIANCUT)
    colours, inverse, counts = np.unique(np.asarray(img.convert("RGB")).reshape(-1, 3),
                                          axis=0, return_inverse=True, return_counts=True)
    colours = colours.astype(float)
    available = np.ones(len(colours), dtype=bool)
    for accent in SHARED.get(name, []):
        # Replace a small existing cluster class to retain the image's placement.
        cost = np.linalg.norm(colours - accent, axis=1) + 400 * counts / counts.sum()
        i = np.where(available, cost, np.inf).argmin()
        colours[i] = accent
        available[i] = False
    return np.clip(colours[inverse].reshape(tile.height, tile.width, 3), 20, 240).astype("uint8")


def finish_tile(rgb, name):
    # Concrete's outer edges already run through the slab joint. Quilting
    # across that line would fill a structural joint with paving.
    if name != "ground_concrete":
        rgb = stitch_axis(stitch_axis(rgb).transpose(1, 0, 2)).transpose(1, 0, 2).copy()
    if name == "ground_asphalt_cracked":
        # Keep the generated square repair together on a single tile.
        rgb = np.roll(rgb, (len(rgb)//2, len(rgb)//2), (0, 1))
    remove_singletons(rgb)
    return rgb


def derive(rgb, name):
    base, amplitude, rough = PROFILE[name]
    tone = rgb @ LUMA
    relief = (tone - tone.min()) / max(float(np.ptp(tone)), 1)
    roughness = np.interp(relief, [0, .55, .86, 1], rough)
    if name == "terrain_fields":
        r, g, b = rgb.astype(float).transpose(2, 0, 1)
        relief += .9 * ((g > r) & (g > b))
    adjacent = sum(np.roll(relief, s, a) for s in (-1, 1) for a in (0, 1)) / 4
    height = np.rint(base + amplitude * relief + 5 * np.minimum(relief, adjacent))

    def sobel(axis):
        delta = np.roll(height, -1, axis) - np.roll(height, 1, axis)
        return (np.roll(delta, 1, 1-axis) + 2*delta + np.roll(delta, -1, 1-axis)) / 8

    normal = np.stack([-sobel(1)/65, sobel(0)/65, np.ones_like(height)], axis=-1)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    return dict(albedo=rgb, normal=np.rint((normal+1)*127.5).astype("uint8"),
                roughness=np.rint(roughness).astype("uint8"), height=height.astype("uint8"))


def sheet_for(group, entries):
    cols = 4 if group == "terrain" else 2
    width = 384
    sheet = Image.new("RGB", (cols*(width+8), ((len(entries)+cols-1)//cols)*(width+38)), "#292825")
    draw = ImageDraw.Draw(sheet)
    for i, e in enumerate(entries):
        name = e["id"]
        with Image.open(ROOT / group / f"{name}_albedo.png") as img:
            tiled = Image.fromarray(np.tile(np.asarray(img), (2, 2, 1)))
        x, y = (i % cols)*(width+8)+4, (i//cols)*(width+38)
        sheet.paste(tiled.resize((width,width), Image.Resampling.NEAREST), (x,y))
        draw.text((x+width//2,y+width+16), name, anchor="mm", fill="#efe6cf",
                  font=ImageFont.load_default(size=16))
    sheet.save(ROOT / group / f"{group}_contact_sheet.png")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--from-source", action="store_true", help="rebuild albedos from original images")
    args = parser.parse_args()
    manifest = ROOT / "manifest.json"
    entries = json.loads(manifest.read_text(encoding="utf-8-sig"))
    if args.from_source:
        pooled = np.concatenate([np.asarray(source_tile(e)) for e in entries
                                 if e["id"].startswith("ground_asphalt")])
        common = Image.fromarray(pooled).quantize(16, Image.Quantize.MEDIANCUT)
    for e in entries:
        name, size = e["id"], e["size"]
        prefix = ROOT / e["set"] / name
        if args.from_source:
            rgb = finish_tile(quantize(source_tile(e), name, common), name)
        else:
            with Image.open(f"{prefix}_albedo.png") as img:
                assert img.mode == "RGB" and img.size == (size, size)
                rgb = np.asarray(img)
        colours = np.unique(rgb.reshape(-1,3), axis=0)
        assert 8 <= len(colours) <= 16, (name, len(colours))
        e["palette"] = ["#%02x%02x%02x" % tuple(c) for c in colours]
        qa = {"edge_max_xy": {}}
        for kind, grid in derive(rgb, name).items():
            path = f"{prefix}_{kind}.png"
            Image.fromarray(grid).save(path)
            with Image.open(path) as img:
                assert img.mode == ("RGB" if grid.ndim == 3 else "L")
                assert img.size == (size, size) and not img.info and np.array_equal(img, grid)
            v = grid.astype(int)
            qa["edge_max_xy"][kind] = [int(abs(v[:,0]-v[:,-1]).max()), int(abs(v[0]-v[-1]).max())]
            if kind == "normal":
                qa["mean_normal"] = grid.mean(axis=(0,1)).round(2).tolist()
        qa["top_bottom_luma"] = [round(float((half @ LUMA).mean()), 2) for half in np.split(rgb, 2)]
        e["checks"] = qa
        print(name, len(colours), qa)
    for group in ("terrain", "ground"):
        sheet_for(group, [e for e in entries if e["set"] == group])
    manifest.write_text(json.dumps(entries, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
