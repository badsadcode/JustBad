// Tree hand-overs by distance (D34, Baltic Drive's TreeFade from Thornwake): the detailed and the lighter model of a
// 3D tree, 3D trees and their impostors, and shrubs and nothing, cross-fade on circles around the camera with one shared
// screen-space dither, so each pixel of a band shows either the nearer or the farther kind — never both, never
// neither: no square rings, no popping. Distances from the main camera (tree_camera, set every frame by
// VegetationField) in every pass, so shadow passes fade exactly like the picture.
// tree_ranges: x = 3D → impostors (m), y = impostors end (m), z = half-width of those bands (m), w = 1 while the field
//              draws (0 in the Vegetation Lab: nothing fades there);
// tree_lod:    x = detailed → lighter model (m), y = half-width of that band (m), z = where shrubs end (m).
// Per instance (MultiMesh custom data, INSTANCE_CUSTOM): x = role (1 detailed model, 2 lighter model in a near cell,
// 0 no model hand-over), y = 1 for shrubs and ground plants.
global uniform vec4 tree_ranges;
global uniform vec4 tree_camera;
global uniform vec4 tree_lod;
// which 128 m cells around the camera have their 3D trees in (D36; VegetationField): 1 = built. tree_ready_frame:
// world x/z of the map's corner, the cell size, w = 1 while in use. The impostors only step aside in built cells.
global uniform sampler2D tree_ready : filter_nearest, repeat_disable;
global uniform vec4 tree_ready_frame;
global uniform vec3 world_origin;
bool tree_cell_ready(vec3 local_pos) {
	if (tree_ready_frame.w < 0.5) return true;
	vec2 c = floor(((local_pos.xz + world_origin.xz) - tree_ready_frame.xy) / tree_ready_frame.z);
	if (c.x < 0.0 || c.y < 0.0 || c.x >= 16.0 || c.y >= 16.0) return true;
	return texelFetch(tree_ready, ivec2(c), 0).r > 0.5;
}

float tree_bayer(vec2 frag) {
	ivec2 p = ivec2(mod(frag, 4.0));
	const float m[16] = float[16](0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0);
	return (m[p.x + p.y * 4] + 0.5) / 16.0;
}
float tree_band(float dist, float r, float half_width) { return clamp((dist - (r - half_width)) / max(2.0 * half_width, 1e-3), 0.0, 1.0); }
float tree_distance(vec3 world) { return length(world.xz - tree_camera.xz); }
// the nearer kind leaves the band's pixels as the farther kind takes them
bool tree_fade_out(vec3 world, vec2 frag, float r) { return tree_ranges.w > 0.5 && tree_bayer(frag) < tree_band(tree_distance(world), r, tree_ranges.z); }
bool tree_fade_in(vec3 world, vec2 frag, float r) { return tree_ranges.w > 0.5 && tree_bayer(frag) >= tree_band(tree_distance(world), r, tree_ranges.z); }
// detailed ↔ lighter model, measured in 3D (as Godot measures the visibility ranges that switch the batches)
bool tree_lod_out(float role, vec3 world, vec2 frag) {
	if (tree_ranges.w < 0.5 || role < 0.5 || tree_lod.y <= 0.0) return false;
	float t = clamp((length(world - tree_camera.xyz) - (tree_lod.x - tree_lod.y)) / (2.0 * tree_lod.y), 0.0, 1.0);
	return role < 1.5 ? tree_bayer(frag) < t : tree_bayer(frag) >= t;
}
