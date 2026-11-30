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
uniform float amplitude_scale = 1.0;
// FFT sea (D27, Game/src/Water/OceanFft.cs): three cascades, per layer disp = (λDx, Dy, λDz, foam),
// deriv = (dDy/dx, dDy/dz, λdDx/dx, λdDz/dz); offsets = the world origin modulo each tile (world-anchored waves)
uniform bool fft_on = false;
uniform sampler2DArray fft_disp : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray fft_deriv : filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 fft_size = vec3(480.0, 59.0, 7.9);
uniform vec3 fft_offset_x;
uniform vec3 fft_offset_z;
const vec3 FFT_LONGEST = vec3(480.0, 12.0, 1.6);   // longest wave each cascade carries
uniform vec2 grid_spacing = vec2(0.029, 17.2);   // mesh vertex spacing ≈ x·(distance + y), from Ocean.cs   // weather, without rebuilding the waves (CPU: OceanWaves.AmplitudeScale)
global uniform float world_rain;
global uniform vec2 world_wind;       // m/s, the direction the wind blows towards
global uniform float look_water;      // F9: screen-space reflections + light through the crests (D26)

varying float v_depth;
varying float v_crest;
varying float v_jacobian;
varying vec3 v_pos;            // displaced position, engine-local world space
varying float v_fade_short;
varying vec2 v_rest;           // undisplaced x/z (FFT textures are looked up there)
varying vec3 v_amp;            // FFT cascade weights from the water depth

