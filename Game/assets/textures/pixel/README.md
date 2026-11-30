# Batch 1 · Option A

Twelve original tropical island materials, released under CC0-1.0. Rock and plantation fields cover 8 × 8 metres. The other tiles cover 4 × 4 metres. All use 32 texels per metre. The contact sheets in terrain and ground show each albedo repeated twice in each direction.

Use the RGB albedo as sRGB. Use the RGB OpenGL normal and grayscale roughness and height as linear data. The manifest lists the final palette, image-generation prompt, raw opposite-edge differences (X, Y), mean normal and mean albedo brightness of both halves for every material.

With NumPy and Pillow 10.1 or later, run `python tools/textures/pixel_maps.py` to regenerate derived maps and contact sheets after editing an albedo. Add `--from-source` to replace albedos from the original generated PNGs in `_source`. The approved sand reference is preserved under `_source/approved_option_a`.
