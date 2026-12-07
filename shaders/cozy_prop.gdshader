shader_type spatial;

// Used for every topping and prop, Meshy assets included (ToppingFactory swaps
// it in and keeps the asset's own albedo texture).

#include "res://shaders/cozy_light.gdshaderinc"
#include "res://shaders/cozy_noise.gdshaderinc"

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

// Procedural surface detail, so props aren't flat blocks of colour (no textures needed).
uniform float variation : hint_range(0.0, 0.5) = 0.06;  // soft painterly blotches
uniform float grain_strength : hint_range(0.0, 1.0) = 0.0; // wood grain, 0 = off
uniform float grain_scale = 60.0;                       // rings per meter, roughly
uniform vec2 grain_dir = vec2(1.0, 0.0);                // grain direction in the object's XZ plane

varying vec3 obj_pos;

void vertex() {
	obj_pos = VERTEX;
	float r = length(VERTEX.xz - cup_center) / max(cup_radius, 0.00001);
	VERTEX.y += cup_strength * bake * r * r * cup_radius;
}

void fragment() {
	vec4 c = texture(albedo_tex, UV) * albedo_color;
	float grey = dot(c.rgb, vec3(0.299, 0.587, 0.114));
	vec3 col = mix(vec3(grey), c.rgb, saturation);
	col *= 1.0 + variation * (vnoise(obj_pos.xz * 25.0 + obj_pos.y * 7.0) - 0.5) * 2.0;
	if (grain_strength > 0.0) {
		vec2 d = normalize(grain_dir);
		float along = dot(obj_pos.xz, d);
		float across = dot(obj_pos.xz, vec2(-d.y, d.x));
		// Stretched noise warps the stripes into soft, hand-painted wood grain.
		float warp = vnoise(vec2(along * grain_scale * 0.08, across * grain_scale * 0.5)) * 2.5;
		float rings = fract(across * grain_scale + warp);
		float stripe = smoothstep(0.0, 0.25, rings) * (1.0 - smoothstep(0.55, 1.0, rings));
		col *= 1.0 - grain_strength * 0.22 * (1.0 - stripe);
	}
	col = mix(col, col * bake_tint * 1.4, bake * bake_tint_amount);
	ALBEDO = col;
	// Baked pepperoni gets a little pool of shiny grease.
	ROUGHNESS = mix(roughness, 0.3, clamp(bake * cup_strength * 2.5, 0.0, 1.0));
}
