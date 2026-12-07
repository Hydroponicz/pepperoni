shader_type spatial;
render_mode cull_back;

#include "res://shaders/cozy_light.gdshaderinc"
#include "res://shaders/cozy_noise.gdshaderinc"

// Sauce amount in mm, written by SauceLayer.cs into a float texture over the pizza grid.
uniform sampler2D sauce_map : filter_linear, repeat_disable;
uniform float paint_extent = 0.22;
uniform float film_mm = 0.6;
uniform float bake : hint_range(0.0, 1.0) = 0.0;

uniform vec3 raw_dough : source_color = vec3(0.90, 0.79, 0.62);
uniform vec3 baked_dough : source_color = vec3(0.86, 0.55, 0.26);
uniform vec3 char_color : source_color = vec3(0.24, 0.13, 0.08);
uniform vec3 sauce_raw : source_color = vec3(0.72, 0.12, 0.06);
uniform vec3 sauce_baked : source_color = vec3(0.52, 0.09, 0.04);
uniform float flour_dust : hint_range(0.0, 1.0) = 0.2;

varying vec2 local_xz;
varying float top_face; // COLOR.r: 1 on the top surface, 0 on the rim
varying float crust;    // COLOR.g: 0 in the middle, 1 at the edge

vec2 sauce_uv(vec2 xz) {
	return xz / (2.0 * paint_extent) + 0.5;
}

void vertex() {
	local_xz = VERTEX.xz;
	top_face = COLOR.r;
	crust = COLOR.g;
	float s = textureLod(sauce_map, sauce_uv(VERTEX.xz), 0.0).r;
	VERTEX.y += top_face * s * 0.001 * (1.0 - 0.35 * bake); // sauce has thickness; reduces in the oven
}

void fragment() {
	float s = texture(sauce_map, sauce_uv(local_xz)).r;
	float n = vnoise(local_xz * 180.0);
	float cov = smoothstep(film_mm * 0.25, film_mm * 0.9, s + (n - 0.5) * 0.25) * top_face;

	float b = bake;
	vec3 dough = mix(raw_dough, baked_dough, smoothstep(0.0, 0.9, b) * (0.55 + 0.45 * crust));
	// Leopard spotting on the crust near the end of the bake.
	float spots = smoothstep(0.70, 0.80, vnoise(local_xz * 90.0 + 7.0)) * crust * smoothstep(0.6, 1.0, b);
	dough = mix(dough, char_color, spots * 0.85);
	// Flour dusting on raw dough.
	dough = mix(dough, vec3(1.0), flour_dust * (1.0 - b) * smoothstep(0.6, 0.9, vnoise(local_xz * 300.0)) * 0.5);

	vec3 sauce = mix(sauce_raw, sauce_baked, b) * (0.9 + 0.2 * vnoise(local_xz * 120.0));
	sauce = mix(sauce, char_color, smoothstep(0.85, 1.0, b) * smoothstep(0.75, 0.85, n) * 0.4);

	ALBEDO = mix(dough, sauce, cov);
	ROUGHNESS = mix(0.85, mix(0.3, 0.45, b), cov);
}
