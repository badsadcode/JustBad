// The ocean, M1.5. Evaluates the SAME Gerstner sum as Core/Water/OceanWaves (wave numbers handed over by
// Game/src/Water/Ocean.cs every frame), so what floats on the CPU sits on the wave you see.
//  * phases arrive pre-reduced mod 2π in double precision, origin included: no jitter far from the origin or late
//    in the day; the shader only adds k·(dir·local)
//  * waves shrink in shallow water (depth field baked from the terrain around the camera), break into foam on
//    beaches; crest foam where the surface folds (Gerstner Jacobian)
//  * per-pixel analytic normals (no faceting far away) + scrolling ripple normals, faded by pixel footprint
//  * colour: refraction of what's below, absorbed by water thickness; sky reflection and sun glint come from
//    Godot's lighting (low roughness), subsurface tint on crests
shader_type spatial;
render_mode blend_mix, depth_draw_always, cull_disabled, specular_schlick_ggx;

#include "res://shaders/include/clouds.gdshaderinc"

const int WAVES = 32;
uniform vec4 wave_geom[32];     // dir.x, dir.z, k, amplitude
uniform float wave_q[32];
uniform float wave_phase[32];

uniform sampler2D depth_field : filter_linear, repeat_disable;
uniform vec2 field_origin;      // local x/z of the field's corner
uniform float field_size = 4096.0;

uniform sampler2D depth_texture : hint_depth_texture, filter_linear;
uniform sampler2D screen_texture : hint_screen_texture, filter_linear_mipmap;
uniform sampler2D ripples : hint_normal, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D foam_noise : repeat_enable, filter_linear_mipmap;

uniform vec3 shallow_colour : source_color = vec3(0.10, 0.62, 0.62);
uniform vec3 deep_colour : source_color = vec3(0.012, 0.075, 0.13);
uniform vec3 sss_colour : source_color = vec3(0.05, 0.45, 0.40);
uniform float absorption = 0.11;
uniform float significant_height = 1.0;
uniform float ocean_time = 0.0;
uniform float amplitude_scale = 1.0;   // weather, without rebuilding the waves (CPU: OceanWaves.AmplitudeScale)
global uniform float world_rain;

varying float v_depth;
varying float v_crest;
varying float v_jacobian;
varying vec3 v_pos;            // displaced position, engine-local world space
varying float v_fade_short;

float water_depth(vec2 xz) {
	vec2 uv = (xz - field_origin) / field_size;
	if (uv.x < 0.0 || uv.y < 0.0 || uv.x > 1.0 || uv.y > 1.0) return 1000.0;
	return max(texture(depth_field, uv).r, 0.0);
}

float shallow_factor(float k, float depth) { return depth >= 200.0 ? 1.0 : sqrt(tanh(k * max(depth, 0.05))); }

void vertex() {
	vec3 p = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float depth = water_depth(p.xz);
	float dist = length(p.xz - CAMERA_POSITION_WORLD.xz);
	float spacing = 1.0 + dist * 0.012;          // roughly this mesh's vertex spacing at that distance
	vec3 d = vec3(0.0);
	float jxx = 1.0, jzz = 1.0, jxz = 0.0;
	for (int i = 0; i < WAVES; i++) {
		vec4 g = wave_geom[i];
		float wavelength = 6.2831853 / g.z;
		float lod = smoothstep(3.0 * spacing, 6.0 * spacing, wavelength);   // don't put waves the mesh can't carry
		float a = g.w * amplitude_scale * shallow_factor(g.z, depth) * lod;
		float ph = g.z * dot(g.xy, p.xz) + wave_phase[i];
		float c = cos(ph), s = sin(ph);
		float qa = wave_q[i] * a;
		d.x += qa * g.x * c;
		d.z += qa * g.y * c;
		d.y += a * s;
		float qka = qa * g.z;
		jxx -= qka * g.x * g.x * s;
		jzz -= qka * g.y * g.y * s;
		jxz -= qka * g.x * g.y * s;
	}
	VERTEX += d;
	v_depth = depth;
	v_crest = d.y;
	v_jacobian = jxx * jzz - jxz * jxz;
	v_pos = p + d;
	v_fade_short = 1.0 - smoothstep(150.0, 900.0, dist);
}

