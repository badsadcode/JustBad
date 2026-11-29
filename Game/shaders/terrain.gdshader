// Terrain material, M1.4. Eight surfaces blended by per-vertex splat weights (CUSTOM0 = sand, grass, jungle,
// rock; CUSTOM1 = laterite, ash, fields, seabed), computed in Core by TerrainSurface so gameplay agrees with
// what you see. No texture assets yet: every surface is a colour plus procedural detail from one seamless noise
// texture sampled at several world-anchored scales, with bump from the noise, height-based blend sharpening,
// macro variation that kills tiling, and wet darkening at the waterline. Real PBR textures can replace the
// per-surface detail later without touching the blend.
shader_type spatial;
render_mode cull_disabled, depth_draw_opaque;

global uniform vec3 world_origin;

uniform sampler2D detail : repeat_enable, filter_linear_mipmap_anisotropic;
uniform vec3 albedo[8];
uniform float roughness[8];
uniform float detail_strength[8];
uniform float bump_strength[8];
uniform float blend_sharpness = 6.0;

varying vec4 w0;
varying vec4 w1;
varying vec3 world_pos;

void vertex() {
	w0 = CUSTOM0;
	w1 = CUSTOM1;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz + world_origin;
}

// keep texture coordinates small: world positions reach 64 km, floats would lose texel precision
vec2 wrap(vec2 p, float period) { return mod(p, period); }

float n_at(vec2 p, float scale) { return texture(detail, wrap(p, 4096.0) / scale).r; }

void fragment() {
	vec2 p = world_pos.xz;
	float fine = n_at(p, 3.1);
	float mid = n_at(p + vec2(91.0, 37.0), 17.0);
	float coarse = n_at(p + vec2(-301.0, 173.0), 83.0);
	float macro = n_at(p * 0.25 + vec2(17.0, -44.0), 197.0);   // ~800 m blotches

	// height-based blend: each surface gets a "height" from noise; higher detail wins at the borders
	float wt[8] = float[8](w0.r, w0.g, w0.b, w0.a, w1.r, w1.g, w1.b, w1.a);
	float hgt[8] = float[8](fine, mid, coarse, fine * 0.6 + mid * 0.4, mid, fine, coarse, fine);
	float best = 0.0;
	for (int i = 0; i < 8; i++) { wt[i] = wt[i] * (0.35 + hgt[i]); best = max(best, wt[i]); }
	float sum = 0.0;
	for (int i = 0; i < 8; i++) { wt[i] = pow(clamp(wt[i] / max(best, 1e-4), 0.0, 1.0), blend_sharpness); sum += wt[i]; }

	vec3 col = vec3(0.0);
	float rough = 0.0;
	float bump = 0.0;
	for (int i = 0; i < 8; i++) {
		float w = wt[i] / max(sum, 1e-4);
		float d = mix(fine, mid, 0.5) * 0.6 + coarse * 0.4;
		vec3 c = albedo[i] * (1.0 + (d - 0.5) * detail_strength[i]);
		col += c * w;
		rough += roughness[i] * w;
		bump += bump_strength[i] * w;
	}
	col *= 0.86 + 0.28 * macro;

	// wet at the waterline
	float wet = 1.0 - smoothstep(0.15, 0.9, world_pos.y);
	col *= mix(1.0, 0.62, wet);
	rough = mix(rough, 0.18, wet);

	// bump from the detail noise (screen-space derivatives of a world-space height)
	float h = (fine * 0.5 + mid * 0.35 + coarse * 0.15) * bump;
	vec3 dpdx = dFdx(VERTEX), dpdy = dFdy(VERTEX);
	float dhdx = dFdx(h), dhdy = dFdy(h);
	vec3 r1 = cross(dpdy, NORMAL), r2 = cross(NORMAL, dpdx);
	float det = dot(dpdx, r1);
	vec3 grad = sign(det) * (dhdx * r1 + dhdy * r2);
	NORMAL = normalize(abs(det) * NORMAL - grad);

	ALBEDO = col;
	ROUGHNESS = rough;
	SPECULAR = 0.35;
}
