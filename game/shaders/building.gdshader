// Procedural building materials (graphics redesign, stage R4). Every surface of a building is one
// polygon whose coordinates are metres on the surface (U along its horizontal, V up it), so a
// pattern keeps its real size at any zoom and on any rotation.
// Encoding (BuildingView): UV.x = u + 1000 * (pattern + 20 on roofs), UV.y = v + 1000 * (round(light * 50)
// + 100 on the windows of a lit building: people inside or its hearth burning, stage R8);
// Added to the pattern (stage R11b): 40 = inside an opened building (out of the weather; + 100 on its
// light = lit from inside), 80 = the roof being taken off (translucent, but part of the world).
// Pattern 16 = embers, 18 = the same while the fire burns, 17 = a flame (stage R11d).
// COLOR = material base colour (alpha < 1 for the placement ghost). Patterns match
// Settlement.Presentation.Buildings.MaterialPattern.
// Condition (stage R9): wear darkens, streaks and fades, and at its last stages leaves odd boards
// and bare spots; damage punches holes and char; soot blackens upward. Wear and soot come in the
// simulation's few fixed stages, so one material per condition and stage pair is shared by all.
shader_type canvas_item;

uniform vec4 beam_colour : source_color = vec4(0.30, 0.20, 0.13, 1.0);
uniform vec4 frame_colour : source_color = vec4(0.42, 0.30, 0.19, 1.0);
uniform vec4 mortar_colour : source_color = vec4(0.62, 0.58, 0.52, 1.0);
uniform vec4 iron_colour : source_color = vec4(0.18, 0.18, 0.2, 1.0);
uniform float wear = 0.0;
uniform float damage = 0.0;
uniform float soot = 0.0;
// Light of an opened room that nobody lit, against a lit one (stage R11e).
uniform float room_night = 0.0;
// Seasons (stage R7): snow cover 0..1 from the climate; it settles on roofs (V runs up the slope),
// patchy while thin, with a bare strip along the eaves and the warm ridge of a lived-in house.
uniform float snow = 0.0;
uniform vec4 snow_colour : source_color = vec4(0.93, 0.95, 0.98, 1.0);
uniform vec4 snow_shade : source_color = vec4(0.72, 0.78, 0.86, 1.0);
// Scene light (stage R8, Settlement.Presentation.Light.SceneLight): the ambient the world is
// multiplied by, and how much brighter sunny faces are than shaded ones (low at night: no sun).
global uniform vec4 scene_ambient;
global uniform float light_contrast;
// How strongly lights shine now (0 by day, 1 by night).
global uniform float light_glow;
// Moonlight: snow on the roofs keeps more light by night.
global uniform float light_moon;
// The weather on the ground (stage R10e, WeatherView): x = how damp the surface is, y = rain falling
// now, z = how full the puddles are, w = clock in seconds that stands still on pause.
global uniform vec4 weather;
// Light of a lit window (light.json "sources.window"): its colour, flicker in alpha.
global uniform vec4 light_window;
// The opened building (stage R11b): centre and half size of its room on the canvas; x = how far it is
// open, y = the canvas Y of its ground point: what stands nearer to the viewer is see-through there.
global uniform vec4 cutaway;
global uniform vec4 cutaway_state;
// The fire of the opened room (stage R11d): its canvas point, reach in canvas pixels and strength.
global uniform vec4 room_fire;

varying vec2 v_canvas;
varying flat float v_foot;

void vertex() {
	v_canvas = (MODEL_MATRIX * vec4(VERTEX, 0.0, 1.0)).xy;
	v_foot = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).y;
}

float hash(vec2 p) {
	p = mod(p, 4096.0);
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x),
			mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

// Antialiased periodic line of the given width across x; fades to its average coverage once the
// period is only a few pixels (no shimmering at far zoom).
float lines(float x, float period, float width) {
	float aa = fwidth(x);
	float d = abs(fract(x / period + 0.5) - 0.5) * period;
	float c = 1.0 - smoothstep(width * 0.5 - aa, width * 0.5 + aa, d);
	return mix(c, width / period, clamp(aa * 3.0 / period - 0.5, 0.0, 1.0));
}

