// Ground cover near the camera (D37, World/GroundCover.cs; Baltic Drive's Grass.gdshader from Thornwake): grass clumps
// in four kinds (lush, lawn, dune, dry) and ferns. Both faces lit, light through the blades against the sun, a breeze
// leaning the tips with gust waves sweeping across the ground (world_wind), and the far part of the range thinned out
// clump by clump so the edge never shows. Colours start from the terrain's own averages (GroundCover sets them), so
// blades and ground agree. COLOR.r = how far along the blade/frond (0 root … 1 tip), COLOR.g = 1 on ferns.
// INSTANCE_CUSTOM: x kind (0 lush, 1 lawn, 2 dune, 3 dry, 4 fern), y random, z dryness.
shader_type spatial;
render_mode cull_disabled, specular_disabled;

#include "res://shaders/include/clouds.gdshaderinc"

global uniform vec2 world_wind;
global uniform vec3 world_origin;
uniform float range = 60.0;
uniform vec3 lush : source_color = vec3(0.42, 0.60, 0.20);
uniform vec3 lawn : source_color = vec3(0.46, 0.64, 0.24);
uniform vec3 dune : source_color = vec3(0.62, 0.62, 0.38);
uniform vec3 dry : source_color = vec3(0.70, 0.60, 0.32);
uniform vec3 fern : source_color = vec3(0.36, 0.56, 0.20);

varying float along;
varying vec3 tint;
varying vec3 wpos;

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec2 fixed_xz = origin.xz + world_origin.xz;   // stays with the ground when the origin moves
	along = COLOR.r;
	bool is_fern = COLOR.g > 0.5;
	// thinning out toward the edge of the range: each clump shrinks away at its own distance
	float d = distance(origin, CAMERA_POSITION_WORLD);
	float cut = mix(0.62, 1.0, INSTANCE_CUSTOM.y) * range;
	VERTEX *= 1.0 - smoothstep(cut - 6.0, cut, d);
	// wind: lean downwind with travelling gust waves, and a slow sway of each clump
	float speed = length(world_wind);
	vec2 wd = speed > 0.05 ? world_wind / speed : vec2(1.0, 0.0);
	float s = clamp(speed / 8.0, 0.0, 2.5);
	float phase = fract(fixed_xz.x * 0.21 + fixed_xz.y * 0.17) * 6.2831;
	float wave = sin(dot(fixed_xz, wd) * 0.15 - TIME * (1.5 + s)) * 0.5 + 0.5;
	float lean = (0.04 + 0.12 * s) * (0.4 + 0.6 * wave) * (is_fern ? 0.35 : 1.0);
	vec3 bend = vec3(wd.x * lean + sin(TIME * 1.3 + phase) * 0.03 * (0.4 + s), 0.0,
	                 wd.y * lean + sin(TIME * 1.1 + phase * 1.3) * 0.025 * (0.4 + s));
	VERTEX += inverse(mat3(MODEL_MATRIX)) * bend * along * along * 0.45;
	// colour: dark at the root, lighter and a little yellower at the tip; drier clumps paler
	int kind = int(INSTANCE_CUSTOM.x + 0.5);
	vec3 base = kind == 0 ? lush : kind == 1 ? lawn : kind == 2 ? dune : kind == 3 ? dry : fern;
	base *= mix(0.85, 1.12, INSTANCE_CUSTOM.y);
	vec3 tip = base * vec3(1.3, 1.25, 1.05);
	tint = mix(base * 0.55, tip, along);
	if (!is_fern) tint = mix(tint, dry * mix(0.6, 1.0, along), INSTANCE_CUSTOM.z * 0.4);
	// blades take the ground's light (mostly up), so they don't turn dark when seen edge-on
	NORMAL = normalize(mix(NORMAL, vec3(0.0, 1.0, 0.0), 0.65));
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec3 c = tint * mix(0.92, 1.08, fract(sin(dot(floor(wpos.xz * 4.0), vec2(12.9898, 78.233))) * 43758.5453));
	c *= 1.0 - 0.42 * cloud_shadow(wpos);
	ALBEDO = c;
	ROUGHNESS = 1.0;
	if (!FRONT_FACING) NORMAL = -NORMAL;
	BACKLIGHT = c * vec3(0.9, 1.08, 0.55) * 0.6 * along;   // light through the blades
}
