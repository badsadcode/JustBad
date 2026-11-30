// JUST BAD sky, M1.6. Cheap analytic atmosphere (zenith/horizon gradient that follows the sun, sunset glow and
// halo), sun and moon discs (moon lit by its phase), twinkling stars at night, and a cloud deck 1.6 km up whose
// coverage and darkness come from the weather. Clouds are world-anchored (offset handed over in double precision,
// wrapped to the noise period) and drift with the wind. Everything is driven from Game/src/Sky/Atmosphere.cs.
shader_type sky;
// Volumetric clouds (Look Dev part 2, D25) are ray-marched in a half-resolution pass and composited here (quarter resolution striped them, D29).
render_mode use_half_res_pass;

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
uniform bool volumetric = true;
uniform sampler3D cloud_detail : repeat_enable, filter_linear_mipmap;   // real 3D noise for billows (no 2D streaks)          // High/Ultra presets; Low/Medium keep the flat deck
uniform float cloud_base = 1300.0;       // metres; the flat deck and the ground shadows use 1600 (its middle)
uniform float cloud_thickness = 900.0;   // grows with the weather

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

// ------------------------------------------------------------------ volumetric clouds
float coverage(vec2 p) {   // p: world-anchored x/z (local + cloud_offset); same field as the flat deck and the shadows
	float n = texture(cloud_noise, p / 12000.0).r * 0.55 + texture(cloud_noise, p / 3000.0 + vec2(0.37, 0.71)).r * 0.30
	        + texture(cloud_noise, p / 750.0 + vec2(0.11, 0.53)).r * 0.15;
	float threshold = 1.0 - cloud_cover;
	return smoothstep(threshold - 0.08, threshold + 0.22, n);
}

// the volumetric shape uses only the large scales of the field: finer detail than the ray-march step size
// produces vertical streaks (undersampling); the flat deck and the ground shadows keep all three scales
float coverage_vol(vec2 p) {
	float n = texture(cloud_noise, p / 12000.0).r * 0.62 + texture(cloud_noise, p / 3000.0 + vec2(0.37, 0.71)).r * 0.38;
	float threshold = 1.0 - cloud_cover;
	return smoothstep(threshold - 0.10, threshold + 0.25, n);
}

float cloud_dens(vec3 pos, bool detail) {
	float h = (pos.y - cloud_base) / cloud_thickness;
	if (h < 0.0 || h > 1.0) return 0.0;
	vec2 p = pos.xz + cloud_offset;
	float cov = coverage_vol(p);
	if (cov < 0.01) return 0.0;
	// cumulus, not pine trees: the coverage a cloud needs to reach height h grows with h², so the sides rise
	// steeply and the top rounds off into a dome (a linear taper made every coverage bump a cone, D29); the base is
	// flat with its rim tucked in a little
	float need = 0.12 + 0.78 * h * h + 0.12 * (1.0 - smoothstep(0.0, 0.1, h));
	float d = clamp((cov - need) * 2.6, 0.0, 1.0) * smoothstep(0.0, 0.04, h);
	if (detail) {
		// 3D erosion: billows carved into the sides and tops (the texture repeats every 1 km; 12 km offset wrap
		// is a multiple of that, so nothing jumps)
		vec3 q = vec3(p.x, pos.y * 1.5, p.y) / 3000.0;   // 3 km period; the 12 km offset wrap is a multiple
		float e = texture(cloud_detail, q).r * 0.7 + texture(cloud_detail, q * 2.0 + 0.37).r * 0.3;
		d -= e * 0.45 * (1.0 - 0.5 * d) * (0.3 + h);
	}
	return max(d, 0.0);
}

float hg(float c, float g) { return (1.0 - g * g) / (4.0 * 3.14159 * pow(1.0 + g * g - 2.0 * g * c, 1.5)); }

