// Tree impostor (D34, Baltic Drive's TreeImpostor from Thornwake): a distant tree as one camera-facing quad showing the
// tree's own model, baked at start-up from 8 sides and from above (VegetationImpostors.cs). The two side views nearest
// the camera's direction (relative to the tree's own turn) are blended; from high up the top view takes over. Lit like
// the 3D leaves (include/vegetation.gdshaderinc's light(): wrapped diffuse, light through the leaves, no sheen) with
// the baked crown normals; sways with the wind as a whole; fades in where the 3D trees fade out (vegetation_fade).
// Each instance is the same tree as the 3D one (position, turn, scale; species in INSTANCE_CUSTOM.z).
shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, specular_disabled;

#include "res://shaders/include/clouds.gdshaderinc"
#include "res://shaders/include/vegetation_fade.gdshaderinc"

global uniform vec2 world_wind;
uniform sampler2DArray albedo_frames : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2DArray normal_frames : filter_linear_mipmap, repeat_disable;
// per species: x = view size (m, square), y = bottom of the view above the tree's origin (m)
uniform vec4 species_size[64];
uniform int views = 8;
uniform float shade = 0.9;          // impostors have no self-shadowing inside the crown: matched by eye

varying vec3 card_world;
varying flat int layer0;
varying flat int layer1;
varying float blend;
varying float steep;
varying float view_angle0;
varying float view_angle1;
varying float top_rotation;
varying float yaw;
varying flat float cell_ready;   // the tree's 3D cell is built (else the impostor stays, even close)

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	cell_ready = tree_cell_ready(origin) ? 1.0 : 0.0;
	vec3 axis_x = MODEL_MATRIX[0].xyz;
	float scale = length(axis_x);
	yaw = atan(-axis_x.z, axis_x.x);
	int species = int(INSTANCE_CUSTOM.z + 0.5);
	vec4 sz = species_size[species];
	float size = sz.x * scale;
	vec3 to_camera = CAMERA_POSITION_WORLD - origin;
	vec3 view_dir = normalize(to_camera);
	float phi = atan(to_camera.x, to_camera.z);
	float local = mod((phi - yaw) / (6.2831853 / float(views)), float(views));
	float f0 = floor(local);
	blend = local - f0;
	int v0 = int(f0) % views, v1 = (v0 + 1) % views;
	layer0 = species * (views + 1) + v0;
	layer1 = species * (views + 1) + v1;
	view_angle0 = float(v0) * 6.2831853 / float(views) + yaw;
	view_angle1 = float(v1) * 6.2831853 / float(views) + yaw;
	top_rotation = phi - yaw;
	steep = smoothstep(0.62, 0.9, view_dir.y);
	vec3 right = normalize(vec3(to_camera.z, 0.0, -to_camera.x) + vec3(1e-4, 0.0, 0.0));
	vec3 up = normalize(mix(vec3(0.0, 1.0, 0.0), cross(view_dir, right), steep));
	vec3 centre = origin + vec3(0.0, sz.y * scale + size * 0.5, 0.0);
	vec3 world = centre + right * VERTEX.x * size + up * (VERTEX.y - 0.5) * size;
	// sway: the whole crown leans downwind, more toward the top
	float h = clamp(VERTEX.y, 0.0, 1.0);
	float phase = origin.x * 0.13 + origin.z * 0.17;
	float speed = length(world_wind);
	vec2 wd = speed > 0.05 ? world_wind / speed : vec2(1.0, 0.0);
	world.xz += wd * h * h * size * (0.003 + 0.0016 * speed) * (0.75 + 0.25 * sin(TIME * 0.9 + phase));
	card_world = world;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	NORMAL = (VIEW_MATRIX * vec4(view_dir, 0.0)).xyz;
}

vec3 side_normal(vec4 encoded, float a) {
	vec3 n = encoded.rgb * 2.0 - 1.0;   // baked in world space with the tree unturned: turn it by the tree's yaw
	return normalize(vec3(n.x * cos(yaw) + n.z * sin(yaw), n.y, -n.x * sin(yaw) + n.z * cos(yaw)));
}

void fragment() {
	if ((cell_ready > 0.5 && tree_fade_in(card_world, FRAGCOORD.xy, tree_ranges.x)) || tree_fade_out(card_world, FRAGCOORD.xy, tree_ranges.y)) discard;
	vec2 uv = UV;
	vec4 a0 = texture(albedo_frames, vec3(uv, float(layer0)));
	vec4 a1 = texture(albedo_frames, vec3(uv, float(layer1)));
	vec4 n0 = texture(normal_frames, vec3(uv, float(layer0)));
	vec4 n1 = texture(normal_frames, vec3(uv, float(layer1)));
	vec4 albedo = mix(a0, a1, blend);
	vec3 n_world = normalize(mix(side_normal(n0, view_angle0), side_normal(n1, view_angle1), blend));
	if (steep > 0.001) {
		vec2 c = uv - 0.5;
		float r = top_rotation;
		vec2 t = vec2(c.x * cos(r) - c.y * sin(r), c.x * sin(r) + c.y * cos(r)) + 0.5;
		int top = (layer0 / (views + 1)) * (views + 1) + views;
		albedo = mix(albedo, texture(albedo_frames, vec3(t, float(top))), steep);
		n_world = normalize(mix(n_world, side_normal(texture(normal_frames, vec3(t, float(top))), 0.0), steep));
	}
	// leaves thin out in the small mip levels: keep their coverage
	float lod = textureQueryLod(albedo_frames, uv).y;
	ALPHA = clamp(albedo.a * (1.0 + lod * 0.45), 0.0, 1.0);
	ALPHA_SCISSOR_THRESHOLD = 0.5;
	vec3 col = albedo.rgb * shade * (1.0 - 0.42 * cloud_shadow(card_world));
	ALBEDO = col;
	NORMAL = normalize((VIEW_MATRIX * vec4(n_world, 0.0)).xyz);
	ROUGHNESS = 0.93;
}

// the 3D leaves' light (vegetation.gdshaderinc), the crown's thin outer leaves assumed
void light() {
	float ndl = dot(NORMAL, LIGHT);
	const float WRAP = 0.45;
	DIFFUSE_LIGHT += max((ndl + WRAP) / (1.0 + WRAP), 0.0) * ATTENUATION * LIGHT_COLOR / PI;
	float toward = pow(max(dot(-VIEW, LIGHT), 0.0), 4.0);
	float through = (toward * 1.1 + max(-ndl, 0.0) * 0.35) * 0.7;
	DIFFUSE_LIGHT += through * 0.9 * ATTENUATION * LIGHT_COLOR / PI * vec3(1.05, 1.25, 0.55);
}
