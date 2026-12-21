// Stars in the night sky around the diorama (stage R8): small quads drawn on a canvas layer behind
// the world, so only the empty sky shows them and the scene light does not dim them. Each twinkles
// at its own pace (vertex colour: rgb = brightness, alpha = phase); light_stars fades them in at dusk.
// UV: −1..1 across the star.
shader_type canvas_item;

global uniform float light_stars;

void fragment() {
	float d = length(UV);
	float phase = COLOR.a * 6.2831;
	float twinkle = 0.65 + 0.35 * sin(TIME * (0.8 + COLOR.a * 2.5) + phase * 7.0);
	float glow = 1.0 - smoothstep(0.15, 1.0, d);
	COLOR = vec4(vec3(0.88, 0.92, 1.0), glow * glow * twinkle * COLOR.r * light_stars);
}
