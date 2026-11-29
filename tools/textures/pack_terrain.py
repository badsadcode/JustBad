"""Pack the terrain's surface textures into two texture arrays for Godot (one slice per Surface, in enum order).

    python -I tools/textures/pack_terrain.py <folder with extracted ambientCG maps> [--out Game/assets/textures/terrain]

Outputs:
    terrain_albedo_rough.webp   RGB = colour (sRGB), A = roughness      (1024 x 8192: 8 slices stacked vertically)
    terrain_normal.webp         RGB = OpenGL-style normal map
    terrain_textures.json       per-slice average colour (the shader tints each slice to the palette colour)

Sources (all CC0, ambientCG.com): see SOURCES below and Game/assets/textures/terrain/LICENSE.md.
"""
import json
import sys
from pathlib import Path

from PIL import Image

# Surface enum order: Sand, Grass, Jungle, Rock, Laterite, Ash, Fields, Seabed
SOURCES = ["Ground054", "Grass004", "Ground037", "Rock058", "Ground103", "Gravel043", "Ground048", "Ground054"]
SIZE = 1024


def find(folder: Path, asset: str, suffix: str) -> Path:
    hits = list(folder.rglob(f"{asset}_1K-JPG_{suffix}.jpg"))
    if not hits:
        sys.exit(f"missing {asset} {suffix} in {folder}")
    return hits[0]


def main() -> None:
    src = Path(sys.argv[1])
    out = Path(sys.argv[sys.argv.index("--out") + 1]) if "--out" in sys.argv else Path("Game/assets/textures/terrain")
    out.mkdir(parents=True, exist_ok=True)
    albedo = Image.new("RGBA", (SIZE, SIZE * len(SOURCES)))
    normal = Image.new("RGB", (SIZE, SIZE * len(SOURCES)))
    averages = []
    for i, asset in enumerate(SOURCES):
        c = Image.open(find(src, asset, "Color")).convert("RGB").resize((SIZE, SIZE), Image.LANCZOS)
        r = Image.open(find(src, asset, "Roughness")).convert("L").resize((SIZE, SIZE), Image.LANCZOS)
        n = Image.open(find(src, asset, "NormalGL")).convert("RGB").resize((SIZE, SIZE), Image.LANCZOS)
        rgba = c.copy()
        rgba.putalpha(r)
        albedo.paste(rgba, (0, i * SIZE))
        normal.paste(n, (0, i * SIZE))
        avg = c.resize((1, 1), Image.BOX).getpixel((0, 0))
        averages.append([round(v / 255, 4) for v in avg])
        print(f"slice {i}: {asset} average {averages[-1]}")
    albedo.save(out / "terrain_albedo_rough.webp", quality=90, method=6)
    normal.save(out / "terrain_normal.webp", quality=92, method=6)
    (out / "terrain_textures.json").write_text(json.dumps({"sources": SOURCES, "average_srgb": averages}, indent=2) + "\n")
    print("wrote", out)


if __name__ == "__main__":
    main()
