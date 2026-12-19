// Fine grain over the baked ground texture: close up, the texels would look smooth and blurry,
// so a little value noise breaks them up. `detail` (0..1) is set from the camera zoom: at 0
// (texels about a pixel or smaller) the shader does nothing beyond the texture read.
shader_type canvas_item;

uniform vec2 texels = vec2(1024.0, 1024.0);
uniform float strength = 0.08;
uniform float detail = 0.0;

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

void fragment() {
	if (detail > 0.0) {
		vec2 t = UV * texels;
		float n = value_noise(t * 2.7) * 0.6 + value_noise(t * 6.3 + 17.0) * 0.4;
		COLOR.rgb *= 1.0 + (n - 0.5) * 2.0 * strength * detail;
	}
}
