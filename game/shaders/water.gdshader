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
// Season hook (R7): 1 = frozen (no motion, pale ice sheen).
uniform float ice = 0.0;

void fragment() {
	vec4 d = texture(TEXTURE, UV);
	if (d.a < 0.004) {
		discard;
	}
	vec2 w = UV * world_size;
	float t = TIME * speed * (1.0 - ice);
	vec2 flow = d.rg * 2.0 - 1.0;
	float current = clamp(length(flow) * 1.4 - 0.15, 0.0, 1.0);
	float shallow = 1.0 - d.b;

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
	vec3 colour = mix(highlight.rgb, vec3(0.88, 0.94, 0.97), ice);
	amount = mix(amount, 0.18 + 0.05 * r1, ice);
	COLOR = vec4(colour, clamp(amount, 0.0, 1.0) * d.a);
}
