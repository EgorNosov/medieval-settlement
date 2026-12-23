// Natural objects drawn from one procedural atlas (premultiplied alpha), one quad per instance.
// INSTANCE_CUSTOM: x = sprite index (column of `sprite_table`), y = sway 0..1, z = wind phase 0..1,
//   w = the plant's timing group (integer part) + its threshold 0..1 (fraction; see FloraSeasons).
// COLOR: per-instance tint (multiplied by the node's modulate).
// Seasons (stage R7): the state of each species and timing group comes from `phenology`
// (leaf, turn, fresh, bloom; computed on the CPU by Settlement.Presentation.Seasons.FloraSeasons,
// which is the one source of truth — this shader only applies it).
shader_type canvas_item;
render_mode blend_premul_alpha;

uniform sampler2D atlas : filter_linear_mipmap, repeat_disable;
// R = foliage, G = up-facing (where snow settles), B = leaf rank (1 = falls first), A = blossom.
uniform sampler2D mask : filter_linear_mipmap, repeat_disable;
// One column per sprite: row 0 = rectangle in the atlas (x, y, w, h, 0..1), row 1 = its leafless
// drawing's rectangle (same as row 0 when it has none), row 2 = (species, has leafless drawing,
// hides under snow, 0).
uniform sampler2D sprite_table : filter_nearest, repeat_disable;
// One row per species: turn dark, turn light, turn alternative light, fresh, blossom, (brightness
// of its light leaf colour, 0, 0, 0).
uniform sampler2D species_table : filter_nearest, repeat_disable;
// One row per species, one column per timing group: leaf, turn, fresh, bloom (0..1).
uniform sampler2D phenology : filter_nearest, repeat_disable;
uniform vec2 atlas_size = vec2(2048.0, 512.0);
// The wind of the weather (stage R10d, WeatherView): x = steady lean on the screen (right is
// positive), y = sway, z = how far the gusts have run (seconds at a pace that follows the wind).
global uniform vec4 wind;
uniform float wind_strength = 1.0; // benchmark knob: 0 = off
uniform float bare_sway = 0.45;
// Snow cover 0..1 (from the climate): settles on up-facing surfaces, hides low plants.
uniform float snow = 0.0;
uniform vec4 snow_colour : source_color = vec4(0.93, 0.95, 0.98, 1.0);
uniform vec4 snow_shade : source_color = vec4(0.72, 0.78, 0.86, 1.0);
// Off: no season at all (benchmark switch): the summer drawing, mask unread.
uniform bool seasonal = true;
// Off (low quality, stage R12e): no autumn colours, blossom or snow on the plants; leaves still fall.
uniform bool season_colours = true;
// > 0: draw the sprites as soft ground shadows of this opacity.
uniform float shadow = 0.0;
// Scene light (stage R8): how strong the sun's shadows are now (faint by night).
global uniform float light_shadow;
// Level of detail: instances shorter than this many screen pixels are not drawn at all.
uniform float min_pixels = 2.0;

// The opened building (stage R11b, see building.gdshader): plants in front of its room are see-through.
global uniform vec4 cutaway;
global uniform vec4 cutaway_state;

varying vec2 v_canvas;
varying flat float v_front;
varying vec2 v_uv;
varying vec2 v_uv_bare;
varying flat vec4 v_state;     // leaf, turn, fresh, bloom
varying flat vec3 v_turn_dark;
varying flat vec3 v_turn_light;
varying flat vec3 v_fresh;
varying flat vec3 v_blossom;
varying flat float v_light_lum;
varying flat float v_has_bare;

const vec3 LUMA = vec3(0.299, 0.587, 0.114);

