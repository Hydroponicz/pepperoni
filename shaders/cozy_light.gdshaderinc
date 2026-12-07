// Shared soft-toon lighting. Every surface in the game (procedural dough,
// cheese, and every Meshy asset via cozy_prop.gdshader) uses this, which is
// what keeps AI-generated assets looking like they belong to one world.

uniform float toon_softness : hint_range(0.0, 0.5) = 0.12;
uniform float toon_mid_band : hint_range(0.0, 1.0) = 0.45;
uniform float rim_strength : hint_range(0.0, 1.0) = 0.05;
uniform float spec_strength : hint_range(0.0, 2.0) = 0.6;

void light() {
	float ndl = dot(NORMAL, LIGHT);
	// Two soft bands: lit / half-lit. Ambient (set in the WorldEnvironment) fills the rest.
	float lit = smoothstep(-toon_softness, toon_softness, ndl);
	float mid = smoothstep(0.45 - toon_softness, 0.45 + toon_softness, ndl);
	float ramp = lit * ((1.0 - toon_mid_band) + toon_mid_band * mid);
	DIFFUSE_LIGHT += ramp * ATTENUATION * LIGHT_COLOR / PI;

	// Soft rim so small toppings pop against the pizza.
	float rim = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0) * lit;
	DIFFUSE_LIGHT += rim * rim_strength * ATTENUATION * LIGHT_COLOR / PI;

	// Toon specular blob, only on glossy things (sauce, melted cheese, grease).
	vec3 h = normalize(LIGHT + VIEW);
	float gloss = 1.0 - ROUGHNESS;
	float spec = pow(max(dot(NORMAL, h), 0.0), mix(8.0, 96.0, gloss));
	spec = smoothstep(0.5 - toon_softness, 0.5 + toon_softness, spec) * gloss;
	SPECULAR_LIGHT += spec * spec_strength * ATTENUATION * LIGHT_COLOR / PI;
}
