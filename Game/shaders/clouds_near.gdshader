// The cloud volume in front of the scene (D30; Baltic Drive's CloudsNear, "cloud renderer v2"). The sky can only draw
// clouds behind everything, so a cloud could never hang in front of an island, wrap a summit or swallow a plane; this
// full-screen pass (a quad on the camera, Atmosphere.cs) marches the same volume (include/cloud_volume.gdshaderinc)
// from the camera to the scene's depth, over geometry only — sky pixels keep the sky's own half-resolution march,
// except below the horizon (looking down on clouds) and while the camera is in the layer (one pass, no seam).
// Rays that never reach the cloud layer (most of them, under a high deck) cost one slab test.
// Godot's volumetric fog veils the sky, its clouds included; these clouds take the same veil: the fragment sits just
// past the fog's length (fog_depth), where the sky reads it, and leaves unpremultiplied with PREMUL_ALPHA_FACTOR =
// opacity, so colour × transmittance + in-scatter comes out as cloud × T + in-scatter × opacity, as over the sky.
shader_type spatial;
render_mode unshaded, blend_premul_alpha, depth_test_disabled, depth_draw_never, cull_disabled, shadows_disabled, skip_vertex_transform;

#include "res://shaders/include/cloud_volume.gdshaderinc"

uniform float fog_depth = 200.0;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
uniform int max_steps = 128;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
	// the view-space point fog_depth metres deep along this corner's ray (fog reads the fragment's position)
	vec4 near = INV_PROJECTION_MATRIX * vec4(VERTEX.xy, 1.0, 1.0);
	vec3 v = near.xyz / near.w;
	VERTEX = v * (fog_depth / max(-v.z, 1e-4));
}

void fragment() {
	float depth = textureLod(depth_tex, SCREEN_UV, 0.0).r;
	bool sky = depth <= 0.0;   // reversed depth: only the cleared depth is sky
	vec4 near = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, 1.0, 1.0);
	vec3 dir = normalize((INV_VIEW_MATRIX * vec4(normalize(near.xyz / near.w), 0.0)).xyz);
	// below the horizon this pass draws the clouds of sky pixels too (the sky leaves them): the sea writes no depth, so
	// beyond the farthest seabed the far sea reads as sky
	bool below = dir.y < 0.0;
	float one_k = sky && !below ? clouds_one_pass_k() : 1.0;
	if (!volumetric || (sky && !below && one_k <= 0.001)) discard;   // sky pixels: the sky draws them
	float scene = 1e9;
	if (!sky) {
		vec4 view = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
		scene = length(view.xyz / view.w);
	}
	float day = clamp(sun_dir.y * 4.0 + 0.35, 0.08, 1.0);
	vec4 v = volumetric_v2(dir, scene, cloud_jitter(FRAGCOORD.xy), sky ? 150 : max_steps, cloud_sun(), day, cloud_state.z, cloud_state.w);
	if (v.a < 0.002) discard;
	v *= one_k;   // premultiplied: the sky pass keeps 1 − k of its own clouds underneath
	ALBEDO = v.rgb / max(v.a, 1e-4);
	ALPHA = v.a;
	PREMUL_ALPHA_FACTOR = v.a;
}
