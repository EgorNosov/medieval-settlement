// Smoke of a burning hearth (stage R8): a soft column of puffs rising from a chimney and drifting
// with the wind, thinning as it climbs. By night its foot glows warm from the fire below (not
// darkened by the scene light). Drawn only over houses whose hearth burns (simulation: firewood).
//
// UV: x −1..1 across, y 0 at the chimney top .. 1 at the top of the column. Vertex colour alpha: phase.
shader_type canvas_item;

uniform vec4 smoke_colour : source_color = vec4(0.66, 0.64, 0.62, 1.0);
uniform vec4 ember_colour : source_color = vec4(1.0, 0.6, 0.29, 1.0);
global uniform vec4 scene_ambient;
global uniform float light_glow;
// The wind of the weather (stage R10d): x = lean on the screen, right is positive.
global uniform vec4 wind;
uniform float rise = 28.0; // height of the column, pixels

void vertex() {
	// Wind blows the column over: sideways, and lower the harder it blows.
	VERTEX.x += wind.x * UV.y * rise * 1.1;
	VERTEX.y += abs(wind.x) * UV.y * rise * 0.4;
}

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

void fragment() {
	float phase = COLOR.a * 17.0;
	float y = UV.y;
	float t = TIME * 0.35 + phase;
	// The column bends with the wind and widens as it rises.
	float centre = y * y * clamp(wind.x * 1.6, -0.45, 0.45) + sin(y * 4.0 - TIME * 0.8 + phase) * 0.08 * y;
	float width = 0.18 + 0.55 * y;
	float across = abs(UV.x - centre) / width;
	float puffs = noise(vec2(UV.x * 2.5 + phase, y * 5.0 - t * 3.0)) * 0.65 + noise(vec2(UV.x * 5.0, y * 9.0 - t * 5.0)) * 0.35;
	float body = (1.0 - smoothstep(0.35, 1.0, across)) * smoothstep(0.0, 0.06, y) * (1.0 - smoothstep(0.45, 1.0, y));
	float a = body * smoothstep(0.2, 0.65, puffs) * 0.8;
	vec3 c = smoke_colour.rgb * (0.85 + 0.25 * puffs);
	// Glow of the fire below, at the foot of the column, by night only.
	float ember = (1.0 - smoothstep(0.0, 0.25, y)) * light_glow;
	c = mix(c, ember_colour.rgb / max(scene_ambient.rgb, vec3(0.05)), ember * 0.55);
	COLOR = vec4(c, a);
}
