"""Import JUST BAD's tree palette from Tom's vegetation packs (D32).

    python -I tools/vegetation/import_vegetation.py [--packs E:/AntiGrav/JustBadTEXTURES]

The packs (Vegetation_Pack, Tree_Expansion, Jungle_Trees, Taiga_Tundra_Islands .zip) hold 96 species; Vardessa is
tropical (14° N), so PALETTE below picks the ~40 that belong there and tags each with the zones it will be planted in.
For every species, forms A and B, LOD0 and LOD1:
  * the GLB is rewritten with its geometry only (positions, normals, UVs, vertex colours; material names and alpha
    settings kept, images dropped): every file of a species embedded the same textures, and the game draws them
    with its own foliage/bark shaders anyway;
  * each material's texture is written once per species: the original (`<id>_<slot>.png`) and a pixel-art version
    at ~32-40 px per metre like the terrain (`<id>_<slot>_px.png`: box-downscaled 4-5x, a 1-bit alpha mask, at most
    16 colours for leaves, 12 for bark; transparent texels take their neighbours' colour so mipmaps don't fringe);
  * Game/assets/vegetation/vegetation.json lists species, zones, forms (height, triangles) and materials.
Outputs are committed; the game never needs the zips. Deterministic: same packs, same bytes.
"""
import argparse
import hashlib
import io
import json
import struct
import sys
import zipfile
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Game" / "assets" / "vegetation"

