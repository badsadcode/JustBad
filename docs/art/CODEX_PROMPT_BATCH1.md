You are making pixel-art PBR textures for JUST BAD, an open-world game in the repository badsadcode/JustBad.

1. Read `docs/art/PIXEL_TEXTURE_SPEC.md` completely first. It is the contract: texel density (32 px per metre),
   exact sizes, seamless tiling, the four maps per material (albedo, normal in OpenGL convention, roughness,
   height) on the same pixel grid, palettes, naming, folders and the manifest format.

2. Make **Batch 1 only**: the 12 materials in the "Batch 1" table (terrain_sand … ground_concrete), with every
   size, palette note and order exactly as listed.

3. Make them with a **deterministic Python script** at `tools/textures/gen_pixel_textures.py` (Pillow + numpy only,
   a fixed seed per material, `python tools/textures/gen_pixel_textures.py` regenerates everything). Tileability must
   come from the method (wrap-around noise, periodic shapes), not from blurring seams.

4. Output exactly where the spec says: `Game/assets/textures/pixel/<set>/…`, one contact sheet per set
   (each material's albedo tiled 2×2 with its id written underneath), and `Game/assets/textures/pixel/manifest.json`.

5. Self-check before you finish, and include the results in your summary:
   - every file exists, right size, right mode (RGB or L as the spec says), no alpha unless stated;
   - each map is seamless: compare the left/right and top/bottom edge pixels after wrapping, report the max difference;
   - normal maps: average colour close to (128, 128, 255), green channel = up;
   - no material uses more than 16 distinct albedo colours;
   - neighbours share colours: sand/grass/jungle, laterite/dirt road, asphalt/cracked asphalt.

6. Rules: original work only (do not imitate textures from existing games), CC0. Touch nothing outside
   `tools/textures/gen_pixel_textures.py`, `Game/assets/textures/pixel/` and a short `README.md` in that folder.
   Do not modify any engine code, shaders or other docs. Work on a new branch `textures/pixel-batch-1` and open a
   pull request with the contact sheets embedded in the description.
