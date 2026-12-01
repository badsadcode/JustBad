// The volumetric clouds (D30), ported from Baltic Drive's SkyCommon.gdshaderinc, which has them from Thornwake: the
// cloud renderer Tom tuned over ~30 rounds there. Shared by the sky (sky.gdshader: its half-resolution pass draws the
// clouds behind everything) and clouds_near.gdshader (the same volume in front of the scene, so clouds hang in front of
// islands and can be flown into). Baltic Drive's settings are fixed at the values it ships with (Tom's Thornwake
// settings): cloud look "reference", rounded shape, fine detail, smooth shading, two density samples per step, cloud
// cost "Low" (fine detail within 4 km), turbulence near the camera. What Baltic Drive has and we don't use yet: the
// simulated weather map, mountains catching cloud, approaching fronts, the cloud sea, far towers and storms on the
// horizon, cirrus and mackerel layers.
//
// Coordinates are Baltic Drive's: camera-relative, y = height above the camera; cloud_state.xy is the camera's world
// x/z plus the wind drift, so p.xz + cloud_state.xy is a fixed point of the cloud field.
//
// The including shader needs nothing else: the sky's look uniforms (sun, moon, daylight...) are declared here and
// Atmosphere.cs sets them on both materials.

uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);
uniform vec3 moon_dir = vec3(0.0, -1.0, 0.0);
uniform float moon_light = 0.5;          // 0 new .. 1 full
uniform float daylight = 1.0;            // 0 night .. 1 day
uniform float sunset = 0.0;              // 0 .. 1, low sun
uniform float haze = 0.1;
uniform bool volumetric = true;          // High/Ultra presets; Low/Medium keep the flat deck

uniform sampler2D cloud_tex : filter_linear_mipmap, repeat_enable;   // the cloud map (CloudNoise3D.CloudMap)
uniform sampler3D cloud_noise : filter_linear, repeat_enable;        // 64³ Perlin-Worley billows
uniform sampler3D cloud_fine_noise : filter_linear, repeat_enable;   // 128³ finer lumps
const float CLOUD_PERIOD = 6000.0;   // the map's tile (m)

// xy: camera world x/z + wind drift (m); z: cover 0..1; w: storm 0..1 (greyer, denser, darker)
global uniform vec4 cloud_state;
// x: towering cumulus 0..1; yzw unused
global uniform vec4 cloud_types;
// x: unused; y: wind heading (rad); z: cloud time (s, for the slow churn); w: cloud base above the camera (m)
global uniform vec4 cloud_more;
// wind for the clouds: dir.x, speed / 8, dir.z, unused
global uniform vec4 cloud_wind;