vec3 fft_uv(vec2 p, int c) {
	vec2 off = c == 0 ? vec2(fft_offset_x.x, fft_offset_z.x) : (c == 1 ? vec2(fft_offset_x.y, fft_offset_z.y) : vec2(fft_offset_x.z, fft_offset_z.z));
	float size = c == 0 ? fft_size.x : (c == 1 ? fft_size.y : fft_size.z);
	return vec3((p + off) / size + 0.5 / 256.0, float(c));
}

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
	vec2 rel = abs(p.xz - (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xz);
	float spacing = grid_spacing.x * (max(rel.x, rel.y) + grid_spacing.y);   // this mesh's vertex spacing here
	vec3 d = vec3(0.0);
	float jxx = 1.0, jzz = 1.0, jxz = 0.0;
	// FFT sea: big waves die toward the shore; each cascade fades once its longest waves are only a few vertices long
	vec3 amp = vec3(smoothstep(0.5, 14.0, depth), smoothstep(0.2, 3.0, depth), smoothstep(0.05, 1.0, depth));
	v_amp = amp;
	v_rest = p.xz;
	if (fft_on) {
		float min_l = 5.0 * spacing;
		vec3 g = amp * vec3(1.0, smoothstep(FFT_LONGEST.y * 1.2, FFT_LONGEST.y * 0.5, min_l), smoothstep(FFT_LONGEST.z * 1.2, FFT_LONGEST.z * 0.5, min_l));
		for (int c = 0; c < 3; c++) {
			if (g[c] <= 0.0) continue;
			float lod = log2(max(spacing * 256.0 / fft_size[c], 1.0));
			vec3 uv = fft_uv(p.xz, c);
			d += textureLod(fft_disp, uv, lod).xyz * g[c];
			vec4 dv = textureLod(fft_deriv, uv, lod) * g[c];
			jxx += dv.z; jzz += dv.w;
		}
	}
	for (int i = 0; i < (fft_on ? 0 : WAVES); i++) {
		vec4 g = wave_geom[i];
		float wavelength = 6.2831853 / g.z;
		float lod = smoothstep(2.5 * spacing, 5.0 * spacing, wavelength);   // don't put waves the mesh can't carry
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
	float fft_foam = 0.0;
	if (fft_on) {
		// slopes of the displaced surface from all three cascades (the texture unit picks the mip: no shimmer far away)
		vec4 dv = vec4(0.0);
		for (int c = 0; c < 3; c++) {
			vec3 uv = fft_uv(v_rest, c);
			dv += texture(fft_deriv, uv) * v_amp[c];
			fft_foam = max(fft_foam, texture(fft_disp, uv).w * v_amp[c] * (c == 2 ? 0.5 : 1.0));
		}
		n = vec3(-dv.x / max(1.0 + dv.z, 0.25), 1.0, -dv.y / max(1.0 + dv.w, 0.25));
	}
	for (int i = 0; i < (fft_on ? 0 : WAVES); i++) {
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
	vec2 ripple = (r1.xy + r2.xy) * ((fft_on ? 0.035 : 0.09) + 0.12 * world_rain) * mix(0.25, 1.0, v_fade_short);
	// a fine, fast layer near the camera: thousands of tiny facets that catch the sun = sparkle (D26)
	vec3 r3 = texture(ripples, wuv / 3.1 + vec2(ocean_time * 0.047, -ocean_time * 0.029)).xyz * 2.0 - 1.0;
	ripple += r3.xy * 0.08 * v_fade_short * look_water;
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

	// wave bodies: raised water is thinner to the light, so it reads turquoise; troughs stay deep navy (D26)
	float hs = max(significant_height * amplitude_scale, 0.2);
	float rise = clamp(v_crest / hs * 0.9 + 0.5, 0.0, 1.0);
	vec3 body_colour = vec3(0.03, 0.34, 0.36);
	float lit = smoothstep(0.0, 0.3, sun_dir_g.y) * (1.0 - 0.75 * cloud_shadow(v_pos));   // turquoise needs sunlight
	water = mix(water, body_colour * mix(0.35, 1.0, lit), rise * rise * 0.6 * look_water);
	water *= mix(1.0, mix(0.5, 1.0, lit), look_water);   // under a storm deck the sea goes slate, not lagoon

	// foam: on the beach line and where crests fold
	float fnoise = texture(foam_noise, wuv / 6.0 + vec2(ocean_time * 0.03, 0.0)).r;
	float shore = (1.0 - smoothstep(0.0, 1.2, thickness)) * smoothstep(0.0, 0.5, thickness + 0.2);
	shore += (1.0 - smoothstep(0.3, 2.5, depth)) * 0.6;
	float crest;
	if (look_water > 0.5) {
		// whitecaps (D26): thick white on the folding crests once the wind is up, thinning into streaks that
		// trail downwind; foam texture is stretched along the wind
		float wspeed = length(world_wind);
		vec2 wdir = wspeed > 0.1 ? world_wind / wspeed : vec2(1.0, 0.0);
		vec2 wf = vec2(dot(xz, wdir), dot(xz, vec2(-wdir.y, wdir.x)));
		float streak = texture(foam_noise, vec2(wf.x / 22.0 - ocean_time * 0.025, wf.y / 4.0)).r;
		float blob = texture(foam_noise, xz / 4.0 + ocean_time * vec2(0.011, 0.007)).r;
		if (fft_on) {
			// FFT foam field (D27): born solid where a crest folds, then thinning into broken lace as it fades
			float f = fft_foam;
			crest = smoothstep(0.18, 0.6, f * (0.45 + 0.7 * blob + 0.35 * streak)) * smoothstep(0.03, 0.2, f);
		} else {
		float cap = smoothstep(0.9, 0.45, v_jacobian) * smoothstep(0.1 * hs, 0.45 * hs, v_crest);
		float trail = smoothstep(1.05, 0.7, v_jacobian) * streak * 0.5;
		float windy = smoothstep(2.5, 10.0, wspeed);
		// the cap itself is a solid sheet with ragged edges; the trail is broken up by the streaks
		crest = windy * (cap * 1.8 * smoothstep(0.1, 0.45, blob * 0.5 + streak * 0.3 + cap * 0.7 - 0.1)
		               + trail * smoothstep(0.3, 0.65, blob * 0.5 + streak * 0.6));
		// lace: the small chop's own crests fold too: thin, broken foam lines, much lighter than a whitecap
		float lace = smoothstep(0.85, 0.55, v_jacobian) * (1.0 - smoothstep(0.0, 0.5, cap));
		crest += lace * windy * windy * 0.55 * smoothstep(0.35, 0.7, blob * 0.7 + streak * 0.4);
		}
	} else {
		crest = fft_on ? fft_foam : smoothstep(0.55, 0.15, v_jacobian) * smoothstep(0.0, 0.4 * significant_height, v_crest);
	}
	float foam = clamp(shore * smoothstep(0.35, 0.75, fnoise + 0.25 * shore) + crest, 0.0, 1.0);

	vec3 sss = sss_colour * clamp(v_crest / max(significant_height, 0.1), 0.0, 1.0) * 0.35;

	float shade = cloud_shadow(v_pos);

	// light through the waves: looking toward the sun, thin raised crests glow turquoise (D26)
	vec3 view_world = normalize((INV_VIEW_MATRIX * vec4(normalize(VERTEX), 0.0)).xyz);   // camera -> surface
	// light enters the back of a wave and leaves through its thin top: strongest when the sun is low ahead of you
	vec3 sun_flat = normalize(vec3(sun_dir_g.x, 0.0, sun_dir_g.z) + 1e-5);
	float toward_sun = pow(clamp(dot(normalize(vec3(view_world.x, 0.0, view_world.z) + 1e-5), sun_flat), 0.0, 1.0), 3.0);
	float thin = smoothstep(0.0, 0.8, v_crest / max(significant_height * 0.35, 0.05));
	float tilt = clamp(1.0 - n.y, 0.0, 1.0) * 6.0;                // faces of steep waves catch it
	vec3 crest_glow = vec3(0.10, 0.75, 0.62) * toward_sun * thin * clamp(tilt + 0.25, 0.0, 1.2)
		* smoothstep(0.0, 0.2, sun_dir_g.y) * (1.0 - smoothstep(0.6, 0.95, sun_dir_g.y)) * (1.0 - shade) * 1.4 * look_water;
	// and from any angle, sunlit wave tops scatter a little turquoise of their own
	crest_glow += body_colour * pow(rise, 3.0) * lit * 0.35 * look_water;

	// screen-space reflections of what's on screen (islands, coasts); the sky reflection comes from the
	// environment already, so only real geometry hits count, faded at the screen edges and by Fresnel (D26)
	vec3 ssr = vec3(0.0);
	float ssr_mask = 0.0;
	vec3 vdir = normalize(VERTEX);
	float fresnel = 0.02 + 0.98 * pow(1.0 - clamp(dot(-vdir, n_view), 0.0, 1.0), 5.0);
	if (look_water > 0.5 && FRONT_FACING) {
		vec3 r = reflect(vdir, n_view);
		vec3 pos = VERTEX + r * 0.5;
		float step_len = 3.0;
		for (int i = 0; i < 32; i++) {
			pos += r * step_len;
			step_len *= 1.25;                 // ~15 km of reach: far shores reflect too
			if (pos.z > -0.1) break;
			vec4 clip = PROJECTION_MATRIX * vec4(pos, 1.0);
			vec2 uv = clip.xy / clip.w * 0.5 + 0.5;
			if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0) break;
			float sd = texture(depth_texture, uv).r;
			vec4 sp = INV_PROJECTION_MATRIX * vec4(uv * 2.0 - 1.0, sd, 1.0);
			sp.xyz /= sp.w;
			if (sp.z > pos.z && sp.z - pos.z < step_len * 2.5 && sp.z > -60000.0) {
				vec2 edge = smoothstep(vec2(0.0), vec2(0.12), uv) * smoothstep(vec2(0.0), vec2(0.12), 1.0 - uv);
				ssr = texture(screen_texture, uv).rgb;
				ssr_mask = edge.x * edge.y;
				break;
			}
		}
	}

	if (FRONT_FACING) {
		ALBEDO = mix(water * (1.0 - transmit) + sss, vec3(0.92, 0.95, 0.95), foam);
		EMISSION = below * transmit * (1.0 - foam) * vec3(0.85, 0.97, 0.95);
		EMISSION = mix(EMISSION, ssr, fresnel * ssr_mask * (1.0 - foam) * 0.9) + crest_glow * (1.0 - foam);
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
