// Pools of light on the ground (stage R8): in front of lit doors, around fires, under torches.
// Drawn in the ground layer after roads and footprints, so everything standing on the ground nearer
// the camera covers them. A pool lights the ground under it: it adds ground colour × light, the
// ground colour read from the baked ground texture (snow mixed in as the land shader does on
// average) — only the pool's own pixels are touched, nothing is copied from the screen.
// Unshaded: the world is multiplied by the ambient, so ground × ambient + ground × light.
//
// Vertex colour: rgb = light (colour × strength) / 2, alpha = (round(flicker × 15) + phase × 0.9) / 16.
// UV: −1..1 across the pool.
shader_type canvas_item;
render_mode blend_add, unshaded;

uniform sampler2D ground : filter_linear_mipmap, repeat_disable;
uniform vec2 world_size = vec2(512.0, 512.0);
uniform float px_per_metre = 4.0;
uniform float snow = 0.0;
uniform vec4 snow_colour : source_color = vec4(0.93, 0.95, 0.98, 1.0);
global uniform float light_glow;

// The weather on the ground (stage R10e, WeatherView): x = how damp the surface is, y = rain falling
// now, z = how full the puddles are, w = clock in seconds that stands still on pause.
global uniform vec4 weather;

varying vec2 world;

void vertex() {
	world = VERTEX / px_per_metre;
}

void fragment() {
	float r = length(UV);
	if (r >= 1.0) discard;
	float fall = 1.0 - r * r;
	fall *= fall;
	float code = COLOR.a * 16.0;
	float flicker = floor(code + 0.02) / 15.0;
	float phase = fract(code + 0.02) * 6.98;
	float f = 1.0 - flicker + flicker * (0.6 + 0.4 * sin(TIME * 7.3 + phase) * sin(TIME * 2.9 + phase * 3.0));
	vec3 g = texture(ground, world / world_size).rgb;
	g = mix(g, snow_colour.rgb, smoothstep(0.05, 0.6, snow));
	// Wet ground throws more of the light back.
	g *= 1.0 + 0.45 * weather.x;
	COLOR = vec4(g * COLOR.rgb * 2.0 * fall * f * light_glow, 1.0);
}