// ------------------------------------------------------------------ sky colours (also the clouds' ambient light)
vec3 sky_gradient(vec3 d) {
	float h = clamp(d.y, 0.0, 1.0);
	vec3 day_zenith = vec3(0.07, 0.24, 0.66), day_horizon = vec3(0.55, 0.70, 0.90);
	// nights blue and readable, not black (D31, after Dead Recon)
	vec3 night_zenith = vec3(0.03, 0.05, 0.12), night_horizon = vec3(0.07, 0.10, 0.18);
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

// The sun's colour: warm and low at sunset, near white at noon.
vec3 sun_tint() { return mix(vec3(1.0, 0.55, 0.28), vec3(1.0, 0.96, 0.90), 1.0 - sunset); }
// The sunlight that reaches the clouds (Baltic Drive: the light's colour × energy).
vec3 cloud_sun() { return sun_tint() * smoothstep(-0.06, 0.08, sun_dir.y) * 1.15; }

// Clouds lit from below by a sun under (or at) the horizon: orange, then pink (Baltic Drive's underlight).
vec3 underlight(vec3 dir) {
	float e = degrees(asin(clamp(sun_dir.y, -1.0, 1.0)));
	float w = smoothstep(-7.0, -1.0, e) * smoothstep(10.0, 2.0, e);
	if (w <= 0.0) return vec3(0.0);
	vec2 sd = normalize(sun_dir.xz + vec2(1e-4)), dd = normalize(dir.xz + vec2(1e-4));
	float toward = dot(sd, dd) * 0.5 + 0.5;
	vec3 c = mix(vec3(1.0, 0.55, 0.25), vec3(0.95, 0.42, 0.52), smoothstep(1.0, -4.0, e));
	return c * w * (0.25 + 0.75 * toward * toward);
}

// ------------------------------------------------------------------ the cloud field
// The cloud base: ~1.5 km above the sea (cloud_more.w is the base above the camera), at most 2 km above the camera.
#define VBOTTOM min(cloud_more.w - 200.0, 2000.0)
// heaped clouds (not a full deck): rounder, taller domes
#define SHAPE_K0 (1.0 - smoothstep(0.6, 0.85, cloud_state.z))
#define SHAPE_TALL (1.0 + 0.4 * SHAPE_K0)
#define VTOP (VBOTTOM + (350.0 + 950.0 + cloud_types.x * 5200.0 + cloud_state.w * 700.0) * SHAPE_TALL + 900.0 + 200.0 * SHAPE_K0)
#define VLOW (VBOTTOM - 250.0 * SHAPE_K0)

float vremap(float v, float a, float b, float c, float d) { return c + (v - a) / max(b - a, 1e-4) * (d - c); }
float cloud_windy() { return smoothstep(1.5, 2.5, cloud_wind.y); }   // streaked only from ~12 m/s

// The flat 2D view of the map (the flat deck on low presets, the reflection cubemap; the ground shadows use the same
// formula in clouds.gdshaderinc).
float cloud_density(vec2 xz, float coverage) {
	vec2 uv = xz / CLOUD_PERIOD;
	float n = texture(cloud_tex, uv).r * 0.8 + texture(cloud_tex, uv * 4.0 + vec2(0.31, 0.17)).g * 0.2;
	float edge = 1.0 - coverage;
	return smoothstep(edge - 0.05, edge + 0.2, n) * step(0.001, coverage);
}

// The cloud map at xz: x = mass (0..1), y = how high the cloud grows (m), z = its base (m above the camera). The map's
// detail level follows the distance (a pixel's footprint there), not screen derivatives (meaningless in a ray march).
vec3 vweather(vec2 xz, float coverage, float dist) {
	vec2 uv = xz / CLOUD_PERIOD;
	float lod = log2(max(dist * 0.00125 / (CLOUD_PERIOD / float(textureSize(cloud_tex, 0).x)), 1.0));
	float n = textureLod(cloud_tex, uv, lod).r * 0.8 + textureLod(cloud_tex, uv * 4.0 + vec2(0.31, 0.17), lod + 2.0).g * 0.2;
	float edge = 1.0 - coverage;
	// graded, not saturated: the denser the map, the more and higher the cloud
	float mass = clamp((n - edge + 0.1) / 0.35, 0.0, 1.0) * step(0.001, coverage);
	float core = smoothstep(edge + 0.05, edge + 0.4, n);
	float tower = cloud_types.x > 0.001 ? cloud_types.x * core * (0.35 + 0.65 * textureLod(cloud_tex, uv * 0.5 + vec2(0.7, 0.2), max(lod - 1.0, 0.0)).g) : 0.0;
	float tall = 350.0 + 950.0 * sqrt(mass) + tower * 5200.0 + cloud_state.w * 700.0;
	return vec3(mass, tall, VBOTTOM);
}

// Density at p (camera-relative x/z offset by cloud_state.xy, y above the camera); −1 = clear at every height here (the
// march may stride). detail: the fine erosion (off for light rays).
float vdens(vec3 p, bool detail) {
	vec2 lean = vec2(cloud_wind.x, cloud_wind.z) * min(cloud_wind.y, 2.0) * 0.35;   // towers lean downwind with height
	float above = max(p.y - VBOTTOM, 0.0);
	vec4 n = texture(cloud_noise, p / 2600.0 + vec3(0.0, cloud_more.z * 0.00005, 0.0));
	// the map is read through a 3D warp: a cloud's sides bulge in and out with height instead of standing as walls
	vec2 warp = (vec2(n.g, n.b) - 0.5) * (500.0 + above * 0.18);
	float dist = length(vec3(p.x - cloud_state.x, p.y, p.z - cloud_state.y));
	vec3 wx = vweather(p.xz - lean * above + warp, cloud_state.z, dist);
	if (wx.x <= 0.0) return -1.0;
	// a full deck is not flat paint: thick and thin patches over kilometres, and a lumpy base
	float full = smoothstep(0.6, 0.9, cloud_state.z) * (1.0 - 0.75 * smoothstep(7000.0, 22000.0, length(p.xz - cloud_state.xy)));
	wx.x *= mix(1.0, 0.2 + 1.0 * smoothstep(0.3, 0.75, n.r), full);
	wx.z += full * (n.g - 0.5) * 500.0;
	// rounded heaped clouds: each its own height (big tops and small ones), domes that close before the ceiling, bases a
	// few hundred metres apart from cloud to cloud; a full deck and a storm keep the plain shape
	float shape_k = (1.0 - smoothstep(0.6, 0.85, cloud_state.z)) * (1.0 - smoothstep(0.3, 0.7, cloud_state.w));
	if (shape_k > 0.0) {
		vec4 big = texture(cloud_noise, vec3(p.xz / 5200.0, 0.37));
		wx.y *= mix(1.0, mix(0.9, 1.4, big.r), shape_k);
		wx.x = min(wx.x * mix(1.0, 1.5, shape_k), 1.0);
		wx.z += ((big.g - 0.5) * 300.0 + (n.b - 0.5) * 140.0) * shape_k;
	}
	float h = (p.y - wx.z) / wx.y;
	if (h <= 0.0 || h >= 1.0) return 0.0;
	// flat base, rounded domes: higher up only the denser parts of the map remain
	float dome = mix(0.62, 0.84, smoothstep(1800.0, 4500.0, wx.y));   // towers keep their width, round off at the top
	float hs = clamp(h + (n.r - 0.5) * 0.14 * shape_k, 0.0, 1.0);    // a billowed top
	float cov = clamp(vremap(wx.x, smoothstep(dome, 1.0, hs) * mix(0.95, 1.03, shape_k), 1.0, 0.0, 1.0), 0.0, 1.0)
		* smoothstep(0.0, mix(0.06, 0.1, shape_k), h) * mix(wx.x, 1.0, 0.25) * mix(0.8, 0.95, shape_k);
	float wf = n.g * 0.7 + n.b * 0.3;
	float base = clamp(vremap(n.r, wf - 1.0, 1.0, 0.0, 1.0), 0.0, 1.0);
	base = base * base * (3.0 - 2.0 * base);   // rounder lumps
	float d = clamp(vremap(base, 1.0 - cov, 1.0, 0.0, 1.0), 0.0, 1.0) * cov * (1.0 + 0.9 * wx.x);   // thick parts denser
	if (detail && d > 0.0) {
		// turbulence: within ~600 m of the camera the cloud churns (eddies ~60 m across), so flying through cloud shows
		// wisps going by
		float k = 1.0 - smoothstep(150.0, 600.0, dist);
		if (k > 0.0) {
			float tt = cloud_more.z;
			vec3 q = p / 60.0;
			float eddy = texture(cloud_noise, q + vec3(tt * 0.035, tt * 0.02, -tt * 0.025)).g * 0.6
				+ texture(cloud_noise, q * 2.3 + vec3(-tt * 0.06, tt * 0.03, tt * 0.05)).b * 0.4;
			d *= mix(1.0, 0.2 + 1.6 * eddy, k);
		}
	}
	if (d <= 0.0 || !detail) return d;
	// fine detail: billowy almost to the base (which stays flat), cut deep (cauliflower edges); in a strong wind
	// stretched along it into smudged streaks
	float windy = cloud_windy();
	vec2 wd = normalize(vec2(cloud_wind.x, cloud_wind.z) + vec2(1e-4));
	vec2 along = vec2(dot(p.xz, wd), dot(p.xz, vec2(-wd.y, wd.x)));
	vec3 dp = vec3(along.x / mix(1.0, 3.5, windy), p.y - cloud_more.z * 2.0, along.y);
	vec4 m = texture(cloud_noise, dp / 700.0);
	float df = m.g * 0.75 + m.b * 0.25;
	// fine: two finer layers of lumps fading in toward the camera
	vec4 f = texture(cloud_fine_noise, dp / 520.0 + vec3(0.29, 0.61, 0.17));
	float fine_k = 1.0 - smoothstep(3000.0, 9000.0, dist);
	df = mix(df, m.g * 0.45 + f.r * 0.3 + f.g * 0.25, 0.85);
	df = mix(df, df * 0.7 + f.b * 0.3, fine_k);
	if (cloud_state.w < 0.5) {
		// sharper billows: a finer octave of cauliflower near enough to show it (within ~4 km)
		float near = 1.0 - smoothstep(1500.0, 4000.0, dist);
		if (near > 0.0) df = mix(df, texture(cloud_noise, dp / 260.0 + vec3(0.37, 0.11, 0.53)).g, 0.35 * near);
	}
	df = mix(1.0 - df, df, smoothstep(0.0, 0.1, h));
	return clamp(vremap(d, df * mix(0.52, 0.25, windy), 1.0, 0.0, 1.0), 0.0, 1.0);
}

float vhg(float c, float g) { float g2 = g * g; return (1.0 - g2) / pow(max(1.0 + g2 - 2.0 * g * c, 1e-4), 1.5); }

// The march through the volume from t0 to t1 along dir (camera-relative): premultiplied light, opacity.
// Steps grow with distance (~20–40 m close, up to ~700 m far); two density samples per step (¼ and ¾: no fixed grain
// without TAA); the light traced toward the sun in nine growing steps, three orders of multiple scattering, the
// "powder" darkening, sky light from above and the ground from below with occlusion by the cloud above.
vec4 cloud_march(vec3 dir, float t0, float t1, float jitter, int max_steps, float min_step, vec3 sun_col, float day, float storm) {
	vec2 cam = cloud_state.xy;
	float night = 1.0 - smoothstep(-0.16, 0.04, sun_dir.y);
	vec3 ldir = night > 0.5 ? moon_dir : sun_dir;
	float lmu = dot(dir, ldir);
	vec3 light_col = night > 0.5 ? vec3(0.09, 0.1, 0.13) * moon_light : sun_col * mix(vec3(1.0), sun_tint(), 0.3) * (1.0 - storm * 0.75);
	// sky light: blue from above, the horizon from the side, the sunlit sea and islands from below
	vec3 sky_top = sky_gradient(vec3(0.0, 1.0, 0.0)) * mix(1.0, 0.55, storm);
	vec3 sky_side = sky_gradient(normalize(vec3(dir.x, 0.0, dir.z) + vec3(1e-4, 0.0, 0.0))) * mix(1.0, 0.6, storm);
	vec3 ground = vec3(0.2, 0.3, 0.3) * (0.06 + 0.6 * max(sun_dir.y, 0.0)) * (1.0 - storm * 0.6);
	// sunlight on clouds: near neutral with the sun high, golden with it low
	float warm_k = mix(0.6, 0.2, smoothstep(0.25, 0.6, sun_dir.y));
	light_col *= mix(vec3(1.0), vec3(1.06, 1.0, 0.9), warm_k * (1.0 - night));
	vec3 glow = underlight(dir);
	if (night > 0.5) { sky_top = vec3(0.012, 0.016, 0.03); sky_side = sky_top; ground = vec3(0.004); }
	vec3 hdir = normalize(vec3(dir.x, max(dir.y, 0.0), dir.z));
	vec3 haze_col = sky_gradient(hdir);
	float calm = 1.0 - cloud_windy();
	float sigma_k = mix(0.011, 0.019, calm) * (1.0 + storm) * 1.25;   // calm cumulus: denser, crisper
	float trans = 1.0;
	vec3 light = vec3(0.0);
	float phase_f = mix(vhg(lmu, 0.6), vhg(lmu, -0.25), 0.4);
	float s0 = t0;
	const float COST_K = 1.6;            // cloud cost "Low": steps ×1.6, detail within 4 km
	const float DETAIL_FAR = 4000.0;
	max_steps = int(float(max_steps) / COST_K);
	// without TAA: two samples per step at ¼ and ¾ and no per-pixel offset (no grain on broken cloud); toward a full deck
	// the offset comes back (else contour bands)
	jitter = mix(0.25, jitter, smoothstep(0.55, 0.85, cloud_state.z));
	float strat_b = fract(jitter + 0.5) - jitter;
	for (int i = 0; i < max_steps; i++) {
		if (s0 >= t1) break;
		float step_len = clamp(s0 * 0.005 * COST_K, min_step * COST_K, 450.0 * COST_K);
		float seg = min(step_len, t1 - s0);
		float t = s0 + jitter * seg;
		vec3 p = vec3(cam.x, 0.0, cam.y) + dir * t;
		s0 += seg;
		bool near = s0 < DETAIL_FAR;
		float d = vdens(p, near);
		if (d < 0.0) { s0 += step_len * 0.5; continue; }   // empty column: stride a little
		d = 0.5 * (d + max(vdens(p + dir * seg * strat_b, near), 0.0));
		if (d <= 0.002) continue;
		// toward the light: nine steps from 20 m, growing (smooth shading, not posterised)
		float od = 0.0, sl = 20.0;
		vec3 lp = p + ldir * sl * (jitter - 0.5);
		for (int k = 0; k < 9; k++) {
			lp += ldir * sl;
			od += max(vdens(lp, false), 0.0) * sl;
			sl *= 1.55;
		}
		od *= 1.15;   // deeper self-shadow
		float h = clamp((p.y - VBOTTOM) / 3000.0, 0.0, 1.0);
		float sun_e = 0.0, a = 1.0, b = 1.0;
		for (int o = 0; o < 3; o++) {
			sun_e += a * exp(-od * sigma_k * b) * mix(1.0, phase_f, b);
			a *= 0.6; b *= 0.35;
		}
		float powder = mix(1.0, 1.0 - exp(-d * 6.0 - od * sigma_k * 1.5), 0.6 * (1.0 - max(lmu, 0.0)));
		float hb = smoothstep(0.0, 0.45, (p.y - VBOTTOM) / 1800.0);
		vec3 amb = mix(mix(sky_side, sky_top, 0.55) * 0.7, sky_top * 1.35, hb) + ground * (1.0 - hb) * 0.8 + glow * (1.0 - hb) * 0.9;
		// deep inside thick cloud the sky light is used up too: cores and undersides darken toward a cool slate
		float deep = 1.0 - exp(-od * sigma_k * 0.45);
		amb *= mix(1.0, 0.45, deep) * mix(0.75, 1.0, hb);
		// sky-light occlusion: cloud above and toward the open sky darkens a point's ambient (folds, undersides)
		float oa = max(vdens(p + vec3(0.0, 90.0, 0.0), false), 0.0) * 90.0 + max(vdens(p + vec3(0.0, 300.0, 0.0), false), 0.0) * 210.0
			+ max(vdens(p - dir * 120.0, false), 0.0) * 120.0;
		amb *= mix(0.35, 1.0, exp(-oa * sigma_k * 0.5));
		amb = mix(amb, amb * vec3(0.86, 0.9, 1.12), deep * 0.6);
		// flat bases blue-grey, lit by the sky rather than darkened to slate (with the sun up)
		float gl = dot(amb, vec3(0.2126, 0.7152, 0.0722));
		amb = mix(amb, gl * vec3(0.88, 0.94, 1.12) * 1.3, (1.0 - hb) * 0.75 * smoothstep(0.1, 0.45, sun_dir.y));
		vec3 s = light_col * sun_e * powder * 1.3 * (1.0 + 0.25 * h) + amb;
		// seen from inside a thick deck the light comes from every side, scattered many times: grey-white
		float gl2 = dot(amb, vec3(0.3, 0.59, 0.11));
		vec3 inside = vec3(gl2) * 1.6 + light_col * (0.35 + 0.35 * phase_f) * exp(-od * sigma_k * 0.06);
		s = mix(s, max(s, inside), deep * 0.85);
		// under a full deck the dense parts are darker, the thin ones brighter
		s *= mix(1.0, 1.35 - 0.6 * clamp(d, 0.0, 1.0), smoothstep(0.6, 0.9, cloud_state.z));
		// aerial perspective, thicker toward the horizon
		s = mix(s, haze_col, clamp(1.0 - exp(-t / 36000.0) + (1.0 - smoothstep(0.0, 0.12, abs(dir.y))) * 0.25, 0.0, 0.92));
		// far away a step is longer than a cloud edge is thick: softer there, so samples do not flicker
		float sigma = d * sigma_k * mix(1.0, 0.45, smoothstep(150.0, 450.0, step_len));
		float ab = exp(-sigma * seg);
		light += trans * (1.0 - ab) * s;
		trans *= ab;
		if (trans < 0.015) break;
	}
	return vec4(light, 1.0 - trans);
}

// While the camera is at or near the cloud base, clouds_near.gdshader draws the sky's pixels too (one pass at full
// resolution, no seam between the two along the islands' outlines); faded over ~300 m of height.
float clouds_one_pass_k() {
	if (cloud_state.z < 0.001) return 0.0;
	return (1.0 - smoothstep(0.0, 300.0, cloud_more.w)) * smoothstep(-600.0, -300.0, VTOP);
}

// The cloud volume seen from anywhere (below, inside, above) out to t_far (the scene's depth; unlimited in the sky).
// Steps start at 20 m, so a cloud around the camera is fog.
vec4 volumetric_v2(vec3 dir, float t_far, float jitter, int max_steps, vec3 sun_col, float day, float coverage, float storm) {
	if (coverage < 0.001) return vec4(0.0);
	float vtop = VTOP, vlow = VLOW;
	float t0, t1;
	if (abs(dir.y) < 1e-4) {
		if (vlow > 0.0 || vtop < 0.0) return vec4(0.0);
		t0 = 0.0; t1 = 50000.0;
	} else {
		float ta = vlow / dir.y, tb = vtop / dir.y;
		t0 = max(min(ta, tb), 0.0); t1 = max(ta, tb);
	}
	t1 = min(min(t1, 50000.0), t_far);
	if (t0 >= t1) return vec4(0.0);
	vec4 r = cloud_march(dir, t0, t1, jitter, max_steps, 20.0, sun_col, day, storm);
	if (vlow > 0.0) r *= smoothstep(0.005, 0.04, dir.y);   // under the deck: fade the 50 km rays at the horizon
	return r;
}

// Interleaved gradient noise (Jimenez 2014): an even, fine-grained pattern of ray offsets (still: no TAA here).
float cloud_jitter(vec2 frag) { return fract(52.9829189 * fract(dot(frag, vec2(0.06711056, 0.00583715)))); }