// returns scattered light (rgb, premultiplied) and coverage alpha
vec4 march_clouds(vec3 ro, vec3 rd, int steps, bool light_march, vec3 sun_col, vec3 sky_top, vec2 jitter_uv) {
	float top = cloud_base + cloud_thickness;
	float t0, t1;
	if (abs(rd.y) < 1e-4) { if (ro.y < cloud_base || ro.y > top) return vec4(0.0); t0 = 0.0; t1 = 20000.0; }
	else {
		float ta = (cloud_base - ro.y) / rd.y, tb = (top - ro.y) / rd.y;
		t0 = max(min(ta, tb), 0.0); t1 = max(ta, tb);
	}
	bool inside = ro.y > cloud_base && ro.y < top;
	t1 = min(t1, t0 + (inside ? 9000.0 : 20000.0));
	if (t1 <= t0) return vec4(0.0);
	// steps start short and grow with distance (quadratic spacing): fine detail up close, no streaks far away
	float span = t1 - t0;
	// interleaved gradient noise on the pixel grid (a sin-hash of SCREEN_UV came out nearly constant down a column
	// in the quarter-res pass and painted vertical stripes)
	float jitter = fract(52.9829189 * fract(dot(jitter_uv, vec2(0.06711056, 0.00583715))));
	float trans = 1.0;
	vec3 light = vec3(0.0);
	vec3 L = sun_dir.y > -0.05 ? sun_dir : moon_dir;
	vec3 Lcol = sun_dir.y > -0.05 ? sun_col * (0.2 + 1.6 * daylight) : vec3(0.35, 0.42, 0.6) * moon_light * 0.5;
	float cosang = dot(rd, L);
	float phase = mix(hg(cosang, 0.6), hg(cosang, -0.2), 0.3) * 6.0 + 0.4;
	vec3 shadow_col = mix(vec3(0.55, 0.58, 0.64), vec3(0.20, 0.21, 0.24), cloud_dark);
	const float SIGMA = 0.012;
	for (int i = 0; i < steps; i++) {
		float s0 = (float(i) + jitter) / float(steps), s1 = (float(i) + 1.0 + jitter) / float(steps);
		float t = t0 + span * s0 * s0;
		float dt = span * (s1 * s1 - s0 * s0);
		vec3 pos = ro + rd * t;
		float d = cloud_dens(pos, true);
		if (d > 0.003) {
			float sun_t = 1.0;
			if (light_march) {
				float acc = 0.0;
				for (int j = 1; j <= 4; j++) acc += cloud_dens(pos + L * float(j * j) * 40.0, false);
				sun_t = exp(-acc * SIGMA * 140.0);
			}
			float powder = 1.0 - exp(-d * 3.0);
			float hh = clamp((pos.y - cloud_base) / cloud_thickness, 0.0, 1.0);
			vec3 ambient = mix(shadow_col * (0.12 + 0.6 * daylight), sky_top, hh * 0.5);
			vec3 s = Lcol * sun_t * phase * mix(1.0, powder, 0.6) + ambient;
			float a = 1.0 - exp(-d * SIGMA * dt);
			light += trans * a * s;
			trans *= 1.0 - a;
			if (trans < 0.02) break;
		}
	}
	// distant clouds fade into the haze
	float fade = exp(-max(t0 - 6000.0, 0.0) / (22000.0 * (1.0 - 0.6 * haze)));
	return vec4(light * fade, (1.0 - trans) * fade);
}

void sky() {
	// NB: Godot forbids `return` in sky(), hence the if/else around the whole body
	if (AT_HALF_RES_PASS) {
		vec4 c = vec4(0.0);
		if (volumetric) {
			vec3 sun_c = mix(vec3(1.0, 0.55, 0.28), vec3(1.0, 0.96, 0.90), 1.0 - sunset);
			c = march_clouds(POSITION, EYEDIR, 64, true, sun_c, sky_gradient(vec3(0.0, 1.0, 0.0)), FRAGCOORD.xy);
		}
		COLOR = c.rgb; ALPHA = c.a;
	} else {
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

	// clouds: volumetric (composited from the half-res pass, or marched cheaply for the reflection cubemap),
	// or the flat deck at 1.6 km on lower presets
	if (volumetric) {
		if (AT_CUBEMAP_PASS) {
			vec3 sun_c = mix(vec3(1.0, 0.55, 0.28), vec3(1.0, 0.96, 0.90), 1.0 - sunset);
			vec4 c = march_clouds(POSITION, d, 12, false, sun_c, sky_gradient(vec3(0.0, 1.0, 0.0)), FRAGCOORD.xy);
			col = col * (1.0 - c.a) + c.rgb;
		} else {
			col = col * (1.0 - HALF_RES_COLOR.a) + HALF_RES_COLOR.rgb;
		}
	} else if (d.y > 0.003) {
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
}