# id -> (pack, folder/stem, zones). Zones are where the scatter (next step) will plant it:
#   beach (sand above the tide line), strand (just behind the beach), mangrove (sheltered shallow lagoons),
#   jungle_emergent / jungle_canopy / jungle_gap / jungle_under (Green Spine and the inland Keys, by layer),
#   plantation (Isla Brava rows), town (Port Aurora, Saint Orlan, Cape Meridian streets and gardens),
#   dry (Red Basin, laterite), pine (Northern Reach forests), montane (high slopes of Mount Caldera), ground (low plants)
PALETTE = {
    "coconut_palm":         ("Vegetation_Pack", "Coastal_wetland/coconut_palm", ["beach", "strand", "plantation", "town"]),
    "red_mangrove":         ("Vegetation_Pack", "Coastal_wetland/red_mangrove", ["mangrove"]),
    "buttonwood":           ("Vegetation_Pack", "Coastal_wetland/buttonwood", ["mangrove", "strand"]),
    "kapok":                ("Vegetation_Pack", "Tropical_rainforest/kapok", ["jungle_emergent"]),
    "cacao":                ("Vegetation_Pack", "Tropical_rainforest/cacao", ["jungle_under", "plantation"]),
    "wild_coffee":          ("Vegetation_Pack", "Tropical_rainforest/wild_coffee", ["jungle_under"]),
    "umbrella_thorn":       ("Vegetation_Pack", "Savanna/umbrella_thorn", ["dry"]),
    "african_baobab":       ("Vegetation_Pack", "Savanna/african_baobab", ["dry"]),
    "sickle_bush":          ("Vegetation_Pack", "Savanna/sickle_bush", ["dry"]),
    "italian_stone_pine":   ("Vegetation_Pack", "Mediterranean_scrub/italian_stone_pine", ["pine"]),
    "mountain_pine":        ("Vegetation_Pack", "Montane_and_alpine/mountain_pine", ["montane"]),
    "royal_palm":           ("Tree_Expansion", "Feather_palms/royal_palm", ["town", "jungle_gap", "plantation"]),
    "areca_palm":           ("Tree_Expansion", "Feather_palms/areca_palm", ["town", "jungle_under"]),
    "canary_date_palm":     ("Tree_Expansion", "Feather_palms/canary_island_date_palm", ["town"]),
    "california_fan_palm":  ("Tree_Expansion", "Fan_palms/california_fan_palm", ["town"]),
    "yang_oil_tree":        ("Jungle_Trees", "Vietnam_-_canopy_giants/yang_oil_tree", ["jungle_emergent"]),
    "tung_tree":            ("Jungle_Trees", "Vietnam_-_canopy_giants/tung_tree", ["jungle_emergent"]),
    "sapele":               ("Jungle_Trees", "African_rainforest_-_emergents/sapele", ["jungle_emergent"]),
    "obeche":               ("Jungle_Trees", "African_rainforest_-_emergents/obeche", ["jungle_emergent"]),
    "iroko":                ("Jungle_Trees", "African_rainforest_-_upper_canopy/iroko", ["jungle_canopy"]),
    "limba":                ("Jungle_Trees", "African_rainforest_-_upper_canopy/limba", ["jungle_canopy"]),
    "siamese_rosewood":     ("Jungle_Trees", "Vietnam_-_seasonal_forests/siamese_rosewood", ["jungle_canopy", "pine"]),
    "crape_myrtle":         ("Jungle_Trees", "Vietnam_-_seasonal_forests/crape_myrtle", ["town", "pine"]),
    "weeping_fig":          ("Jungle_Trees", "Vietnam_-_lowland_figs/weeping_fig", ["town", "jungle_canopy"]),
    "cluster_fig":          ("Jungle_Trees", "Vietnam_-_lowland_figs/cluster_fig", ["jungle_canopy"]),
    "chinese_banyan":       ("Jungle_Trees", "Vietnam_-_lowland_figs/chinese_banyan", ["town", "jungle_canopy"]),
    "tall_stilt_mangrove":  ("Jungle_Trees", "Vietnam_-_wetland_margins/tall_stilt_mangrove", ["mangrove"]),
    "mangrove_apple":       ("Jungle_Trees", "Vietnam_-_wetland_margins/mangrove_apple", ["mangrove"]),
    "mangrove_fan_palm":    ("Jungle_Trees", "Vietnam_-_wetland_margins/mangrove_fan_palm", ["mangrove", "jungle_under"]),
    "african_umbrella_tree": ("Jungle_Trees", "African_rainforest_-_forest_gaps/african_umbrella_tree", ["jungle_gap"]),
    "african_oil_palm":     ("Jungle_Trees", "African_rainforest_-_forest_gaps/african_oil_palm", ["jungle_gap", "plantation"]),
    "robusta_coffee":       ("Jungle_Trees", "African_rainforest_-_lower_layers/robusta_coffee", ["jungle_under", "plantation"]),
    "beach_she_oak":        ("Taiga_Tundra_Islands", "Pacific_islands_-_strand_forest/beach_she-oak", ["strand", "pine"]),
    "beach_calophyllum":    ("Taiga_Tundra_Islands", "Pacific_islands_-_strand_forest/beach_calophyllum", ["strand"]),
    "sea_trumpet":          ("Taiga_Tundra_Islands", "Pacific_islands_-_strand_forest/sea_trumpet", ["strand"]),
    "hala_screw_pine":      ("Taiga_Tundra_Islands", "Pacific_islands_-_coastal_woodland/hala_screw_pine", ["beach", "strand"]),
    "tree_heliotrope":      ("Taiga_Tundra_Islands", "Pacific_islands_-_coastal_woodland/tree_heliotrope", ["strand", "dry"]),
    "sea_lettuce_tree":     ("Taiga_Tundra_Islands", "Pacific_islands_-_coastal_woodland/sea_lettuce_tree", ["beach", "strand"]),
    "breadfruit":           ("Taiga_Tundra_Islands", "Pacific_islands_-_inland_woodland/breadfruit", ["plantation", "jungle_canopy"]),
    "noni":                 ("Taiga_Tundra_Islands", "Pacific_islands_-_inland_woodland/noni", ["jungle_under"]),
    "beach_morning_glory":  ("Taiga_Tundra_Islands", "Pacific_islands_-_ground_layer/beach_morning_glory", ["beach", "ground"]),
    "beach_spinifex":       ("Taiga_Tundra_Islands", "Pacific_islands_-_ground_layer/beach_spinifex", ["beach", "montane", "ground"]),
    "birds_nest_fern":      ("Taiga_Tundra_Islands", "Pacific_islands_-_ground_layer/bird's_nest_fern", ["jungle_under", "ground"]),
}

