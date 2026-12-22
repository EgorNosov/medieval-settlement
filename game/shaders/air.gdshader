// Shadows of drifting clouds and fog (stage R10e) over the view: a coarse grid of vertices that
// AirView keeps over the screen. Clouds and fog are large, so their noise is worked out per vertex
// and only blended per pixel: a full screen of it costs one cheap pass. Anchored to the ground
// (world metres), so it stays where it is as the camera moves, and ends with the map.
// Drawn twice: `low` on the ground under everything that stands (fog only), and over everything.
shader_type canvas_item;
render_mode blend_premul_alpha;

uniform float px_per_metre = 4.0;
uniform vec2 world_size = vec2(512.0, 512.0);
uniform sampler2D damp : filter_linear, repeat_disable; // R: water and marsh around here, blurred
uniform bool low = false;
uniform float thickness = 0.4;
uniform float cloud_shadow = 0.3;
uniform float moonlit = 0.13; // shadows this weak are the night's: too faint to draw clouds' (AirView.Moonlit)
uniform vec4 fog_colour : source_color = vec4(0.87, 0.9, 0.92, 1.0);
global uniform float light_shadow;
// xy = how far clouds and fog have drifted (metres), z = single clouds 0..1, w = fog 0..1.
global uniform vec4 clouds;

varying vec2 v_world;
varying vec2 v_air; // x = shade, y = fog

float hash(vec2 p) { return fract(sin(dot(mod(p, 64.0), vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

void vertex() {
	vec2 canvas = (MODEL_MATRIX * vec4(VERTEX, 0.0, 1.0)).xy / px_per_metre;
	v_world = vec2(canvas.y + canvas.x * 0.5, canvas.y - canvas.x * 0.5);
	v_air = vec2(0.0);
	// The scales divide the wrap of the drift (3520 m), so nothing jumps when it wraps.
	vec2 p = v_world - clouds.xy;
	if (!low && clouds.z > 0.0) {
		float n = noise(p / 55.0) * 0.65 + noise(p / 27.5 + 11.0) * 0.35;
		v_air.x = smoothstep(0.5, 0.68, n) * clouds.z * cloud_shadow * max(light_shadow - moonlit, 0.0) / (1.0 - moonlit);
	}
	if (clouds.w > 0.0) {
		float n = noise(p / 27.5 + 5.0) * 0.6 + noise((p - clouds.xy) / 13.75) * 0.4;
		float hollow = textureLod(damp, v_world / world_size, 0.0).r;
		v_air.y = clamp(clouds.w * thickness * (0.2 + 1.1 * n + 0.5 * hollow), 0.0, low ? 0.92 : 0.6);
	}
}

void fragment() {
	// The fog spills a little over the map's edge; a cloud's shadow ends with the ground.
	vec2 past = max(-v_world, v_world - world_size);
	float out_ = max(past.x, past.y);
	float fog = v_air.y * (1.0 - smoothstep(-2.0, 7.0, out_));
	float shade = v_air.x * (1.0 - smoothstep(-0.5, 0.5, out_));
	COLOR = vec4(fog_colour.rgb * fog, 1.0 - (1.0 - shade) * (1.0 - fog));
}
