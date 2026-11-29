// JUST BAD sky, M1.6. Cheap analytic atmosphere (zenith/horizon gradient that follows the sun, sunset glow and
// halo), sun and moon discs (moon lit by its phase), twinkling stars at night, and a cloud deck 1.6 km up whose
// coverage and darkness come from the weather. Clouds are world-anchored (offset handed over in double precision,
// wrapped to the noise period) and drift with the wind. Everything is driven from Game/src/Sky/Atmosphere.cs.
shader_type sky;

uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);
uniform vec3 moon_dir = vec3(0.0, -1.0, 0.0);
uniform float moon_light = 0.5;          // 0 new .. 1 full
uniform float daylight = 1.0;            // 0 night .. 1 day
uniform float sunset = 0.0;              // 0 .. 1, low sun
uniform float cloud_cover = 0.3;
uniform float cloud_dark = 0.1;
uniform float haze = 0.1;
uniform float flash = 0.0;               // lightning
uniform vec2 cloud_offset;               // metres, world-anchored, wrapped to 12 km
uniform sampler2D cloud_noise : repeat_enable, filter_linear_mipmap;

const float CLOUD_HEIGHT = 1600.0;

vec3 sky_gradient(vec3 d) {
	float h = clamp(d.y, 0.0, 1.0);
	vec3 day_zenith = vec3(0.07, 0.24, 0.66), day_horizon = vec3(0.55, 0.70, 0.90);
	vec3 night_zenith = vec3(0.002, 0.004, 0.012), night_horizon = vec3(0.012, 0.02, 0.035);
	vec3 dusk_horizon = vec3(1.00, 0.48, 0.20), dusk_zenith = vec3(0.10, 0.14, 0.32);
	vec3 zenith = mix(night_zenith, mix(day_zenith, dusk_zenith, sunset * 0.6), daylight);
	vec3 horizon = mix(night_horizon, day_horizon, daylight);
	// the sunset colour gathers on the sun's side of the sky
	float towards_sun = pow(max(dot(normalize(vec3(d.x, 0.0, d.z)), normalize(vec3(sun_dir.x, 0.0, sun_dir.z) + 1e-5)), 0.0), 2.0);
	horizon = mix(horizon, dusk_horizon, sunset * (0.35 + 0.65 * towards_sun) * smoothstep(-0.1, 0.4, daylight + 0.3));
	vec3 col = mix(horizon, zenith, pow(h, 0.35));
	col = mix(col, horizon * 0.9 + vec3(0.25) * daylight, haze * (1.0 - h) * 0.6);   // murk lightens the low sky
	return col;
}

float hash(vec3 p) { return fract(sin(dot(p, vec3(12.9898, 78.233, 37.719))) * 43758.5453); }

void sky() {
	vec3 d = EYEDIR;
	vec3 col = sky_gradient(d);

	// sun: halo, glow, disc (HDR values: the bloom and exposure make them shine)
	float cs = dot(d, sun_dir);
	vec3 sun_col = mix(vec3(1.0, 0.55, 0.28), vec3(1.0, 0.96, 0.90), 1.0 - sunset);
	col += sun_col * pow(max(cs, 0.0), 8.0) * 0.25 * (0.4 + sunset) * daylight;
	col += sun_col * pow(max(cs, 0.0), 300.0) * 0.8 * daylight;
	float disc = smoothstep(0.99962, 0.99978, cs);
	col += sun_col * disc * 40.0 * smoothstep(-0.02, 0.02, sun_dir.y);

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

	// clouds: a deck at 1.6 km, seen from the camera's position
	if (d.y > 0.003) {
		float t = (CLOUD_HEIGHT - POSITION.y) / d.y;
		vec2 p = POSITION.xz + d.xz * t + cloud_offset;
		float n1 = texture(cloud_noise, p / 12000.0).r;
		float n2 = texture(cloud_noise, p / 3000.0 + vec2(0.37, 0.71)).r;
		float n3 = texture(cloud_noise, p / 750.0 + vec2(0.11, 0.53)).r;
		float n = n1 * 0.55 + n2 * 0.30 + n3 * 0.15;
		float threshold = 1.0 - cloud_cover;
		float c = smoothstep(threshold - 0.08, threshold + 0.22, n);
		c *= smoothstep(0.003, 0.08, d.y);                                // thin out at the horizon
		float thickness = smoothstep(threshold, threshold + 0.4, n);
		vec3 lit = mix(vec3(1.0), sun_col, sunset * 0.8) * (0.25 + 0.85 * daylight);
		vec3 shade = mix(vec3(0.55, 0.58, 0.64), vec3(0.18, 0.19, 0.22), cloud_dark) * (0.08 + 0.92 * daylight);
		vec3 cloud = mix(lit, shade, clamp(thickness * (0.5 + cloud_dark), 0.0, 1.0));
		cloud += sun_col * pow(max(cs, 0.0), 12.0) * (1.0 - thickness) * 0.8 * daylight;   // silver lining
		cloud += vec3(0.04, 0.05, 0.08) * moon_light * (1.0 - daylight);                 // moonlit at night
		col = mix(col, cloud, c);
	}
	// under a full deck the whole sky dims
	col *= mix(1.0, 0.55, cloud_cover * cloud_dark);
	col += vec3(0.7, 0.75, 1.0) * flash * 3.0;

	if (d.y < 0.0) col = mix(col, sky_gradient(vec3(d.x, 0.0, d.z)) * 0.5, smoothstep(0.0, -0.2, d.y));
	COLOR = col;
}