void fragment() {
	vec2 xz = v_pos.xz;
	float depth = v_depth;
	float footprint = length(fwidth(xz)) + 0.001;

	// analytic Gerstner normal at this pixel; waves shorter than ~3 pixels are dropped (they'd only shimmer)
	vec3 n = vec3(0.0, 1.0, 0.0);
	for (int i = 0; i < WAVES; i++) {
		vec4 g = wave_geom[i];
		float wavelength = 6.2831853 / g.z;
		float lod = smoothstep(2.5 * footprint, 6.0 * footprint, wavelength);
		float a = g.w * amplitude_scale * shallow_factor(g.z, depth) * lod;
		float ph = g.z * dot(g.xy, xz) + wave_phase[i];
		float ka = g.z * a, c = cos(ph), s = sin(ph);
		n.x -= g.x * ka * c;
		n.z -= g.y * ka * c;
		n.y -= wave_q[i] * ka * s;
	}
	n = normalize(n);

	// fine ripples on top, wind-blown, anchored to world coordinates (mod keeps uv small)
	vec2 wuv = mod(xz + vec2(1000.0), 4096.0);
	vec3 r1 = texture(ripples, wuv / 9.0 + vec2(ocean_time * 0.021, ocean_time * 0.013)).xyz * 2.0 - 1.0;
	vec3 r2 = texture(ripples, wuv / 23.0 - vec2(ocean_time * 0.011, -ocean_time * 0.017)).xyz * 2.0 - 1.0;
	vec2 ripple = (r1.xy + r2.xy) * (0.09 + 0.12 * world_rain) * mix(0.25, 1.0, v_fade_short);
	n = normalize(n + vec3(ripple.x, 0.0, ripple.y));

	vec3 n_view = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
	if (!FRONT_FACING) n_view = -n_view;

	// what's behind the surface: refracted screen, absorbed by the water it travels through
	vec2 refr_uv = SCREEN_UV + n_view.xz * 0.035 * clamp(1.0 / (1.0 + length(VERTEX) * 0.01), 0.15, 1.0);
	float scene_depth = texture(depth_texture, refr_uv).r;
	vec4 behind = INV_PROJECTION_MATRIX * vec4(refr_uv * 2.0 - 1.0, scene_depth, 1.0);
	behind.xyz /= behind.w;
	if (behind.z > VERTEX.z) {          // refraction picked something in front of the water: don't
		refr_uv = SCREEN_UV;
		scene_depth = texture(depth_texture, refr_uv).r;
		behind = INV_PROJECTION_MATRIX * vec4(refr_uv * 2.0 - 1.0, scene_depth, 1.0);
		behind.xyz /= behind.w;
	}
	float thickness = max(VERTEX.z - behind.z, 0.0);
	vec3 below = texture(screen_texture, refr_uv).rgb;
	float transmit = exp(-thickness * absorption);
	vec3 water = mix(deep_colour, shallow_colour, exp(-thickness * absorption * 0.15) * 0.6);

	// foam: on the beach line and where crests fold
	float fnoise = texture(foam_noise, wuv / 6.0 + vec2(ocean_time * 0.03, 0.0)).r;
	float shore = (1.0 - smoothstep(0.0, 1.2, thickness)) * smoothstep(0.0, 0.5, thickness + 0.2);
	shore += (1.0 - smoothstep(0.3, 2.5, depth)) * 0.6;
	float crest = smoothstep(0.55, 0.15, v_jacobian) * smoothstep(0.0, 0.4 * significant_height, v_crest);
	float foam = clamp((shore + crest) * smoothstep(0.35, 0.75, fnoise + 0.25 * (shore + crest)), 0.0, 1.0);

	vec3 sss = sss_colour * clamp(v_crest / max(significant_height, 0.1), 0.0, 1.0) * 0.35;

	float shade = cloud_shadow(v_pos);
	if (FRONT_FACING) {
		ALBEDO = mix(water * (1.0 - transmit) + sss, vec3(0.92, 0.95, 0.95), foam);
		EMISSION = below * transmit * (1.0 - foam) * vec3(0.85, 0.97, 0.95);
		ROUGHNESS = mix(0.03, 0.75, foam);
		SPECULAR = 0.5 * (1.0 - 0.6 * shade);   // dimmer sun glint under a cloud
		ALBEDO *= 1.0 - 0.2 * shade;
	} else {
		// seen from below: the surface glows with the sky, total internal reflection outside Snell's window
		float window = smoothstep(0.55, 0.75, abs(dot(n_view, normalize(-VERTEX))));
		ALBEDO = vec3(0.0);
		EMISSION = mix(water * 0.6, below * 0.9 + vec3(0.05, 0.12, 0.12), window);
		ROUGHNESS = 0.2;
		SPECULAR = 0.0;
	}
	NORMAL = n_view;
	ALPHA = 1.0;
}
