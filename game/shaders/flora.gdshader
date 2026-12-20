// Natural objects drawn from one procedural atlas (premultiplied alpha), one quad per instance.
// INSTANCE_CUSTOM: x = sprite index (column of `sprite_table`), y = sway 0..1, z = wind phase 0..1, w = season class.
// COLOR: per-instance tint (multiplied by the node's modulate).
shader_type canvas_item;
render_mode blend_premul_alpha;

uniform sampler2D atlas : filter_linear_mipmap, repeat_disable;
// R = foliage (what the seasons recolour), G = up-facing (where snow settles).
uniform sampler2D mask : filter_linear_mipmap, repeat_disable;
// One column per sprite (no limit of a uniform array): row 0 = its rectangle in the atlas (x, y, w, h, 0..1).
uniform sampler2D sprite_table : filter_nearest, repeat_disable;
uniform vec2 atlas_size = vec2(2048.0, 512.0);
// Wind: global strength (weather later drives it) and how gusty it is.
uniform float wind_strength = 1.0;
uniform float wind_speed = 1.0;
// Season hooks (stage R7): foliage tint and snow cover; neutral by default.
uniform vec4 foliage_tint : source_color = vec4(1.0);
uniform float autumn = 0.0;
uniform float snow = 0.0;
// Off until a season hook is in use: then the mask is sampled (saves a texture read per pixel).
uniform bool seasonal = false;
// > 0: draw the sprites as soft ground shadows of this opacity.
uniform float shadow = 0.0;
// Level of detail: instances shorter than this many screen pixels are not drawn at all.
uniform float min_pixels = 2.0;

varying vec2 v_uv;
varying float v_season;

void vertex() {
	vec4 r = texelFetch(sprite_table, ivec2(int(INSTANCE_CUSTOM.x + 0.5), 0), 0);
	v_uv = r.xy + UV * r.zw;
	v_season = INSTANCE_CUSTOM.w;
	// Screen height of the quad: tiny objects collapse to a point and cost no pixels.
	float pixels = length((CANVAS_MATRIX * MODEL_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xy);
	if (pixels < min_pixels) {
		VERTEX = vec2(0.0);
	}
	if (shadow <= 0.0 && wind_strength > 0.0) {
		// Sway grows towards the top of the sprite; amplitude ~3.5 % of the object's height.
		float top = 1.0 - UV.y;
		float t = TIME * 1.25 * wind_speed + INSTANCE_CUSTOM.z * 6.2831;
		float gust = sin(t) * 0.6 + sin(t * 2.3 + 1.7) * 0.25 + sin(TIME * 0.27 * wind_speed + INSTANCE_CUSTOM.z * 3.1) * 0.35;
		float aspect = (r.w * atlas_size.y) / max(1.0, r.z * atlas_size.x);
		VERTEX.x += gust * INSTANCE_CUSTOM.y * wind_strength * 0.035 * aspect * top * top;
	}
}

void fragment() {
	vec4 c = texture(atlas, v_uv);
	if (shadow > 0.0) {
		COLOR = vec4(0.0, 0.0, 0.0, c.a * shadow * COLOR.a);
	} else {
		vec3 rgb = c.rgb * COLOR.rgb;
		if (seasonal) {
			vec2 m = texture(mask, v_uv).rg;
			// Season hooks: deciduous foliage (class 2) turns with `autumn`, every leaf takes the tint.
			float turns = v_season > 1.5 && v_season < 2.5 ? autumn : 0.0;
			rgb = mix(rgb, rgb * vec3(1.35, 0.85, 0.35), m.r * turns);
			rgb *= mix(vec3(1.0), foliage_tint.rgb, m.r);
			rgb = mix(rgb, vec3(0.93, 0.95, 0.98) * c.a, clamp(snow * m.g * 1.5, 0.0, 1.0));
		}
		COLOR = vec4(rgb * COLOR.a, c.a * COLOR.a);
	}
}