CT = {5126: np.float32, 5123: np.uint16, 5125: np.uint32, 5121: np.uint8}
NCOMP = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}
FOLIAGE_PX, BARK_PX = 36.0, 34.0   # target pixels per metre (the terrain is 32; leaves a touch finer)


def parse_glb(data):
    if data[:4] != b"glTF":
        raise ValueError("not a GLB")
    jlen = struct.unpack("<I", data[12:16])[0]
    j = json.loads(data[20:20 + jlen])
    bin_off = 20 + jlen + 8
    blen = struct.unpack("<I", data[20 + jlen:24 + jlen])[0]
    return j, data[bin_off:bin_off + blen]


def accessor(j, binary, i):
    a = j["accessors"][i]
    bv = j["bufferViews"][a["bufferView"]]
    n = a["count"] * NCOMP[a["type"]]
    arr = np.frombuffer(binary, dtype=CT[a["componentType"]], count=n, offset=bv.get("byteOffset", 0) + a.get("byteOffset", 0))
    return arr.reshape(a["count"], NCOMP[a["type"]])


def image_bytes(j, binary, tex_index):
    im = j["images"][j["textures"][tex_index]["source"]]
    bv = j["bufferViews"][im["bufferView"]]
    return binary[bv.get("byteOffset", 0):bv.get("byteOffset", 0) + bv["byteLength"]]


def strip_glb(j, binary):
    """The same GLB without images, textures and samplers; the binary chunk rebuilt from the bufferViews still used."""
    j = json.loads(json.dumps(j))
    for m in j.get("materials", []):
        pbr = m.get("pbrMetallicRoughness", {})
        pbr.pop("baseColorTexture", None)
        for k in ("normalTexture", "occlusionTexture", "emissiveTexture"):
            m.pop(k, None)
    for k in ("images", "textures", "samplers"):
        j.pop(k, None)
    used = sorted({a["bufferView"] for a in j["accessors"] if "bufferView" in a})
    remap, out = {}, bytearray()
    views = []
    for old in used:
        bv = dict(j["bufferViews"][old])
        start = bv.get("byteOffset", 0)
        chunk = binary[start:start + bv["byteLength"]]
        while len(out) % 4:
            out.append(0)
        bv["byteOffset"] = len(out)
        bv["buffer"] = 0
        out += chunk
        remap[old] = len(views)
        views.append(bv)
    for a in j["accessors"]:
        if "bufferView" in a:
            a["bufferView"] = remap[a["bufferView"]]
    j["bufferViews"] = views
    while len(out) % 4:
        out.append(0)
    j["buffers"] = [{"byteLength": len(out)}]
    j.setdefault("asset", {})["generator"] = "Biome vegetation pack, stripped by JUST BAD tools/vegetation (D32)"
    js = json.dumps(j, separators=(",", ":"), sort_keys=True).encode()
    while len(js) % 4:
        js += b" "
    total = 12 + 8 + len(js) + 8 + len(out)
    return (b"glTF" + struct.pack("<II", 2, total) + struct.pack("<I", len(js)) + b"JSON" + js
            + struct.pack("<I", len(out)) + b"BIN\x00" + bytes(out))


def px_per_metre(j, binary, prim, size):
    """Median texture pixels per metre along the primitive's triangle edges."""
    p = accessor(j, binary, prim["attributes"]["POSITION"]).astype(np.float64)
    uv = accessor(j, binary, prim["attributes"]["TEXCOORD_0"]).astype(np.float64)
    idx = accessor(j, binary, prim["indices"]).reshape(-1, 3)
    ew = np.linalg.norm(p[idx[:, 1]] - p[idx[:, 0]], axis=1)
    eu = np.linalg.norm((uv[idx[:, 1]] - uv[idx[:, 0]]) * np.array(size), axis=1)
    ok = ew > 1e-3
    return float(np.median(eu[ok] / ew[ok]))


