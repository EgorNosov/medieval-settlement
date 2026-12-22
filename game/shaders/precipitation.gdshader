// Rain and snow (stage R10d): a fixed set of small quads on a screen layer over the world. Every quad
// waits at its own place of a box a little larger than the screen (VERTEX: 0..1 of the box, the same
// for all four corners) and is moved with its depth layer by `shift`, which PrecipitationView adds up
// from the fall, the wind and the camera, so it falls through the world and not with the camera.
// Only the drops' own pixels are painted.
// UV: corner −1..1. Vertex colour: r = depth layer (0, 0.5, 1), g = rank 0..1 (only ranks below
// `amount` fall), b = phase.
shader_type canvas_item;
render_mode unshaded;

uniform vec2 box = vec2(1760.0, 1060.0);
uniform float margin = 80.0;
uniform vec2 shift[3];
uniform vec2 fall = vec2(0.0, 1.0); // direction on the screen, normalised
uniform float amount = 0.0;
uniform float size = 24.0; // rain: length of a streak; snow: radius of a flake; pixels
uniform float stretch = 1.0; // snow: how many times longer than wide a flake looks
uniform bool snow = false;
uniform float clock = 0.0; // seconds, stands still on pause
uniform vec4 colour : source_color = vec4(1.0);
global uniform vec4 scene_ambient;
// The opened room (stage R11b): centre and half size on the screen; nothing falls inside.
uniform vec4 room = vec4(0.0, 0.0, 1.0, 1.0);
uniform float room_open = 0.0;

varying flat float v_alpha;

void vertex() {
	int layer = int(COLOR.r * 2.0 + 0.5);
	float near = 0.6 + 0.25 * float(layer); // far drops are smaller and fainter
	float phase = COLOR.b * 6.2831;
	vec2 p = mod(VERTEX * box + shift[layer], box) - vec2(margin);
	v_alpha = near * smoothstep(0.0, 0.08, amount - COLOR.g);
	if (room_open > 0.0) v_alpha *= 1.0 - room_open * (1.0 - smoothstep(0.85, 1.05, length((p - room.xy) / room.zw)));
	if (COLOR.g >= amount) {
		VERTEX = vec2(-1000.0);
	} else if (snow) {
		p += vec2(sin(clock * 1.1 + phase), 0.4 * cos(clock * 1.7 + phase * 3.0)) * 7.0 * near;
		// Driven snow blurs into short streaks.
		vec2 across = vec2(-fall.y, fall.x);
		VERTEX = p + (across * UV.x + fall * UV.y * stretch) * size * near * (0.7 + 0.6 * COLOR.b);
	} else {
		vec2 across = vec2(-fall.y, fall.x);
		VERTEX = p + fall * UV.y * 0.5 * size * near * (0.7 + 0.6 * COLOR.b) + across * UV.x * 0.9 * near;
	}
}

void fragment() {
	float a = snow ? 1.0 - smoothstep(0.45, 1.0, length(UV)) : (1.0 - abs(UV.x)) * (0.35 + 0.65 * smoothstep(-1.0, 0.6, UV.y));
	// Lit by the scene's light, a little brighter than the ground behind.
	COLOR = vec4(colour.rgb * mix(scene_ambient.rgb, vec3(1.0), 0.12), colour.a * a * v_alpha);
}
