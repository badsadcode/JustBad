// Terrain material, M1.5 textures (was procedural in M1.4). Eight surfaces blended by per-vertex splat weights
// (CUSTOM0 = sand, grass, jungle, rock; CUSTOM1 = laterite, ash, fields, seabed) from Core's TerrainSurface, so
// gameplay agrees with what you see. Each surface is a slice of two texture arrays (CC0 ambientCG photos packed by
// tools/textures/pack_terrain.py): colour + roughness, and normals. Every slice is tinted to the palette colour, so
// regions keep their identity whatever the photo. Anti-tiling: two scales per slice and macro variation. Rock is
// projected from the side on steep slopes (triplanar), so cliffs don't smear.
shader_type spatial;
render_mode cull_disabled, depth_draw_opaque;

global uniform vec3 world_origin;
global uniform float world_wetness;   // weather: 0 dry .. 1 soaked

uniform sampler2DArray albedo_rough : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2DArray normals : hint_normal, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D detail : repeat_enable, filter_linear_mipmap;
uniform vec3 tint[8];            // linear multiplier: palette colour / photo's average colour
uniform float tex_scale[8];      // metres per texture repeat
uniform float normal_strength[8];
uniform float blend_sharpness = 5.0;
// far horizon mesh only: no terrain inside this circle (local x/z), the detailed tiles are there (D21)
uniform vec2 hole_center = vec2(0.0);
uniform float hole_radius = -1.0;

varying vec4 w0;
varying vec4 w1;
varying vec3 world_pos;
varying vec3 world_normal;
varying vec2 local_xz;

void vertex() {
	w0 = CUSTOM0;
	w1 = CUSTOM1;
	vec3 lp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	local_xz = lp.xz;
	// far horizon mesh only: sink everything inside the hole 300 m underground. NOT a discard in the fragment
	// shader: any discard turns off early depth testing for every tile using this shader (cost ~40% fps, D21).
	if (hole_radius > 0.0 && distance(lp.xz, hole_center) < hole_radius) {
		VERTEX.y -= 300.0;
		lp.y -= 300.0;
	}
	world_pos = lp + world_origin;
	world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

// keep texture coordinates small: world positions reach 64 km, floats would lose texel precision
vec2 wrap(vec2 p) { return mod(p, 2048.0); }

vec4 sample_slice(vec2 p, int i) {
	vec4 a = texture(albedo_rough, vec3(wrap(p) / tex_scale[i], float(i)));
	vec4 b = texture(albedo_rough, vec3(wrap(p * 0.27 + vec2(13.7, 71.3)) / tex_scale[i], float(i)));
	return mix(a, b, 0.4);
}

void fragment() {
	vec2 p = world_pos.xz;
	vec3 wn = normalize(world_normal);
	float macro = texture(detail, wrap(p * 0.25 + vec2(17.0, -44.0)) / 197.0).r;

	float wt[8] = float[8](w0.r, w0.g, w0.b, w0.a, w1.r, w1.g, w1.b, w1.a);
	vec4 smp[8];
	float best = 0.0;
	for (int i = 0; i < 8; i++) {
		if (wt[i] < 0.01) { smp[i] = vec4(0.0); wt[i] = 0.0; continue; }
		if (i == 3) {
			// rock: triplanar so steep faces get texture, not smears
			vec3 bw = pow(abs(wn), vec3(4.0)); bw /= bw.x + bw.y + bw.z;
			vec4 tx = texture(albedo_rough, vec3(wrap(world_pos.zy) / tex_scale[i], 3.0));
			vec4 ty = sample_slice(p, i);
			vec4 tz = texture(albedo_rough, vec3(wrap(world_pos.xy) / tex_scale[i], 3.0));
			smp[i] = tx * bw.x + ty * bw.y + tz * bw.z;
		} else {
			smp[i] = sample_slice(p, i);
		}
		// height-based blend: brighter (higher) detail wins at borders
		float h = dot(smp[i].rgb, vec3(0.33));
		wt[i] = wt[i] * (0.4 + h);
		best = max(best, wt[i]);
	}
	float sum = 0.0;
	for (int i = 0; i < 8; i++) { wt[i] = pow(clamp(wt[i] / max(best, 1e-4), 0.0, 1.0), blend_sharpness); sum += wt[i]; }

	vec3 col = vec3(0.0);
	float rough = 0.0;
	vec3 nrm_ts = vec3(0.0);
	for (int i = 0; i < 8; i++) {
		if (wt[i] <= 0.0) continue;
		float w = wt[i] / max(sum, 1e-4);
		col += smp[i].rgb * tint[i] * w;
		rough += smp[i].a * w;
		vec3 n = texture(normals, vec3(wrap(p) / tex_scale[i], float(i))).xyz * 2.0 - 1.0;
		nrm_ts += vec3(n.xy * normal_strength[i], 0.0) * w;
	}
	col *= 0.85 + 0.3 * macro;

	// wet at the waterline, and everywhere after rain; puddles collect on flat ground (not on rock or sand)
	float puddle_mask = smoothstep(0.55, 0.75, texture(detail, wrap(p) / 23.0).r) * smoothstep(0.985, 0.998, wn.y)
		* (1.0 - wt[0] / max(sum, 1e-4)) * (1.0 - wt[3] / max(sum, 1e-4));
	float puddle = smoothstep(0.45, 0.9, world_wetness) * puddle_mask;
	float wet = max(1.0 - smoothstep(0.15, 0.9, world_pos.y), world_wetness * 0.8);
	wet = max(wet, puddle);
	col *= mix(1.0, 0.72, wet);
	// photo roughness is fine on a patch, but over whole hillsides at grazing angles it reads as wet plastic
	rough = mix(max(rough, 0.62), mix(0.3, 0.04, puddle), wet);
	col = mix(col, col * 0.35, puddle);

	// apply the blended normal map in world space (planar XZ mapping: u = +x, v = +z), back to view space
	vec3 n_world = normalize(wn + vec3(nrm_ts.x, 0.0, -nrm_ts.y) * (1.0 - puddle));   // puddles are mirror-flat
	NORMAL = normalize((VIEW_MATRIX * vec4(n_world, 0.0)).xyz);
	if (!FRONT_FACING) NORMAL = -NORMAL;

	ALBEDO = col;
	ROUGHNESS = clamp(rough, 0.05, 1.0);
	SPECULAR = 0.25;
}
