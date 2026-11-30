// The cloud deck as the GROUND sees it (Look Dev, D24): shadows that sweep over land and sea, matching the clouds
// drawn by sky.gdshader. Same noise texture, same offset, same coverage, same height — all handed over as global
// shader parameters by Game/src/Sky/Atmosphere.cs every frame. If you change the cloud formula in sky.gdshader,
// change cloud_density() here too.
global uniform sampler2D cloud_noise_tex : repeat_enable, filter_linear_mipmap;
global uniform vec2 cloud_offset_g;     // metres, world-anchored, wrapped to 12 km (double precision on the CPU)
global uniform float cloud_cover_g;
global uniform vec3 sun_dir_g;          // towards the sun
global uniform float look_cloud_shadows;

const float CLOUD_DECK = 1600.0;

float cloud_density(vec2 deck_local_xz) {
	vec2 p = deck_local_xz + cloud_offset_g;
	float n = texture(cloud_noise_tex, p / 12000.0).r * 0.55
	        + texture(cloud_noise_tex, p / 3000.0 + vec2(0.37, 0.71)).r * 0.30
	        + texture(cloud_noise_tex, p / 750.0 + vec2(0.11, 0.53)).r * 0.15;
	float threshold = 1.0 - cloud_cover_g;
	return smoothstep(threshold - 0.08, threshold + 0.22, n);
}

// 0 = in sunlight, 1 = under a thick cloud. local_pos: engine-local position (x, height, z).
float cloud_shadow(vec3 local_pos) {
	if (look_cloud_shadows < 0.5 || sun_dir_g.y < 0.03) return 0.0;
	vec2 deck = local_pos.xz + sun_dir_g.xz / sun_dir_g.y * (CLOUD_DECK - local_pos.y);
	return cloud_density(deck) * smoothstep(0.03, 0.15, sun_dir_g.y);
}
