// Trees and plants (D32): the body of vegetation_bark.gdshader and vegetation_leaves.gdshader (FOLIAGE defined), from
// Tom's vegetation packs (tools/vegetation/import_vegetation.py). Pixel-art textures (32-40 px/m, like the terrain)
// sampled with the terrain's anti-aliased pixel filter: crisp square texels up close, one clean screen-pixel edge,
// mipmaps far away; or the packs' original smooth textures (F4, as the terrain).
// Wind (world_wind, m/s): the whole tree bends downwind and sways, more the taller and the windier; leaves also
// flutter. Leaf cards: double-sided, cut out (alpha mask), normals bent outward from the crown so a canopy shades
// as one rounded mass instead of a thousand flat cards, and light coming through them from behind (backlight).
// Cloud shadows as on the ground (D24).
// (two shaders, not one switch: a shader that writes ALPHA anywhere puts the bark in the transparent pass)

#include "res://shaders/include/clouds.gdshaderinc"

global uniform vec2 world_wind;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool pixel_mode = true;
uniform bool use_vertex_color = false;
uniform float alpha_cutoff = 0.39;
uniform float roughness = 0.91;
uniform float height = 10.0;        // the species' height (m): how far up the bend reaches, how slow the sway
uniform float crown_centre = 0.6;   // the crown's middle as a share of the height (leaf normals point away from it)

varying vec3 v_world;

// the terrain's anti-aliased pixel lookup: crisp texels, a smooth edge exactly one screen pixel wide
vec4 lookup(vec2 uv) {
	vec2 dx = dFdx(uv), dy = dFdy(uv);
	if (!pixel_mode) return textureGrad(albedo_tex, uv, dx, dy);
	vec2 texels = vec2(textureSize(albedo_tex, 0));
	vec2 t = uv * texels;
	vec2 seam = floor(t + 0.5);
	vec2 width = max((abs(dx) + abs(dy)) * texels, vec2(1e-4));
	t = seam + clamp((t - seam) / width, -0.5, 0.5);
	return textureGrad(albedo_tex, t / texels, dx, dy);
}

void vertex() {
	vec3 root = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	float h = max(height, 0.5);
	float k = clamp(VERTEX.y / h, 0.0, 1.2);
	float speed = length(world_wind);
	vec2 wdir = speed > 0.05 ? world_wind / speed : vec2(1.0, 0.0);
	// the tree bends: a steady lean downwind plus a sway, stronger at the top (k²), slower for tall trees
	float phase = dot(root.xz, vec2(0.071, 0.053));
	float freq = 1.3 / sqrt(h / 8.0 + 0.5);
	float sway = sin(TIME * freq + phase) * 0.6 + sin(TIME * freq * 2.3 + phase * 1.7) * 0.25;
	float amp = h * (0.003 + 0.0016 * speed) * k * k;
	vec2 bend = wdir * amp * (0.6 + sway) + vec2(-wdir.y, wdir.x) * amp * 0.25 * sin(TIME * freq * 0.7 + phase * 2.1);
	vec3 offset = vec3(bend.x, -0.15 * length(bend) * k, bend.y);
#ifdef FOLIAGE
	{
		// leaves flutter: small, fast, different for every card corner
		vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
		float f = sin(TIME * (3.5 + 0.12 * speed) + dot(wp, vec3(1.7, 2.3, 1.1)));
		offset += vec3(0.7, 1.0, 0.6) * f * (0.012 + 0.004 * speed) * smoothstep(0.1, 0.5, k);
		// crown normals: halfway toward "out of the crown", so the canopy shades like a rounded mass
		vec3 out_dir = normalize(VERTEX - vec3(0.0, h * crown_centre, 0.0) + vec3(0.0, 0.25 * h, 0.0));
		NORMAL = normalize(mix(NORMAL, out_dir, 0.6));
	}
#endif
	// the offset is in world axes (wind); bring it into the model's space
	VERTEX += (inverse(mat3(MODEL_MATRIX)) * offset);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec4 c = lookup(UV);
	vec3 col = c.rgb;
	if (use_vertex_color) col *= COLOR.rgb;
#ifdef FOLIAGE
	{
		// far away the mipmaps average leaves with the gaps between them and the canopy thins out: give the alpha back
		vec2 texels = vec2(textureSize(albedo_tex, 0));
		float lod = max(0.0, log2(max(length(dFdx(UV) * texels), length(dFdy(UV) * texels))));
		ALPHA = clamp(c.a * (1.0 + 0.45 * lod), 0.0, 1.0);
		ALPHA_SCISSOR_THRESHOLD = alpha_cutoff;
		if (!FRONT_FACING) NORMAL = -NORMAL;
		BACKLIGHT = col * 0.45;   // light through the leaves
	}
#endif
	float shade = cloud_shadow(v_world);
	col *= 1.0 - 0.42 * shade;
	ALBEDO = col;
	ROUGHNESS = roughness;
#ifdef FOLIAGE
	SPECULAR = 0.35;
#else
	SPECULAR = 0.2;
#endif
}
