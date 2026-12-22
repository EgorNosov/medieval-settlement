// Fine grain over the baked ground texture: close up, the texels would look smooth and blurry,
// so a little value noise breaks them up. `detail` (0..1) is set from the camera zoom: at 0
// (texels about a pixel or smaller) the shader does nothing beyond the texture read.
// It also lays the baked shadows of trees, bushes and rocks on the ground.
shader_type canvas_item;

uniform vec2 texels = vec2(1024.0, 1024.0);
uniform float strength = 0.08;
uniform float detail = 0.0;
// Shadows of standing plants baked over the whole map (same UV as the ground texture): darkening
// here costs one texture read instead of a transparent layer over the ground.
uniform sampler2D plant_shadows : filter_linear_mipmap, repeat_disable;
uniform float plant_shadow_strength = 0.0;
// Scene light (stage R8): how strong the sun's shadows are now (faint by night).
global uniform float light_shadow;
// Moonlight (stage R8): snow keeps more light than the ground around it by night.
global uniform float light_moon;
// The weather on the ground (stage R10e, WeatherView): x = how damp the surface is, y = rain falling
// now, z = how full the puddles are, w = clock in seconds that stands still on pause.
global uniform vec4 weather;
// rgb = puddles (the sky in them), a = how much darker soaked ground is.
global uniform vec4 wet_look;
uniform sampler2D noise : repeat_enable, filter_linear_mipmap;
uniform vec2 world_size = vec2(512.0, 512.0);
// R: shadows all year; G: shadows of trees that lose their leaves, weighed by how leafy they are
// now (bare branches still cast a thin one).
uniform float leafy_shadow = 1.0;

// Seasons (stage R7; amounts from seasons.json "ground" by Settlement.Presentation.Seasons, the
// snow from the climate). What is green in the baked ground dries, greens, takes fallen leaves
// under deciduous crowns; snow lies over everything, thinner under crowns.
uniform bool seasonal = false;
// R = deciduous crowns, G = any crown (same UV as the ground).
uniform sampler2D canopy : filter_linear, repeat_disable;
uniform float ground_turn = 0.0;
uniform float ground_fresh = 0.0;
uniform float ground_litter = 0.0;
uniform float ground_wet = 0.0;
uniform float snow = 0.0;
uniform vec4 turn_dark : source_color = vec4(0.36, 0.33, 0.2, 1.0);
uniform vec4 turn_light : source_color = vec4(0.71, 0.64, 0.42, 1.0);
uniform vec4 fresh_colour : source_color = vec4(0.5, 0.75, 0.27, 1.0);
uniform vec4 litter_dark : source_color = vec4(0.43, 0.21, 0.08, 1.0);
uniform vec4 litter_light : source_color = vec4(0.77, 0.47, 0.16, 1.0);
uniform vec4 snow_colour : source_color = vec4(0.93, 0.95, 0.98, 1.0);
uniform vec4 snow_shade : source_color = vec4(0.72, 0.78, 0.86, 1.0);
// Water (same data texture and UV as water.gdshader: RG flow, B depth, A water share) and the ice
// rule shared with it: see Settlement.Presentation.Seasons.IceLook.
uniform sampler2D water_data : filter_linear, repeat_disable;
uniform bool has_water = false;
uniform float ice = 0.0;
uniform float ice_deep = 0.85;
uniform float ice_current = 0.7;
uniform vec4 ice_colour : source_color = vec4(0.7, 0.82, 0.88, 1.0);

const vec3 LUMA = vec3(0.299, 0.587, 0.114);

