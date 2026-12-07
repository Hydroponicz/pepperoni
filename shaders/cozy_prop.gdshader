shader_type spatial;

// Used for every topping and prop, Meshy assets included (ToppingFactory swaps
// it in and keeps the asset's own albedo texture).

#include "res://shaders/cozy_light.gdshaderinc"

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, hint_default_white;
uniform vec4 albedo_color : source_color = vec4(1.0);
uniform float roughness : hint_range(0.0, 1.0) = 0.75;
uniform float saturation : hint_range(0.0, 2.0) = 1.0; // pull loud Meshy textures toward the palette

// Pepperoni cupping: the rim lifts as it bakes (mesh-local units).
uniform float cup_strength = 0.0;
uniform vec2 cup_center = vec2(0.0);
uniform float cup_radius = 0.02;

uniform vec3 bake_tint : source_color = vec3(0.62, 0.36, 0.22);
uniform float bake_tint_amount : hint_range(0.0, 1.0) = 0.3;
instance uniform float bake = 0.0;

void vertex() {
	float r = length(VERTEX.xz - cup_center) / max(cup_radius, 0.00001);
	VERTEX.y += cup_strength * bake * r * r * cup_radius;
}

void fragment() {
	vec4 c = texture(albedo_tex, UV) * albedo_color;
	float grey = dot(c.rgb, vec3(0.299, 0.587, 0.114));
	vec3 col = mix(vec3(grey), c.rgb, saturation);
	col = mix(col, col * bake_tint * 1.4, bake * bake_tint_amount);
	ALBEDO = col;
	// Baked pepperoni gets a little pool of shiny grease.
	ROUGHNESS = mix(roughness, 0.3, clamp(bake * cup_strength * 2.5, 0.0, 1.0));
}
