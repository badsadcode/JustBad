// Placeholder sea for M1.3 (the real ocean is M1.5): flat surface, colour by water depth read from the depth
// buffer, so reefs and beaches turn turquoise on their own, a foam line at the shore, and small wind ripples
// anchored to world coordinates (world_origin) so they don't jump when the origin moves.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, specular_schlick_ggx;

global uniform vec3 world_origin;
uniform sampler2D depth_texture : hint_depth_texture, filter_linear;
uniform vec3 shallow_colour : source_color = vec3(0.16, 0.78, 0.74);
uniform vec3 mid_colour : source_color = vec3(0.03, 0.42, 0.55);
uniform vec3 deep_colour : source_color = vec3(0.01, 0.10, 0.20);
uniform float clarity = 0.16;

varying vec3 world_pos;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz + world_origin;
}

float ripple(vec2 p, float t) {
	return sin(p.x * 0.11 + t * 1.3) * 0.5 + sin(p.y * 0.07 - t * 0.9) * 0.5
		+ sin((p.x + p.y) * 0.23 + t * 2.1) * 0.25 + sin((p.x - p.y) * 0.41 - t * 2.7) * 0.15;
}

void fragment() {
	float depth = texture(depth_texture, SCREEN_UV).r;
	vec4 behind = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth, 1.0);
	behind.xyz /= behind.w;
	float thickness = max(0.0, VERTEX.z - behind.z);              // metres of water along the view ray
	vec3 ray_world = (INV_VIEW_MATRIX * vec4(normalize(VERTEX), 0.0)).xyz;
	float column = thickness * clamp(abs(ray_world.y), 0.03, 1.0);   // ≈ vertical water depth

	float t1 = 1.0 - exp(-column * clarity);
	float t2 = 1.0 - exp(-column * clarity * 0.08);
	vec3 col = mix(shallow_colour, mid_colour, t1);
	col = mix(col, deep_colour, t2);

	float foam = 1.0 - smoothstep(0.05, 0.6, column);
	foam *= 0.65 + 0.35 * ripple(world_pos.xz * 3.0, TIME * 1.5);
	ALBEDO = mix(col, vec3(0.95), clamp(foam, 0.0, 1.0));
	ALPHA = clamp(mix(0.25, 1.0, smoothstep(0.0, 4.0, column)) + foam, 0.0, 1.0);

	float e = 0.6;
	vec2 p = world_pos.xz;
	float hx = ripple(p + vec2(e, 0.0), TIME) - ripple(p - vec2(e, 0.0), TIME);
	float hz = ripple(p + vec2(0.0, e), TIME) - ripple(p - vec2(0.0, e), TIME);
	vec3 n_world = normalize(vec3(-hx * 0.08, 1.0, -hz * 0.08));
	NORMAL = normalize((VIEW_MATRIX * vec4(n_world, 0.0)).xyz);
	ROUGHNESS = 0.06;
	SPECULAR = 0.6;
	METALLIC = 0.0;
}
