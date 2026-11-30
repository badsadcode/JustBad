"""Pack the pixel-art terrain set (docs/art/PIXEL_TEXTURE_SPEC.md, batch 1) into two texture arrays for Godot.

    python -I tools/textures/pack_pixel_terrain.py

Reads Game/assets/textures/pixel/terrain/*, writes into Game/assets/textures/pixel/:
    terrain_pixel_albedo_rough.png   RGBA, 256 x 2048: 8 slices in Surface order, RGB colour (sRGB), A roughness
    terrain_pixel_normal.png         RGB, same layout, OpenGL normals
    terrain_pixel.json               per slice: id, metres covered, average colour

Slices are 256 x 256; 128-px materials (4 m) are upscaled 2x with NEAREST, so every texel stays a crisp square and
the shader still knows each slice covers its own `metres`. Lossless on purpose: GPU block compression smears pixel art.
"""
import json
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
PIXEL = ROOT / "Game" / "assets" / "textures" / "pixel"
ORDER = ["sand", "grass", "jungle", "rock", "laterite", "ash", "fields", "seabed"]   # = Core Surface enum
SLICE = 256


def main() -> None:
    manifest = {m["id"]: m for m in json.loads((PIXEL / "manifest.json").read_text(encoding="utf-8"))}
    albedo = Image.new("RGBA", (SLICE, SLICE * len(ORDER)))
    normal = Image.new("RGB", (SLICE, SLICE * len(ORDER)))
    info = []
    for i, name in enumerate(ORDER):
        mid = f"terrain_{name}"
        base = PIXEL / "terrain" / mid
        c = Image.open(f"{base}_albedo.png").convert("RGB")
        r = Image.open(f"{base}_roughness.png").convert("L")
        n = Image.open(f"{base}_normal.png").convert("RGB")
        scale = SLICE // c.width
        if scale != 1:
            c, r, n = (im.resize((SLICE, SLICE), Image.NEAREST) for im in (c, r, n))
        rgba = c.copy()
        rgba.putalpha(r)
        albedo.paste(rgba, (0, i * SLICE))
        normal.paste(n, (0, i * SLICE))
        avg = c.resize((1, 1), Image.BOX).getpixel((0, 0))
        info.append({"id": mid, "metres": manifest[mid]["metres"], "average_srgb": [round(v / 255, 4) for v in avg]})
        print(f"slice {i}: {mid:18s} {manifest[mid]['metres']} m, x{scale}")
    albedo.save(PIXEL / "terrain_pixel_albedo_rough.png", optimize=True)
    normal.save(PIXEL / "terrain_pixel_normal.png", optimize=True)
    (PIXEL / "terrain_pixel.json").write_text(json.dumps({"slices": info}, indent=2) + "\n", encoding="utf-8")
    print("wrote", PIXEL)


if __name__ == "__main__":
    main()
