// JUST BAD sky, M1.6. Cheap analytic atmosphere (zenith/horizon gradient that follows the sun, sunset glow and
// halo), sun and moon discs (moon lit by its phase), twinkling stars at night, and clouds whose cover and darkness come
// from the weather. Everything is driven from Game/src/Sky/Atmosphere.cs.
//
// Clouds (D30): the volumetric clouds ported from Baltic Drive / Thornwake (include/cloud_volume.gdshaderinc), marched
// in the half-resolution pass and composited here; clouds_near.gdshader draws the same volume in front of the scene.
// Low/Medium presets and the reflection cubemap get a flat deck read from the same cloud map.
shader_type sky;
render_mode use_half_res_pass, use_quarter_res_pass;
// Godot fogs the half-resolution pass as well as the full one, so clouds drawn there would be veiled twice (and once in
// front of the islands, by clouds_near: a seam). Both fogs are affine per pixel, x·A + B: the half-resolution pass
// writes the clouds × FOG_UNDO_K (B becomes negligible), the quarter-resolution pass writes FOG_UNDO_K alone (its fogged
// value ≈ K·A), and the full pass divides: the clouds unfogged, then fogged once with the rest of the sky (Baltic Drive).
#define FOG_UNDO_K 2048.0

#include "res://shaders/include/cloud_volume.gdshaderinc"

uniform float cloud_cover = 0.3;
uniform float cloud_dark = 0.1;
uniform float flash = 0.0;               // lightning

float hash(vec3 p) { return fract(sin(dot(p, vec3(12.9898, 78.233, 37.719))) * 43758.5453); }

void sky() {
	// NB: Godot forbids `return` in sky(), hence the if/else around the whole body
	if (AT_HALF_RES_PASS) {
		// only the volumetric clouds (premultiplied colour + opacity), composited in the full pass
		COLOR = vec3(0.0); ALPHA = 0.0;
		if (volumetric && !AT_CUBEMAP_PASS && clouds_one_pass_k() < 0.999) {
			float day = clamp(sun_dir.y * 4.0 + 0.35, 0.08, 1.0);
			vec4 v = volumetric_v2(EYEDIR, 1e9, cloud_jitter(FRAGCOORD.xy), 150, cloud_sun(), day, cloud_state.z, cloud_state.w);
			COLOR = v.rgb * FOG_UNDO_K; ALPHA = v.a;
		}
	} else if (AT_QUARTER_RES_PASS) {
		// the fog's own transmittance, measured (see FOG_UNDO_K)
		COLOR = vec3(AT_CUBEMAP_PASS ? 0.0 : FOG_UNDO_K); ALPHA = 1.0;
	} else {
	vec3 d = EYEDIR;
	vec3 col = sky_gradient(d);

	// sun: halo, glow, disc (HDR values: the bloom and exposure make them shine)
	float cs = dot(d, sun_dir);
	vec3 sun_col = sun_tint();
	col += sun_col * pow(max(cs, 0.0), 8.0) * 0.25 * (0.4 + sunset) * daylight;
	col += sun_col * pow(max(cs, 0.0), 300.0) * 0.8 * daylight;
	float disc = smoothstep(0.99962, 0.99978, cs);
	vec3 sun_disc = sun_col * disc * 40.0 * smoothstep(-0.02, 0.02, sun_dir.y);

	// moon: disc shaded by phase, a faint glow
	float cm = dot(d, moon_dir);
	float moon_disc = smoothstep(0.99955, 0.99972, cm);
	col += vec3(0.75, 0.80, 0.90) * moon_disc * (0.15 + 2.5 * moon_light) * (1.0 - daylight * 0.85) * smoothstep(-0.02, 0.02, moon_dir.y);
	col += vec3(0.25, 0.30, 0.40) * pow(max(cm, 0.0), 60.0) * 0.08 * moon_light * (1.0 - daylight);

	// stars
	if (d.y > 0.0 && daylight < 0.6) {
		vec3 cell = floor(d * 380.0);
		float star = step(0.9965, hash(cell));
		float twinkle = 0.6 + 0.4 * sin(TIME * (1.0 + 4.0 * hash(cell + 1.0)) + hash(cell + 2.0) * 6.28);
		col += vec3(0.9, 0.92, 1.0) * star * twinkle * (1.0 - daylight / 0.6) * smoothstep(0.0, 0.15, d.y) * 1.5 * (1.0 - cloud_cover);
	}
	// under a full deck the whole sky dims
	col *= mix(1.0, 0.55, cloud_cover * cloud_dark);
	if (d.y < 0.0) col = mix(col, sky_gradient(vec3(d.x, 0.0, d.z)) * 0.5, smoothstep(0.0, -0.2, d.y));

	if (volumetric && !AT_CUBEMAP_PASS) {
		// the volume from the half-resolution pass, unfogged (FOG_UNDO_K); below the horizon clouds_near draws them
		vec4 v = HALF_RES_COLOR;
		v.rgb /= max(QUARTER_RES_COLOR.rgb, vec3(1.0));
		if (d.y < 0.0) v = vec4(0.0);
		v *= 1.0 - clouds_one_pass_k();   // in the layer clouds_near draws them, faded in over height
		col = col * (1.0 - v.a) + v.rgb;
		sun_disc *= 1.0 - v.a;
	} else if (d.y > 0.003) {
		// the flat deck (lower presets, reflections): the same cloud map, on a plane in the middle of the layer
		float t = (VBOTTOM + 500.0) / d.y;
		if (t > 0.0) {
			vec2 xz = cloud_state.xy + d.xz * t;
			float c = cloud_density(xz, cloud_state.z);
			float toward = cloud_density(xz + normalize(sun_dir.xz + vec2(1e-4)) * 260.0, cloud_state.z);
			c *= smoothstep(0.003, 0.08, d.y);                                // thin out at the horizon
			vec3 lit = mix(vec3(1.0), sun_col, sunset * 0.8) * (0.25 + 0.85 * daylight);
			vec3 shade = mix(vec3(0.62, 0.66, 0.74), vec3(0.18, 0.19, 0.22), cloud_dark) * (0.08 + 0.92 * daylight);
			vec3 cloud = mix(lit, shade, clamp(toward * (0.5 + cloud_dark), 0.0, 1.0));
			cloud += sun_col * pow(max(cs, 0.0), 12.0) * (1.0 - toward) * 0.8 * daylight;   // silver lining
			cloud += vec3(0.04, 0.05, 0.08) * moon_light * (1.0 - daylight);              // moonlit at night
			col = mix(col, cloud, c);
			sun_disc *= 1.0 - c;
		}
	}
	col += sun_disc;
	col += vec3(0.7, 0.75, 1.0) * flash * 3.0;
	COLOR = col;
	}
}
