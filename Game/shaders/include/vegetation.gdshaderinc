// Trees and plants (D32): the body of vegetation_bark.gdshader and vegetation_leaves.gdshader (FOLIAGE defined), from
// Tom's vegetation packs (tools/vegetation/import_vegetation.py). Pixel-art textures (32-40 px/m, like the terrain)
// sampled with the terrain's anti-aliased pixel filter: crisp square texels up close, one clean screen-pixel edge,
// mipmaps far away; or the packs' original smooth textures (F4, as the terrain).
// Wind (world_wind, m/s): the whole tree bends downwind and sways, more the taller and the windier; leaves also
// flutter. Cloud shadows as on the ground (D24).
// Leaf cards (D33, Tom: "we need some proper shader for foliage, like subsurface scattering"): double-sided, cut out,
// and their own light model (light()): a soft wrapped diffuse (a crown is a translucent mass, light wraps round it);
// light coming THROUGH the leaves toward the eye, yellow-green, strongest looking toward the sun and on the crown's
// thin outer leaves; a small waxy sheen; normals bent outward from the crown's real shape (measured per species from
// its mesh, crown_centre / crown_extent) so a canopy shades as one rounded mass, the same on both sides of a card;
// the inside and underside of the crown in shade (ambient occlusion); a little colour variation per leaf cluster and
// per tree, so a forest isn't one flat green.
// (two shaders, not one switch: a shader that writes ALPHA anywhere puts the bark in the transparent pass)

#include "res://shaders/include/clouds.gdshaderinc"
#include "res://shaders/include/vegetation_fade.gdshaderinc"

global uniform vec2 world_wind;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool pixel_mode = true;
uniform bool use_vertex_color = false;
uniform float alpha_cutoff = 0.39;
uniform float roughness = 0.91;
uniform float height = 10.0;        // the species' height (m): how far up the bend reaches, how slow the sway
uniform vec3 crown_centre = vec3(0.0, 6.0, 0.0);   // model space: the middle of the leaf mass (Vegetation.cs)
uniform vec3 crown_extent = vec3(3.0, 3.0, 3.0);   // its half size
uniform float transmission = 0.9;                  // light through the leaves
uniform float sheen = 0.05;                        // the waxy highlight

varying vec3 v_world;
varying flat vec2 v_role;   // MultiMesh custom data: x = model hand-over role, y = shrub (vegetation_fade)
varying vec3 v_crown;      // position in the crown, -1..1 per axis (ellipsoid space)
varying vec3 v_crown_n;    // outward from the crown, view space
varying float v_seed;      // per leaf cluster
varying float v_tree;      // per tree
varying float v_thin;      // 0 deep in the crown .. 1 its outer leaves (light passes through those)

float hash13(vec3 p) { p = fract(p * 0.1031); p += dot(p, p.zyx + 31.32); return fract((p.x + p.y) * p.z); }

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
	v_role = INSTANCE_CUSTOM.xy;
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
		// where this leaf sits in the crown (before the wind moves it: stable), and which way is "out"
		vec3 ext = max(crown_extent, vec3(0.2));
		v_crown = (VERTEX - crown_centre) / ext;
		v_crown_n = normalize((MODELVIEW_MATRIX * vec4(normalize(v_crown / ext), 0.0)).xyz);
		v_seed = hash13(floor(VERTEX * 1.3) + 0.5);
		v_tree = hash13(floor(root * 0.37) + 7.1);
	}
#endif
	// the offset is in world axes (wind); bring it into the model's space
	VERTEX += (inverse(mat3(MODEL_MATRIX)) * offset);
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	// hand-overs by distance (VegetationField): to the lighter model, to impostors, shrubs to nothing
	if (tree_lod_out(v_role.x, v_world, FRAGCOORD.xy)
		|| tree_fade_out(v_world, FRAGCOORD.xy, v_role.y > 0.5 ? tree_lod.z : tree_ranges.x)) discard;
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
		// one normal for both sides of a card, bent most of the way toward "out of the crown"
		vec3 card = FRONT_FACING ? NORMAL : -NORMAL;
		NORMAL = normalize(mix(card, v_crown_n, 0.7));
		// shade inside and under the crown; outer leaves keep the light
		float r = length(v_crown);
		float ao = mix(0.5, 1.0, smoothstep(0.1, 0.95, r)) * mix(0.72, 1.0, smoothstep(-0.7, 0.35, v_crown.y));
		AO = ao;
		AO_LIGHT_AFFECT = 0.55;
		v_thin = smoothstep(0.35, 1.0, r);
		// colour variation: leaf clusters a touch lighter/yellower or darker/bluer, each tree its own shade
		col *= mix(vec3(0.88, 0.92, 0.95), vec3(1.08, 1.07, 0.9), v_seed);
		col *= mix(vec3(0.94, 1.0, 0.92), vec3(1.05, 0.98, 1.04), v_tree);
		col *= mix(0.85, 1.0, ao);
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

#ifdef FOLIAGE
// the leaves' own light model (bark keeps Godot's)
void light() {
	float ndl = dot(NORMAL, LIGHT);
	// a soft, wrapped diffuse: light reaches round the crown's edge
	const float WRAP = 0.45;
	float diff = max((ndl + WRAP) / (1.0 + WRAP), 0.0);
	DIFFUSE_LIGHT += diff * ATTENUATION * LIGHT_COLOR / PI;
	// light through the leaves: looking toward the light (a tight lobe) and from any lit back side (a broad one);
	// the outer leaves pass most of it, the crown's core little; yellow-green (it is multiplied by the albedo later)
	float toward = pow(max(dot(-VIEW, LIGHT), 0.0), 4.0);
	float through = (toward * 1.1 + max(-ndl, 0.0) * 0.35) * mix(0.25, 1.0, v_thin);
	DIFFUSE_LIGHT += through * transmission * ATTENUATION * LIGHT_COLOR / PI * vec3(1.05, 1.25, 0.55);
	// a waxy sheen on the lit side
	vec3 h = normalize(LIGHT + VIEW);
	SPECULAR_LIGHT += pow(max(dot(NORMAL, h), 0.0), 64.0) * sheen * max(ndl, 0.0) * ATTENUATION * LIGHT_COLOR;
}
#endif