// Detail fades out where a pattern cell is smaller than about two pixels.
float detail(vec2 uv, float cell) {
	float aa = max(fwidth(uv.x), fwidth(uv.y));
	return 1.0 - clamp(aa * 2.5 / cell - 0.25, 0.0, 1.0);
}

// Running-bond blocks: (seam coverage, per-block random).
vec2 blocks(vec2 uv, vec2 size, float seam) {
	float row = floor(uv.y / size.y);
	float x = uv.x + (mod(row, 2.0) * 0.5 + hash(vec2(row, 3.0)) * 0.3) * size.x;
	float h = lines(uv.y, size.y, seam);
	float col = floor(x / size.x);
	float v = max(h, lines(x, size.x, seam));
	return vec2(v, hash(vec2(col, row)));
}

vec3 pattern(int p, vec2 uv, vec3 base) {
	float k = detail(uv, 0.25);
	if (p == 1) { // logs: horizontal round logs
		float t = fract(uv.y / 0.3);
		float round_ = 0.72 + 0.4 * sin(t * 3.14159);
		float seam = lines(uv.y, 0.3, 0.035);
		float grain = noise(vec2(uv.x * 1.5, uv.y * 30.0)) * 0.12;
		return base * mix(1.0, round_ - grain, k) * (1.0 - seam * 0.45 * k);
	}
	if (p == 2 || p == 11) { // planks (vertical) / roof boards (along the slope)
		float w = p == 2 ? 0.24 : 0.3;
		float plank = floor(uv.x / w);
		float tone = 0.88 + 0.22 * hash(vec2(plank, 7.0));
		float gap = lines(uv.x, w, 0.025);
		float grain = noise(vec2(uv.x * 20.0, uv.y * 1.2)) * 0.12;
		vec3 c = base * mix(1.0, tone - grain, k) * (1.0 - gap * 0.5);
		if (p == 11) c *= 1.0 - lines(uv.y, 1.1, 0.06) * 0.3; // battens
		return c;
	}
	if (p == 3) { // timber frame: plaster with dark beams
		float bay = 1.3;
		float post = lines(uv.x, bay, 0.16);
		float sill = 1.0 - smoothstep(0.16, 0.18, uv.y);
		float rail = lines(uv.y - 1.25, 2.5, 0.14);
		float fx = fract(uv.x / bay);
		float fy = fract((uv.y - 0.15) / 1.1);
		float brace = 1.0 - smoothstep(0.035, 0.06, abs(fx - fy) * bay * 0.7);
		brace *= step(0.15, uv.y) * step(uv.y, 1.25) * step(0.5, hash(vec2(floor(uv.x / bay), 1.0)));
		float beam = clamp(post + sill + rail + brace, 0.0, 1.0);
		vec3 plaster = base * (0.94 + 0.08 * noise(uv * 3.0));
		return mix(plaster, beam_colour.rgb * (0.9 + 0.15 * noise(uv * 8.0)), beam);
	}
	if (p == 4) { // plaster: soft blotches
		return base * (0.92 + 0.1 * noise(uv * 2.0) + 0.05 * noise(uv * 9.0) * k);
	}
	if (p == 5) { // stone: rough rows of blocks
		vec2 b = blocks(uv, vec2(0.62, 0.34), 0.05);
		float tone = 0.8 + 0.3 * b.y + 0.08 * noise(uv * 6.0);
		return mix(base * mix(1.0, tone, k), mortar_colour.rgb * 0.9, b.x * k);
	}
	if (p == 15) { // brick
		vec2 b = blocks(uv, vec2(0.26, 0.11), 0.03);
		return mix(base * mix(1.0, 0.85 + 0.25 * b.y, k), mortar_colour.rgb, b.x * detail(uv, 0.11));
	}
	if (p == 6) { // stakes: vertical round poles
		float t = fract(uv.x / 0.24);
		float pole = floor(uv.x / 0.24);
		float shade = 0.65 + 0.45 * sin(t * 3.14159) + 0.1 * hash(vec2(pole, 2.0));
		return base * mix(1.0, shade, k) * (1.0 - lines(uv.x, 0.24, 0.03) * 0.5);
	}
	if (p == 7) { // thatch: straw streaks in layered courses
		float course = fract(uv.y / 0.38);
		float streak = noise(vec2(uv.x * 26.0, uv.y * 2.5));
		float layer = 0.78 + 0.28 * smoothstep(0.0, 0.85, course);
		return base * mix(1.0, layer * (0.85 + 0.3 * streak), detail(uv, 0.15));
	}
	if (p == 8 || p == 10) { // shingles / slate: offset rows
		vec2 size = p == 8 ? vec2(0.2, 0.2) : vec2(0.32, 0.22);
		vec2 b = blocks(uv, size, 0.025);
		float row = fract(uv.y / size.y);
		float tone = 0.78 + 0.28 * b.y;
		float lap = 0.85 + 0.2 * row; // each row's lower edge casts on the next
		return base * mix(1.0, tone * lap, k) * (1.0 - b.x * 0.35 * k);
	}
	if (p == 9) { // clay tiles: curved channels
		float t = fract(uv.x / 0.22);
		float curve = 0.72 + 0.4 * sin(t * 3.14159);
		float row = fract(uv.y / 0.28);
		float lap = 0.8 + 0.25 * row;
		float tone = 0.9 + 0.15 * hash(vec2(floor(uv.x / 0.22), floor(uv.y / 0.28)));
		return base * mix(1.0, curve * lap * tone, k);
	}
	if (p == 12) { // door: planks, frame, iron bands
		vec3 c = base * (0.85 + 0.25 * hash(vec2(floor(uv.x / 0.16), 5.0)));
		c *= 1.0 - lines(uv.x, 0.16, 0.02) * 0.4;
		float band = lines(uv.y - 0.4, 1.0, 0.07);
		c = mix(c, iron_colour.rgb, band * 0.8);
		return c;
	}
	if (p == 13) { // window: frame, cross, dark glass with a sky glint
		float bar = max(lines(uv.x - 0.31, 10.0, 0.06), lines(uv.y - 0.31, 10.0, 0.06));
		float edge = 1.0 - smoothstep(0.05, 0.07, min(min(uv.x, uv.y), min(0.62 - uv.x, 0.62 - uv.y)));
		vec3 glass = base * (1.0 + 0.6 * smoothstep(0.62, 0.0, uv.y - uv.x * 0.6));
		return mix(glass, frame_colour.rgb, clamp(bar + edge, 0.0, 1.0));
	}
	if (p == 14) { // canvas: woven cloth with faint stripes
		return base * (0.94 + 0.06 * noise(uv * 12.0) - lines(uv.x, 0.5, 0.25) * 0.06);
	}
	if (p == 16) return base * (0.8 + 0.5 * noise(uv * 14.0)); // cold embers
	return base * (0.95 + 0.08 * noise(uv * 4.0));
}