void vertex() {
	int sprite = int(INSTANCE_CUSTOM.x + 0.5);
	vec4 r = texelFetch(sprite_table, ivec2(sprite, 0), 0);
	vec4 rb = texelFetch(sprite_table, ivec2(sprite, 1), 0);
	vec4 info = texelFetch(sprite_table, ivec2(sprite, 2), 0);
	v_uv = r.xy + UV * r.zw;
	v_uv_bare = rb.xy + UV * rb.zw;
	int species = int(info.x + 0.5);
	int bucket = int(floor(INSTANCE_CUSTOM.w));
	float threshold = fract(INSTANCE_CUSTOM.w);
	v_has_bare = info.y;
	v_state = seasonal ? texelFetch(phenology, ivec2(bucket, species), 0) : vec4(1.0, 0.0, 0.0, 0.0);
	v_turn_dark = texelFetch(species_table, ivec2(0, species), 0).rgb;
	vec3 light = texelFetch(species_table, ivec2(1, species), 0).rgb;
	vec3 alt = texelFetch(species_table, ivec2(2, species), 0).rgb;
	// Half the plants of a species turn to its alternative colour, by degrees.
	v_turn_light = mix(light, alt, smoothstep(0.35, 0.65, fract(threshold * 7.31)));
	v_fresh = texelFetch(species_table, ivec2(3, species), 0).rgb;
	v_blossom = texelFetch(species_table, ivec2(4, species), 0).rgb;
	v_light_lum = max(0.05, texelFetch(species_table, ivec2(5, species), 0).r);

	// Screen height of the quad: tiny objects collapse to a point and cost no pixels.
	float pixels = length((CANVAS_MATRIX * MODEL_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xy);
	bool hidden = pixels < min_pixels;
	if (seasonal) {
		// Plants without a leafless drawing come and go with their leaf curve (the first ones by
		// their threshold); low plants sink under deep snow (FloraSeasons.Shows).
		if (v_has_bare < 0.5 && threshold >= v_state.x) hidden = true;
		if (info.z > 0.5 && threshold * 0.8 + 0.25 <= snow) hidden = true;
	}
	if (hidden) {
		VERTEX = vec2(0.0);
	}
	v_canvas = (MODEL_MATRIX * vec4(VERTEX, 0.0, 1.0)).xy;
	// The plant's foot: the bottom edge of its quad (one unit high).
	float foot = v_canvas.y + (1.0 - UV.y) * (MODEL_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).y;
	v_front = cutaway_state.x > 0.0 && foot > cutaway_state.y ? cutaway_state.x : 0.0;
	if (shadow <= 0.0 && wind_strength > 0.0) {
		// Sway grows towards the top of the sprite; amplitude ~3.5 % of the object's height.
		float top = 1.0 - UV.y;
		float t = wind.z * 1.25 + INSTANCE_CUSTOM.z * 6.2831;
		float gust = sin(t) * 0.6 + sin(t * 2.3 + 1.7) * 0.25 + sin(wind.z * 0.27 + INSTANCE_CUSTOM.z * 3.1) * 0.35;
		float aspect = (r.w * atlas_size.y) / max(1.0, r.z * atlas_size.x);
		float leafy = v_has_bare > 0.5 ? mix(bare_sway, 1.0, v_state.x) : 1.0;
		VERTEX.x += (gust * wind.y + wind.x) * INSTANCE_CUSTOM.y * leafy * wind_strength * 0.035 * aspect * top * top;
	}
}

void fragment() {
	vec4 c;
	vec4 m = vec4(0.0);
	float leaf = v_state.x;
	// Whether this plant shows any seasonal colour now (flat per plant: skipped as a whole).
	bool tinted = seasonal && season_colours && (v_state.y > 0.002 || v_state.z > 0.002 || v_state.w > 0.002 || snow > 0.0);
	if (!seasonal || v_has_bare < 0.5 || leaf >= 0.999) {
		c = texture(atlas, v_uv);
		if (tinted) m = texture(mask, v_uv);
	} else if (leaf <= 0.001) {
		c = texture(atlas, v_uv_bare);
		if (tinted) m = texture(mask, v_uv_bare);
	} else {
		// Leaves fall clump by clump (rank): a leafy pixel stays while the leaf amount is above its
		// rank, else the leafless drawing shows through.
		vec4 full = texture(atlas, v_uv);
		vec4 mf = texture(mask, v_uv);
		vec4 bare = texture(atlas, v_uv_bare);
		vec4 mb = texture(mask, v_uv_bare);
		float keep = smoothstep(mf.b - 0.04, mf.b + 0.04, leaf);
		float w = 1.0 - mf.r * (1.0 - keep);
		c = mix(bare, full, w);
		m = mix(mb, mf, w);
	}
	if (shadow > 0.0) {
		COLOR = vec4(0.0, 0.0, 0.0, c.a * shadow * light_shadow * COLOR.a);
	} else {
		vec3 rgb = c.rgb * COLOR.rgb;
		if (tinted) {
			float a = max(c.a, 0.001);
			vec3 straight = rgb / a;
			float lum = clamp(dot(straight, LUMA) / v_light_lum, 0.0, 1.3);
			// Fresh growth and autumn colour keep the painted light and shade: a ramp by brightness.
			vec3 fresh = mix(v_fresh * 0.5, v_fresh, min(lum, 1.0)) * (0.85 + 0.15 * lum);
			straight = mix(straight, fresh, m.r / a * v_state.z * 0.7);
			vec3 turned = mix(v_turn_dark, v_turn_light, min(lum, 1.0)) * (0.9 + 0.1 * lum);
			straight = mix(straight, turned, m.r / a * v_state.y);
			vec3 blossom = v_blossom * (0.72 + 0.28 * min(lum, 1.2));
			straight = mix(straight, blossom, clamp(m.a / a * v_state.w, 0.0, 1.0));
			// Snow on what faces up: a light snow only on the flattest tops, a deep one further down.
			float up = m.g / a;
			float settled = clamp((up - (1.0 - snow) * 0.85 - 0.12) * 3.0, 0.0, 1.0) * smoothstep(0.0, 0.25, snow);
			straight = mix(straight, mix(snow_shade.rgb, snow_colour.rgb, clamp(lum * 1.2, 0.0, 1.0)), settled);
			rgb = straight * c.a;
		}
		float alpha = COLOR.a;
		if (v_front > 0.0)
			alpha *= 1.0 - 0.88 * v_front * (1.0 - smoothstep(0.8, 1.1, length((v_canvas - cutaway.xy) / cutaway.zw)));
		COLOR = vec4(rgb * alpha, c.a * alpha);
	}
}
