// The clouds as the GROUND sees them (Look Dev, D24; cloud map since D30): shadows that sweep over land and sea under
// the clouds drawn by sky.gdshader / clouds_near.gdshader. Same cloud map (CloudNoise3D.CloudMap), same drift, same
// cover — handed over as global shader parameters by Game/src/Sky/Atmosphere.cs every frame. The mass formula is
// vweather()'s in include/cloud_volume.gdshaderinc, without its 3D warp (so a shadow can sit a couple of hundred metres
// off its cloud's ragged edge); change both together.
global uniform sampler2D cloud_noise_tex : repeat_enable, filter_linear_mipmap;
global uniform vec2 cloud_offset_g;     // metres: world origin + wind drift, wrapped to 12 km (double precision on the CPU)
global uniform float cloud_cover_g;
global uniform vec3 sun_dir_g;          // towards the sun
global uniform float look_cloud_shadows;

const float CLOUD_DECK = 1700.0;        // the middle of the cloud layer above the sea
const float CLOUD_MAP_PERIOD = 6000.0;

float cloud_ground_density(vec2 deck_local_xz) {
	vec2 uv = (deck_local_xz + cloud_offset_g) / CLOUD_MAP_PERIOD;
	float n = texture(cloud_noise_tex, uv).r * 0.8 + texture(cloud_noise_tex, uv * 4.0 + vec2(0.31, 0.17)).g * 0.2;
	float mass = clamp((n - (1.0 - cloud_cover_g) + 0.1) / 0.35, 0.0, 1.0) * step(0.001, cloud_cover_g);
	return smoothstep(0.1, 0.55, mass);
}

// 0 = in sunlight, 1 = under a thick cloud. local_pos: engine-local position (x, height, z).
float cloud_shadow(vec3 local_pos) {
	if (look_cloud_shadows < 0.5 || sun_dir_g.y < 0.03) return 0.0;
	vec2 deck = local_pos.xz + sun_dir_g.xz / sun_dir_g.y * (CLOUD_DECK - local_pos.y);
	return cloud_ground_density(deck) * smoothstep(0.03, 0.15, sun_dir_g.y);
}