float hash(vec2 p) {
	p = mod(p, 4096.0);
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float value_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x),
			mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}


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
	if (seasonal) {
		vec3 base = COLOR.rgb;
		vec2 t = UV * texels;
		float green = clamp((base.g - max(base.r, base.b)) * 7.0, 0.0, 1.0);
		float lum = dot(base, LUMA);
		// Spring green, then the grass drying (by the painted brightness, so light and shade stay).
		base = mix(base, mix(fresh_colour.rgb * 0.55, fresh_colour.rgb, clamp(lum * 1.7, 0.0, 1.0)), green * ground_fresh * 0.45);
		base = mix(base, mix(turn_dark.rgb, turn_light.rgb, clamp(lum * 1.7, 0.0, 1.2)), green * ground_turn);
		// Fallen leaves under deciduous crowns, in blotches. (Uniform and canopy checks skip the
		// noise where nothing lies: most of the year and most of the map.)
		vec2 crowns = (ground_litter > 0.001 || snow > 0.0) ? texture(canopy, UV).rg : vec2(0.0);
		float litter = crowns.r * ground_litter;
		if (litter > 0.002) {
			float speck = value_noise(t * 1.6) * 0.6 + value_noise(t * 4.1 + 9.0) * 0.4;
			float leaves = clamp(litter * (0.4 + speck * 1.1), 0.0, 1.0);
			base = mix(base, mix(litter_dark.rgb, litter_light.rgb, speck) * (0.8 + lum * 0.6), leaves * 0.85);
		}
		// The wet thaw.
		base *= 1.0 - ground_wet * 0.1 * (0.5 + green * 0.5);
		// Rain: the ground darkens, then puddles fill its hollows (bare soil more than grass).
		if (weather.x > 0.001) {
			float land = has_water ? 1.0 - smoothstep(0.05, 0.4, texture(water_data, UV).a) : 1.0;
			vec3 damp = mix(vec3(dot(base, LUMA)), base, 1.12) * (1.0 - wet_look.a);
			base = mix(base, damp, weather.x * land);
			if (weather.z > 0.001) {
				vec2 w = UV * world_size;
				float hollow = textureLod(noise, w * 0.019, 2.0).r;
				float level = 0.84 - 0.2 * weather.z + green * 0.06;
				float puddle = smoothstep(level, level + 0.035, hollow) * land;
				if (puddle > 0.0) {
					float rim = puddle * (1.0 - smoothstep(level + 0.02, level + 0.07, hollow));
					vec3 mirror = mix(base * 0.62, wet_look.rgb, 0.5) + rain_rings(w) * 0.22;
					base = mix(base, mirror * (1.0 - rim * 0.22), puddle * 0.85);
				}
			}
		}
		// Water: no snow on open water; ice from the shore out, with snow drifting over it.
		float wa = 0.0;
		float frozen = 0.0;
		if (has_water && (ice > 0.0 || snow > 0.0)) {
			vec4 wd = texture(water_data, UV);
			wa = smoothstep(0.05, 0.5, wd.a);
			float current = clamp(length(wd.rg * 2.0 - 1.0) * 1.4 - 0.15, 0.0, 1.0);
			frozen = smoothstep(0.0, 1.0, clamp((ice * 1.15 - wd.b * ice_deep - current * ice_current - 0.05) / 0.08, 0.0, 1.0)) * wa;
			// Clear ice keeps a hint of the depth below it.
			base = mix(base, ice_colour.rgb * (0.78 + lum * 0.55), frozen * 0.85);
		}
		// Snow: patchy while thin (drifts and bare spots), whole when deep, thinner under crowns.
		if (snow > 0.0) {
			float n = value_noise(t * 0.22) * 0.55 + value_noise(t * 0.9 + 5.0) * 0.3 + value_noise(t * 3.1 + 2.0) * 0.15;
			float depth = snow * 1.4 - n * 0.55 - crowns.g * 0.45 * (1.0 - snow * 0.6);
			float cover = smoothstep(0.05, 0.3, depth);
			vec3 white = mix(snow_shade.rgb, snow_colour.rgb, clamp(lum * 1.9, 0.0, 1.0));
			white *= 1.0 + 0.16 * light_moon;
			// Wind sweeps the ice, so it holds less snow than the land.
			cover *= mix(1.0, frozen * smoothstep(0.2, 0.55, depth - 0.25), wa);
			base = mix(base, white, cover);
		}
		COLOR.rgb = base;
	}
	if (plant_shadow_strength > 0.0) {
		vec2 sh = texture(plant_shadows, UV).rg;
		float shade = 1.0 - (1.0 - sh.r) * (1.0 - sh.g * leafy_shadow);
		COLOR.rgb *= 1.0 - shade * plant_shadow_strength * light_shadow;
	}
	if (detail > 0.0) {
		vec2 t = UV * texels;
		float n = value_noise(t * 2.7) * 0.6 + value_noise(t * 6.3 + 17.0) * 0.4;
		COLOR.rgb *= 1.0 + (n - 0.5) * 2.0 * strength * detail;
	}
}
