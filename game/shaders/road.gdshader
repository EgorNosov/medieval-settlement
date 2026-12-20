// Road surface. Per vertex: UV.x runs across the strip (0 centre, ±1 outer edge of the soft margin),
// COLOR.r = paving share (1 cobbles, 0 dirt), COLOR.g = 1 on junction squares (no wheel ruts),
// COLOR.b = |UV.x| where the road proper ends and the soft margin starts.
// Cobbles appear stone by stone as paving rises, so the switch to dirt is gradual and ragged.
shader_type canvas_item;

uniform float px_per_metre = 4.0;
uniform float cobble_size = 0.45;
uniform vec3 dirt_color : source_color = vec3(0.6, 0.48, 0.32);
uniform vec3 dirt_dark : source_color = vec3(0.5, 0.38, 0.26);
uniform vec3 rut_color : source_color = vec3(0.42, 0.32, 0.21);
uniform vec3 cobble_light : source_color = vec3(0.72, 0.69, 0.63);
uniform vec3 cobble_dark : source_color = vec3(0.52, 0.49, 0.42);
uniform vec3 mortar_color : source_color = vec3(0.37, 0.34, 0.29);
// Seasons (stage R7): snow cover 0..1 and its two shades. Traffic keeps the ruts and the middle
// of the road showing through; the thaw leaves the dirt wet and dark.
uniform float snow = 0.0;
uniform float wet = 0.0;
uniform vec3 snow_light : source_color = vec3(0.93, 0.95, 0.97);
uniform vec3 snow_shade : source_color = vec3(0.72, 0.77, 0.84);

varying vec2 world;

vec2 hash2(vec2 p) {
	p = mod(p, 4096.0);
	return fract(sin(vec2(dot(p, vec2(127.1, 311.7)), dot(p, vec2(269.5, 183.3)))) * 43758.5453);
}

float value_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = hash2(i).x;
	float b = hash2(i + vec2(1.0, 0.0)).x;
	float c = hash2(i + vec2(0.0, 1.0)).x;
	float d = hash2(i + vec2(1.0, 1.0)).x;
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

// x: distance to the nearest cell border, y/z: two random values of the nearest cell.
vec3 voronoi(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	float d1 = 8.0;
	float d2 = 8.0;
	vec2 id = vec2(0.0);
	for (int y = -1; y <= 1; y++)
	for (int x = -1; x <= 1; x++) {
		vec2 g = vec2(float(x), float(y));
		vec2 o = 0.15 + 0.7 * hash2(i + g);
		float d = length(g + o - f);
		if (d < d1) { d2 = d1; d1 = d; id = i + g; }
		else if (d < d2) { d2 = d; }
	}
	vec2 h = hash2(id + 31.7);
	return vec3(d2 - d1, h.x, h.y);
}

void vertex() {
	world = VERTEX / px_per_metre;
}

void fragment() {
	float across = abs(UV.x);
	float paved = COLOR.r;
	float plaza = COLOR.g;
	float edge0 = max(COLOR.b, 0.05);
	float n1 = value_noise(world * 0.9);
	float n2 = value_noise(world * 3.3 + 7.0);

	// Dirt: patchy, with two wheel ruts along the road.
	vec3 dirt = mix(dirt_color, dirt_dark, clamp(smoothstep(0.35, 0.85, n1) * 0.7 + (n2 - 0.5) * 0.3, 0.0, 1.0));
	float rel = across / edge0;
	// Ruts are worn, not drawn: wide, faint and broken up along the road.
	float worn = smoothstep(0.2, 0.65, value_noise(world * 0.45 + 3.0));
	float rut = (1.0 - plaza) * worn * (1.0 - smoothstep(0.06, 0.2, abs(rel - 0.42) + (n2 - 0.5) * 0.12));
	dirt = mix(dirt, rut_color, rut * 0.3 * (1.0 - paved));

	// Cobbles: each stone shows once the paving share passes its own random threshold.
	vec3 col = dirt;
	float stone = 0.0;
	if (paved > 0.04) { // dirt tracks skip the cobble pattern entirely
		vec3 v = voronoi(world / cobble_size);
		float inside = 1.0 - smoothstep(edge0 - 0.04, edge0 + 0.02, across + (v.y - 0.5) * 0.06);
		stone = step(v.z, paved * 1.1 - 0.05) * inside;
		vec3 stone_col = mix(cobble_dark, cobble_light, v.y) * (0.9 + 0.2 * n2);
		float gap = smoothstep(0.03, 0.11, v.x);
		vec3 mortar = mix(dirt, mortar_color, paved);
		col = mix(dirt, mix(mortar, stone_col, gap), stone);
	}

	// Wet dirt after a thaw or in the autumn rains.
	col = mix(col, col * vec3(0.78, 0.76, 0.74), wet * (1.0 - stone * 0.5));

	// Snow: settles first at the margins and between the stones, last in the trodden ruts.
	if (snow > 0.001) {
		float trodden = (1.0 - plaza) * (rut * 0.9 + (1.0 - smoothstep(0.0, 0.3, rel)) * 0.35) + plaza * 0.3;
		float lie = snow * 1.25 - trodden * 0.8 + (n2 - 0.5) * 0.35 + smoothstep(0.6, 1.0, rel) * 0.25 - stone * 0.15;
		float cover = smoothstep(0.25, 0.6, lie);
		vec3 snow_col = mix(snow_shade, snow_light, 0.55 + 0.45 * n1);
		// Trodden snow is grey-brown slush, not clean white.
		snow_col = mix(snow_col, mix(dirt, snow_shade, 0.55), clamp(trodden * 1.2, 0.0, 1.0) * 0.6);
		col = mix(col, snow_col, cover);
	}

	// Soft, ragged margin into the ground; cobbled stretches keep only a thin dirt fringe.
	float fringe = 1.0 - smoothstep(edge0 * 0.9, 1.0, across + (n1 - 0.5) * 0.35 * (1.0 - edge0));
	float alpha = max(fringe * (1.0 - 0.55 * paved * step(edge0, across)), stone);
	COLOR = vec4(col, alpha);
}