// Tongues of fire over a face, 0..1 both ways: colour and cover. Still on pause (the weather's clock).
vec4 flame(vec2 uv) {
	float t = weather.w * 1.7;
	float x = uv.x + (noise(vec2(uv.x * 3.0, uv.y * 2.0 - t * 1.6)) - 0.5) * 0.35 * uv.y;
	float tongues = 0.55 + 0.45 * noise(vec2(uv.x * 5.0 + 3.0, t));
	float side = 1.0 - abs(x - 0.5) * 2.0;
	float body = side * 1.25 * tongues - uv.y;
	float cover = smoothstep(0.0, 0.14, body) * smoothstep(0.0, 0.06, uv.x) * smoothstep(0.0, 0.06, 1.0 - uv.x);
	vec3 c = mix(vec3(0.95, 0.36, 0.08), vec3(1.0, 0.86, 0.42), smoothstep(0.08, 0.5, body));
	return vec4(c, cover * 0.95);
}

void fragment() {
	int code = int(floor(UV.x / 1000.0 + 0.0005));
	float lightIndex = floor(UV.y / 1000.0 + 0.0005);
	vec2 uv = vec2(UV.x - floor(UV.x / 1000.0 + 0.0005) * 1000.0, UV.y - lightIndex * 1000.0);
	bool dim = lightIndex >= 200.0;
	if (dim) lightIndex -= 200.0;
	bool lit = lightIndex >= 100.0;
	if (lit) lightIndex -= 100.0;
	bool fading = code >= 80;
	if (fading) code -= 80;
	bool indoors = code >= 40;
	if (indoors) code -= 40;
	bool roof = code >= 20;
	int p = roof ? code - 20 : code;
	float painted = lightIndex / 50.0;
	// Without the sun the faces even out towards their mean brightness.
	float light = mix(0.8, painted, light_contrast);
	vec3 c = pattern(p, uv, COLOR.rgb);
	bool opening = p == 12 || p == 13;

	if (wear > 0.0) {
		// Weathering: grime from the ground up, streaks down the surface, moss patches.
		float grime = (1.0 - smoothstep(0.0, 1.2, uv.y)) * 0.25;
		float streaks = noise(vec2(uv.x * 4.0, uv.y * 0.4)) * 0.18;
		float moss = smoothstep(0.62, 0.8, noise(uv * 1.3 + 11.0));
		c *= 1.0 - wear * (grime + streaks + 0.06);
		c = mix(c, vec3(0.32, 0.38, 0.2) * (0.8 + 0.2 * noise(uv * 7.0)), moss * wear * 0.45);
		// Colours fade with age (stage R9e).
		c = mix(c, vec3(dot(c, vec3(0.3, 0.45, 0.25))), wear * 0.3);
		if (wear > 0.5 && !opening) {
			// The last stages: odd boards and bare spots (dark gaps on roofs, pale patches on walls).
			float t = clamp((wear - 0.5) / 0.4, 0.0, 1.0);
			vec2 cell = floor(uv * (roof ? vec2(1.4, 2.4) : vec2(0.9, 1.3)));
			float patch_ = step(0.86 - 0.14 * t, hash(cell + 17.0)) * detail(uv, 0.4);
			vec3 odd = roof ? c * 0.45 : c * 1.18 + vec3(0.03, 0.025, 0.0);
			c = mix(c, odd, patch_ * t * 0.85);
		}
	}
	if (damage > 0.0 && !opening) {
		// Holes and char: big noise blobs over the threshold go dark like the inside.
		float n = noise(uv * 0.9 + 5.0) * 0.7 + noise(uv * 3.1) * 0.3;
		float hole = smoothstep(0.78 - damage * 0.12, 0.8 - damage * 0.12, n);
		float rim = smoothstep(0.68 - damage * 0.12, 0.78 - damage * 0.12, n) - hole;
		c = mix(c, vec3(0.06, 0.05, 0.04), hole * 0.92);
		c *= 1.0 - rim * 0.45;
	}
	if (soot > 0.0) {
		// Soot rises up the walls in tongues and settles over the roof (stage R9e: a few stages,
		// smudged to charred); the strongest stage also leaves charred blotches.
		float tongues = noise(vec2(uv.x * 1.7, uv.y * 0.35)) * 0.6 + noise(uv * 2.0) * 0.4;
		float s = roof ? 0.55 + 0.45 * tongues : smoothstep(0.1, 2.0, uv.y + tongues * 0.8) * (0.45 + 0.55 * tongues);
		float char_ = smoothstep(0.7, 0.85, noise(uv * 1.1 + 31.0)) * smoothstep(0.6, 1.0, soot);
		c = mix(c, vec3(0.08, 0.07, 0.06), clamp(s * soot * 1.05 + char_ * 0.6, 0.0, 0.9));
	}
	if (weather.x > 0.001 && !opening && !indoors) {
		// Wet roofs darken, wet walls less; while it rains, water runs down the slopes.
		c *= 1.0 - weather.x * (roof ? 0.24 : 0.1);
		if (roof && weather.y > 0.02) {
			float run = noise(vec2(uv.x * 5.0, uv.y * 0.9 + weather.w * 1.6));
			c += vec3(0.075, 0.085, 0.1) * smoothstep(0.62, 0.85, run) * weather.y * detail(uv, 0.25);
		}
	}
	if (roof && snow > 0.0) {
		float n = noise(uv * 0.8 + 3.0) * 0.6 + noise(uv * 3.3) * 0.4;
		float eaves = 1.0 - smoothstep(0.08, 0.35, uv.y);
		float lie = snow * 1.35 - n * 0.5 - eaves * 0.35 - soot * 0.3 - damage * 0.4;
		float cover = smoothstep(0.1, 0.3, lie);
		// Shaded slopes read blue-grey, lit ones white (the light below still shades them).
		vec3 white = mix(snow_shade.rgb, snow_colour.rgb, clamp(light * 1.15 - 0.15, 0.0, 1.0)) * (0.94 + 0.08 * n);
		c = mix(c, white * (1.0 + 0.16 * light_moon) / max(light, 0.35), cover);
	}
	c *= light;
	if (lit && indoors && light_glow > 0.001) {
		// The room by the light of its hearth and candles.
		c = mix(c, c * mix(light_window.rgb, vec3(1.0), 0.45) * 0.95 / max(scene_ambient.rgb, vec3(0.05)), light_glow * 0.75);
	} else if (dim && indoors && light_glow > 0.001) {
		// Nobody lit this room: just enough pale light to make out what is in it.
		c = mix(c, c * vec3(0.78, 0.86, 1.0) * 0.8 / max(scene_ambient.rgb, vec3(0.05)), light_glow * room_night);
	} else if (lit && p == 13 && light_glow > 0.001) {
		// A lit window shines by itself: the glass between the frame and the cross, warm, with a slow
		// flicker of the fire inside (each window its own). Divided by the ambient, so the scene light
		// that darkens the world leaves it bright.
		float bar = max(lines(uv.x - 0.31, 10.0, 0.06), lines(uv.y - 0.31, 10.0, 0.06));
		float edge = 1.0 - smoothstep(0.05, 0.07, min(min(uv.x, uv.y), min(0.62 - uv.x, 0.62 - uv.y)));
		float glass = 1.0 - clamp(bar + edge, 0.0, 1.0);
		float seed = hash(floor(UV.xy / 7.0));
		float flicker = 1.0 - light_window.a + light_window.a * sin(TIME * (2.3 + seed * 1.7) + seed * 40.0) * sin(TIME * 0.7 + seed * 9.0);
		vec3 shine = light_window.rgb * (0.75 + 0.25 * (1.0 - uv.y / 0.62)) * flicker / max(scene_ambient.rgb, vec3(0.05));
		c = mix(c, shine, glass * light_glow);
	}
	float alpha = COLOR.a;
	if (indoors && room_fire.w > 0.0) {
		// Warm light round the fire, weak by day.
		float near = 1.0 - smoothstep(0.0, 1.0, length((v_canvas - room_fire.xy) * vec2(1.0, 1.5)) / room_fire.z);
		float beat = 0.9 + 0.1 * sin(weather.w * 7.0) * sin(weather.w * 3.1);
		c += c * vec3(1.0, 0.5, 0.18) * near * near * beat * room_fire.w * (0.35 + 0.75 * light_glow);
	}
	if (p == 18) { // burning embers shine by themselves
		float heat = noise(uv * 11.0 + vec2(0.0, weather.w * 0.35));
		c = mix(vec3(0.55, 0.12, 0.04), vec3(1.0, 0.62, 0.2), smoothstep(0.25, 0.75, heat)) / max(scene_ambient.rgb, vec3(0.05));
	} else if (p == 17) {
		vec4 f = flame(uv);
		c = f.rgb / max(scene_ambient.rgb, vec3(0.05));
		alpha *= f.a;
	}
	// The placement ghost (translucent) is a mark, not a building: the scene light leaves it as drawn.
	if (COLOR.a < 0.99 && !fading) c /= max(scene_ambient.rgb, vec3(0.05));
	if (cutaway_state.x > 0.0 && v_foot > cutaway_state.y + 1.0) {
		float hole = 1.0 - smoothstep(0.8, 1.1, length((v_canvas - cutaway.xy) / cutaway.zw));
		alpha *= 1.0 - 0.75 * hole * cutaway_state.x;
	}
	COLOR = vec4(c, alpha);
}
