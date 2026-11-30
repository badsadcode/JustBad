You are making pixel-art PBR textures for JUST BAD, an open-world game in the repository badsadcode/JustBad.
Use your **image generation skill for the artwork**, and code (Python + Pillow + numpy) for everything technical.

1. Read `docs/art/PIXEL_TEXTURE_SPEC.md` completely first. It is the contract: 32 px per metre, exact sizes
   (128×128 or 256×256), seamless tiling, four maps per material on the same pixel grid (albedo, normal in OpenGL
   convention, roughness, height), 8–16 colours per material, no baked lighting, naming, folders, manifest.

2. Make **Batch 1 only**: the 12 materials in the "Batch 1" table (terrain_sand … ground_concrete), in that order,
   with each material's size and palette notes.

3. For each material, generate the **albedo artwork** with image generation. Ask for: a seamless, tileable,
   top-down (orthographic, straight down, no perspective) pixel-art texture of <the material, from the table>,
   flat even lighting with no shadows or highlights, no objects cut off at the edges, limited palette, tropical
   island setting, crisp pixel clusters, no text, no border. Generate larger than needed (e.g. 1024×1024), then:
   - downscale to the exact spec size with a box/area filter, then **quantise to ≤16 colours** (k-means or median
     cut), keeping the hue-shifted shading;
   - **make it seamless if it isn't**: wrap by half the size and repair the cross-shaped seam (regenerate or
     re-pixel those areas), never just blur;
   - remove isolated single pixels that contrast with all 8 neighbours (they shimmer in motion).
   Use the same 2–4 "shared" colours across neighbours (sand/grass/jungle, laterite/dirt road,
   asphalt/cracked asphalt) so they blend.

4. Derive the other maps **in code, from the final albedo grid**, so all four maps line up pixel for pixel:
   - **height**: per palette colour (bright stones/tufts high, cracks/gaps low), plus small cluster shading;
     brighter = higher;
   - **normal**: from the height map (Sobel, wrap-around at the edges so it stays seamless), OpenGL convention
     (green = up), moderate strength, flat = (128, 128, 255);
   - **roughness**: per palette colour as described in the spec (ground mostly 170–240; stones, wet or metal bits lower).
   Put this in `tools/textures/pixel_maps.py` so it can be re-run on edited albedos.

5. Output exactly where the spec says: `Game/assets/textures/pixel/<set>/<set>_<name>_<map>.png`, one contact sheet
   per set (each albedo tiled 2×2 with its id underneath), `Game/assets/textures/pixel/manifest.json` (generator =
   "image generation + tools/textures/pixel_maps.py", plus the image prompt you used for each material), and keep
   the raw generated images in `Game/assets/textures/pixel/_source/` so we can redo the downscale later.

6. Self-check before you finish, and include the results in your summary:
   - every file exists, exact size, right mode (RGB for albedo/normal, L for roughness/height), no alpha;
   - seamless: max difference between opposite edges after wrapping, per map;
   - ≤16 distinct albedo colours per material;
   - normal maps average close to (128, 128, 255);
   - no painted lighting: top half and bottom half of each albedo have similar average brightness.

7. Rules: original artwork only (do not imitate textures from existing games), CC0. Touch nothing outside
   `tools/textures/pixel_maps.py`, `Game/assets/textures/pixel/` and a short `README.md` in that folder.
   Do not modify engine code, shaders or other docs. Work on a new branch `textures/pixel-batch-1-imagegen` and open
   a pull request with the contact sheets embedded in the description.
