shader_type canvas_item;

// Warm vignette: darkens the screen edges so the eye lands on the pizza.
uniform float strength : hint_range(0.0, 1.0) = 0.45;
uniform vec3 tint : source_color = vec3(0.16, 0.09, 0.07);
uniform float inner = 0.35;
uniform float outer = 0.95;

void fragment() {
	vec2 d = (UV - 0.5) * vec2(1.25, 1.0);
	float v = smoothstep(inner, outer, length(d) * 1.4);
	COLOR = vec4(tint, v * strength);
}
