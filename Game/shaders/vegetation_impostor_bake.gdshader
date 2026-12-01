// Impostor baking (D34, Baltic Drive's ImpostorBake): draws a tree unlit into one impostor view — its colour
// (mode 0) or its world-space normal (mode 1; leaves: bent out of the crown as in vegetation_leaves, so the impostor
// shades like the 3D crown). The viewport output is converted from linear to sRGB, so the normal is written through
// the inverse conversion and arrives as the plain encoded value n * 0.5 + 0.5.
shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled;

uniform sampler2D albedo_tex : source_color, filter_nearest_mipmap, repeat_enable;
uniform bool foliage = false;
uniform bool use_vertex_color = false;
uniform float alpha_cutoff = 0.39;
uniform vec3 crown_centre = vec3(0.0, 6.0, 0.0);
uniform vec3 crown_extent = vec3(3.0);
uniform int mode = 0;

varying vec3 v_world_n;
varying vec3 v_crown;

void vertex() {
	vec3 n = NORMAL;
	v_crown = vec3(1.0);
	if (foliage) {
		vec3 ext = max(crown_extent, vec3(0.2));
		v_crown = (VERTEX - crown_centre) / ext;
		vec3 out_dir = normalize(((VERTEX - crown_centre) / ext) / ext);
		n = normalize(mix(n, out_dir, 0.7));
	}
	v_world_n = normalize((MODEL_MATRIX * vec4(n, 0.0)).xyz);
}

void fragment() {
	vec4 c = texture(albedo_tex, UV);
	if (use_vertex_color) c.rgb *= COLOR.rgb;
	if (foliage) {
		ALPHA = c.a; ALPHA_SCISSOR_THRESHOLD = alpha_cutoff;
		// the 3D leaves' crown shade (vegetation.gdshaderinc), baked in: the impostor has no inside to shade
		float ao = mix(0.5, 1.0, smoothstep(0.1, 0.95, length(v_crown))) * mix(0.72, 1.0, smoothstep(-0.7, 0.35, v_crown.y));
		c.rgb *= mix(0.85, 1.0, ao) * mix(0.62, 1.0, ao);
	}
	if (mode == 0) {
		ALBEDO = c.rgb;
	} else {
		vec3 n = normalize(v_world_n);
		if (!foliage && !FRONT_FACING) n = -n;
		vec3 e = clamp(n * 0.5 + 0.5, 0.0, 1.0);
		ALBEDO = mix(e / 12.92, pow((e + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), e));
	}
}
