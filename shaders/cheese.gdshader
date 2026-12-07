shader_type spatial;

#include "res://shaders/cozy_light.gdshaderinc"

// Per-shred colour comes from the MultiMesh instance colour; alpha = melt amount.
void fragment() {
	ALBEDO = COLOR.rgb;
	ROUGHNESS = mix(0.8, 0.3, COLOR.a);
}
