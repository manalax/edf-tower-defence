// Swarm vertex-animation shader (F2.2, ARCHITECTURE §4.3).
// VAT layout (see scripts/tools/bake_skitter_vat.gd): RGBAH texture, width = vertex count,
// rows 0..F-1 = position offsets (animated - rest), rows F..2F-1 = animated normals. UV2.x = vertex index.
// INSTANCE_CUSTOM: r = clip (0 = walk; reserved), g = phase 0..1, b = hit flash 0..1 (F2.5), a = tint -1..1.
// Runs in the shadow pass too, so shadows animate.
shader_type spatial;
render_mode cull_back, depth_draw_opaque;

uniform sampler2D vat_texture : filter_nearest, repeat_disable;
uniform int frame_count = 24;
uniform vec3 eye_color : source_color = vec3(1.0, 0.5, 0.15);
uniform float eye_energy = 4.0;
uniform float tint_strength = 0.08;
// Corpses (F2.5): darkened albedo.
uniform float darken = 1.0;

varying float v_tint;
varying float v_flash;

void vertex() {
	int vid = int(UV2.x + 0.5);
	float f = fract(INSTANCE_CUSTOM.g) * float(frame_count);
	int f0 = int(floor(f)) % frame_count;
	int f1 = (f0 + 1) % frame_count;
	float t = fract(f);
	VERTEX += mix(texelFetch(vat_texture, ivec2(vid, f0), 0).xyz, texelFetch(vat_texture, ivec2(vid, f1), 0).xyz, t);
	NORMAL = normalize(mix(texelFetch(vat_texture, ivec2(vid, frame_count + f0), 0).xyz,
		texelFetch(vat_texture, ivec2(vid, frame_count + f1), 0).xyz, t));
	v_tint = INSTANCE_CUSTOM.a;
	v_flash = INSTANCE_CUSTOM.b;
}

void fragment() {
	// Vertex colours are authored in sRGB; lighting needs linear.
	vec3 base = pow(COLOR.rgb, vec3(2.2)) * (1.0 + tint_strength * v_tint) * darken;
	ALBEDO = mix(base, vec3(1.0), clamp(v_flash, 0.0, 1.0));
	EMISSION = eye_color * COLOR.a * eye_energy;
	ROUGHNESS = 0.8;
}
