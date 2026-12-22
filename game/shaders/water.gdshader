// Animated light on the water, drawn over the baked ground in the ground layer.
// TEXTURE (data, linear): R, G = river flow (0.5 = still), B = depth 0..1, A = water share.
// Still water gets slow drifting ripples and glints; rivers get streaks that run with the current.
shader_type canvas_item;

uniform sampler2D noise : repeat_enable, filter_linear_mipmap;
uniform vec2 world_size = vec2(512.0, 512.0);
uniform float speed = 1.0;
uniform vec4 highlight : source_color = vec4(0.86, 0.95, 1.0, 1.0);
uniform float ripple_strength = 0.13;
uniform float current_strength = 0.2;
// Seasons (R7): the climate's ice cover and snow; where a spot freezes (the rule shared with
// terrain_detail.gdshader and Settlement.Presentation.Seasons.IceLook) the motion stops and only
// a faint sheen stays, dimmer under snow.
uniform float ice = 0.0;
uniform float ice_deep = 0.85;
uniform float ice_current = 0.7;
uniform float snow = 0.0;
// The weather on the ground (stage R10e, WeatherView): x = how damp the surface is, y = rain falling
// now, z = how full the puddles are, w = clock in seconds that stands still on pause.
global uniform vec4 weather;
// Night (stage R8): the moon's path, a band of glitter down the screen (the moon is far away, so
// its path follows the eye), and brighter glints; not dimmed by the scene light.
global uniform float light_moon;
global uniform vec4 scene_ambient;


// Rings of raindrops on standing water: w in metres on the ground.
float rain_ring(vec2 w, float t) {
	vec2 cell = floor(w);
	float h = fract(sin(dot(mod(cell, 512.0), vec2(127.1, 311.7))) * 43758.5453);
	float run = t * 1.1 + h * 7.0;
	float age = fract(run);
	vec2 at = fract(sin(vec2(dot(mod(cell, 512.0), vec2(269.5, 183.3)), dot(mod(cell, 512.0), vec2(113.5, 271.9))) + mod(floor(run), 64.0) * 1.7) * 43758.5453);
	float d = length(fract(w) - 0.3 - 0.4 * at);
	return (1.0 - smoothstep(0.02, 0.07, abs(d - age * 0.28))) * (1.0 - age) * step(h * 0.9, weather.y);
}

// Seen only close up: from afar a ring is smaller than a pixel.
float rain_rings(vec2 w) {
	float near = 1.0 - smoothstep(0.12, 0.3, fwidth(w.x) + fwidth(w.y));
	if (weather.y < 0.02 || near <= 0.0) return 0.0;
	return near * max(rain_ring(w * 1.1, weather.w), rain_ring(w * 1.6 + 37.3, weather.w * 1.13 + 0.5));
}

void fragment() {
	vec4 d = texture(TEXTURE, UV);
	if (d.a < 0.004) {
		discard;
	}
	vec2 w = UV * world_size;
	vec2 flow = d.rg * 2.0 - 1.0;
	float current = clamp(length(flow) * 1.4 - 0.15, 0.0, 1.0);
	float shallow = 1.0 - d.b;
	float frozen = ice > 0.0 ? smoothstep(0.0, 1.0, clamp((ice * 1.15 - d.b * ice_deep - current * ice_current - 0.05) / 0.08, 0.0, 1.0)) : 0.0;
	float t = TIME * speed;

	// Still water: two ripple layers drifting against each other, sharper glints where both peak.
	float r1 = texture(noise, w * 0.045 + vec2(t * 0.011, t * 0.007)).r;
	float r2 = texture(noise, w * 0.09 - vec2(t * 0.009, -t * 0.013)).r;
	float ripple = smoothstep(0.56, 0.78, r1 * 0.55 + r2 * 0.45);
	float glint = smoothstep(0.83, 0.93, r1 * r2 * 1.6);
	float still = (ripple * 0.7 + glint) * ripple_strength * (0.55 + 0.45 * shallow);

	// River: noise stretched along the flow and scrolled with it.
	vec2 dir = length(flow) > 0.02 ? normalize(flow) : vec2(1.0, 0.0);
	vec2 side = vec2(-dir.y, dir.x);
	vec2 q = vec2(dot(w, dir) * 0.03, dot(w, side) * 0.16);
	float s1 = texture(noise, q - vec2(t * 0.07, 0.0)).r;
	float s2 = texture(noise, q * vec2(1.9, 1.4) + vec2(-t * 0.12, 0.37)).r;
	float streak = smoothstep(0.6, 0.85, s1 * 0.6 + s2 * 0.4) * (0.7 + 0.3 * ripple);
	float river = streak * current_strength;

	float amount = mix(still, river, current);
	// The shallow rim reads lighter (sand shows through); deep water stays calm and dark.
	amount += shallow * shallow * 0.05;
	// Rain breaks up the glints into rings; from afar it only dulls and roughens the water.
	if (weather.y > 0.02) {
		amount = mix(amount, amount * 0.6 + 0.05, weather.y) + rain_rings(w) * 0.32 * (1.0 - frozen);
	}
	vec3 colour = highlight.rgb;
	if (frozen > 0.0) {
		// Ice: still, with long faint cracks and a sheen; snow hides most of it.
		float r0 = texture(noise, w * 0.045).r;
		float crack = 1.0 - smoothstep(0.0, 0.025, abs(texture(noise, w * 0.06 + 4.0).r - 0.5));
		float sheen = (0.1 + 0.08 * r0 + crack * 0.12) * (1.0 - snow * 0.85);
		colour = mix(highlight.rgb, vec3(0.9, 0.95, 0.98), frozen);
		amount = mix(amount, sheen, frozen);
	}
	if (light_moon > 0.01 && frozen < 0.999) {
		float band = exp(-pow((SCREEN_UV.x - 0.62) / 0.07, 2.0));
		float sparkle = smoothstep(0.5, 0.78, r1 * 0.5 + r2 * 0.5);
		float moon = light_moon * (1.0 - frozen) * (band * (0.08 + 0.55 * sparkle) + glint * 0.3);
		vec3 moonlight = vec3(0.86, 0.91, 1.0) / max(scene_ambient.rgb, vec3(0.05));
		float total = clamp(amount, 0.0, 1.0) + moon;
		colour = mix(colour, moonlight, moon / max(total, 0.001));
		amount = total;
	}
	COLOR = vec4(colour, clamp(amount, 0.0, 1.0) * d.a);
}