def bleed(rgb, mask, rounds=16):
    """Transparent texels take the average colour of opaque neighbours (repeatedly), so mipmaps don't fringe."""
    rgb = rgb.astype(np.float32).copy()
    have = mask.copy()
    for _ in range(rounds):
        if have.all():
            break
        acc = np.zeros_like(rgb)
        cnt = np.zeros(have.shape, np.float32)
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, 1), (-1, 1), (1, -1)):
            sh = np.roll(np.roll(have, dy, 0), dx, 1)
            acc += np.roll(np.roll(rgb, dy, 0), dx, 1) * sh[..., None]
            cnt += sh
        grow = (~have) & (cnt > 0)
        rgb[grow] = acc[grow] / cnt[grow][:, None]
        have = have | grow
    return rgb


def pixelate(img, factor, colours, alpha_cutoff):
    """Box-downscale by an integer factor, 1-bit alpha, a small palette."""
    img = img.convert("RGBA")
    w, h = img.size
    factor = max(1, min(factor, w // 16, h // 16))   # never below 16 texels a side (thin twigs measure very dense)
    nw, nh = w // factor, h // factor
    a = np.asarray(img, np.float32) / 255.0
    rgb, al = a[..., :3], a[..., 3]
    # average colour weighted by alpha (premultiplied), coverage by plain average
    pre = rgb * al[..., None]
    def box(x):
        x = x[: nh * factor, : nw * factor]
        return x.reshape(nh, factor, nw, factor, *x.shape[2:]).mean(axis=(1, 3))
    cov = box(al)
    col = box(pre) / np.maximum(cov[..., None], 1e-4)
    mask = cov >= alpha_cutoff
    if mask.any():
        q = Image.fromarray((np.clip(col, 0, 1) * 255).astype(np.uint8)[mask][None, :, :], "RGB")
        q = q.quantize(colors=colours, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE).convert("RGB")
        col8 = (np.clip(col, 0, 1) * 255).astype(np.uint8)
        col8[mask] = np.asarray(q)[0]
        col = col8.astype(np.float32) / 255.0
    col = bleed(col * 255.0, mask) / 255.0
    out = np.dstack([np.clip(col, 0, 1) * 255, mask * 255.0]).astype(np.uint8)
    return Image.fromarray(out, "RGBA")


IMPORT = """[remap]

importer="texture"
type="CompressedTexture2D"

[params]

compress/mode=0
compress/high_quality=false
compress/lossy_quality=0.7
compress/hdr_compression=1
compress/normal_map=0
compress/channel_pack=0
mipmaps/generate=true
mipmaps/limit=-1
roughness/mode=0
roughness/src_normal=""
process/fix_alpha_border=true
process/premult_alpha=false
process/normal_map_invert_y=false
process/hdr_as_srgb=false
process/size_limit=0
detect_3d/compress_to=0
"""


def save_png(img, path):
    buf = io.BytesIO()
    img.save(buf, "PNG", optimize=True)   # no metadata: deterministic bytes
    path.write_bytes(buf.getvalue())
    imp = path.with_name(path.name + ".import")   # lossless with mipmaps (Godot fills in the rest on import)
    if not imp.exists():
        imp.write_text(IMPORT, encoding="utf-8")


def slot_name(material_name):
    return material_name.split("|")[-1].strip().lower().replace(" ", "_") if "|" in material_name else material_name.lower()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--packs", default="E:/AntiGrav/JustBadTEXTURES")
    args = ap.parse_args()
    packs = {}
    for name in sorted({p for p, _, _ in PALETTE.values()}):
        path = Path(args.packs) / f"{name}.zip"
        if not path.exists():
            sys.exit(f"missing pack {path}")
        packs[name] = zipfile.ZipFile(path)
    OUT.mkdir(parents=True, exist_ok=True)
    manifest = {"note": "Generated by tools/vegetation/import_vegetation.py (D32). Units metres, +Y up, origin at the base.",
                "species": []}
    total = 0
    for sid, (pack, stem, zones) in PALETTE.items():
        z = packs[pack]
        cat = {}
        catname = next(n for n in z.namelist() if n.endswith("catalog.csv"))
        import csv
        for r in csv.DictReader(io.TextIOWrapper(z.open(catname), "utf-8")):
            cat[r["file"]] = r
        sdir = OUT / sid
        sdir.mkdir(exist_ok=True)
        entry = {"id": sid, "pack": pack, "source": stem, "zones": zones, "forms": {}, "materials": []}
        textures = {}   # slot -> (hash, material json)
        for form in ("A", "B"):
            fe = {}
            for lod in (0, 1):
                member = f"{stem}_{form}_LOD{lod}.glb"
                data = z.read(member)
                j, binary = parse_glb(data)
                row = cat[member]
                entry.setdefault("common_name", row["common_name"])
                entry.setdefault("scientific_name", row["scientific_name"])
                fe["height_m"] = float(row["height_m"])
                fe[f"triangles_lod{lod}"] = int(row["triangles"])
                for prim in j["meshes"][0]["primitives"]:
                    mat = j["materials"][prim["material"]]
                    pbr = mat.get("pbrMetallicRoughness", {})
                    if "baseColorTexture" not in pbr:
                        continue
                    slot = slot_name(mat["name"])
                    raw = image_bytes(j, binary, pbr["baseColorTexture"]["index"])
                    h = hashlib.sha1(raw).hexdigest()
                    if slot in textures:
                        if textures[slot][0] != h:
                            print(f"  note: {sid} {member} {slot} texture differs from the first; keeping the first")
                        continue
                    img = Image.open(io.BytesIO(raw))
                    alpha = mat.get("alphaMode") == "MASK"
                    density = px_per_metre(j, binary, prim, img.size)
                    target = FOLIAGE_PX if alpha else BARK_PX
                    factor = max(1, int(round(density / target)))
                    save_png(img.convert("RGBA" if alpha else "RGB"), sdir / f"{sid}_{slot}.png")
                    px = pixelate(img, factor, 16 if alpha else 12, mat.get("alphaCutoff", 0.5) if alpha else 0.0)
                    if not alpha:
                        px = px.convert("RGB")
                    save_png(px, sdir / f"{sid}_{slot}_px.png")
                    textures[slot] = (h, mat)
                    entry["materials"].append({
                        "slot": slot, "alpha_mask": alpha, "alpha_cutoff": mat.get("alphaCutoff", 0.5) if alpha else None,
                        "double_sided": bool(mat.get("doubleSided", False)), "roughness": pbr.get("roughnessFactor", 1.0),
                        "texture": f"{sid}_{slot}.png", "texture_pixel": f"{sid}_{slot}_px.png",
                        "source_px_per_m": round(density, 1), "pixel_px_per_m": round(density / factor, 1),
                        "vertex_colors": any("COLOR_0" in p["attributes"] for p in j["meshes"][0]["primitives"]
                                             if j["materials"][p["material"]]["name"] == mat["name"]),
                    })
                glb = strip_glb(j, binary)
                (sdir / f"{sid}_{form}_lod{lod}.glb").write_bytes(glb)
                total += len(glb)
            entry["forms"][form] = fe
        manifest["species"].append(entry)
        print(f"{sid:22s} {entry['common_name']:26s} {fe['height_m']:6.1f} m  slots {', '.join(textures)}")
    (OUT / "vegetation.json").write_text(json.dumps(manifest, indent=1, ensure_ascii=False) + "\n", encoding="utf-8")
    size = sum(p.stat().st_size for p in OUT.rglob("*") if p.is_file() and p.suffix in (".glb", ".png", ".json"))
    print(f"{len(PALETTE)} species, geometry {total / 1e6:.1f} MB, all {size / 1e6:.1f} MB in {OUT}")


if __name__ == "__main__":
    main()
