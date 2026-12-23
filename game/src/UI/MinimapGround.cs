using Godot;
using Settlement.Game.Bridge;
using Settlement.Game.View;

namespace Settlement.Game.UI;

/// <summary>
/// The ground of the small map with the season on it (stage R12e): the same turn of the grass, snow
/// and ice as the big one, without its patches. The picture is made once; the season is four numbers.
/// </summary>
public sealed partial class MinimapGround : Sprite2D
{
    private const string Code = @"
shader_type canvas_item;
uniform float turn = 0.0;
uniform float fresh = 0.0;
uniform float snow = 0.0;
uniform float ice = 0.0;
uniform vec4 turn_dark : source_color;
uniform vec4 turn_light : source_color;
uniform vec4 fresh_colour : source_color;
uniform vec4 snow_colour : source_color;
uniform vec4 snow_shade : source_color;
uniform vec4 ice_colour : source_color;
void fragment() {
	vec4 t = texture(TEXTURE, UV);
	vec3 c = t.rgb;
	float lum = dot(c, vec3(0.299, 0.587, 0.114));
	float green = clamp((c.g - max(c.r, c.b)) * 7.0, 0.0, 1.0) * t.a;
	c = mix(c, mix(fresh_colour.rgb * 0.55, fresh_colour.rgb, clamp(lum * 1.7, 0.0, 1.0)), green * fresh * 0.45);
	c = mix(c, mix(turn_dark.rgb, turn_light.rgb, clamp(lum * 1.7, 0.0, 1.2)), green * turn);
	vec3 white = mix(snow_shade.rgb, snow_colour.rgb, clamp(lum * 1.9, 0.0, 1.0));
	c = mix(c, white, t.a * smoothstep(0.05, 0.6, snow) * 0.9);
	c = mix(c, ice_colour.rgb * (0.78 + lum * 0.55), (1.0 - t.a) * ice * 0.7);
	COLOR = vec4(c, 1.0);
}";

    private readonly ShaderMaterial _look = new() { Shader = new Shader { Code = Code } };
    private (double Turn, double Fresh, double Snow, double Ice) _season = (-1, -1, -1, -1);

    public MinimapGround()
    {
        Material = _look;
        ShowBehindParent = true;
        Centered = false;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
    }

    /// <summary>Snow as shown, 0..1.</summary>
    public double Snow => _season.Snow;

    /// <param name="metres">How metres of the ground lie on the small map.</param>
    /// <param name="size">Size of the ground, metres.</param>
    public void Bind(WorldView view, Transform2D metres, Vector2 size)
    {
        Texture = view.Overview();
        Transform = metres.ScaledLocal(size / Texture.GetSize());
        var seasons = view.Visuals.Seasons;
        foreach (var (name, colour) in new[] { ("turn_dark", seasons.Ground.TurnDark), ("turn_light", seasons.Ground.TurnLight), ("fresh_colour", seasons.Ground.FreshColour),
                     ("snow_colour", seasons.Snow), ("snow_shade", seasons.SnowShade), ("ice_colour", seasons.Ice.Colour) })
            _look.SetShaderParameter(name, Units.ToColor(colour));
        _season = (-1, -1, -1, -1);
    }

    public void ShowSeason(TerrainView ground)
    {
        var now = (ground.Ground.Turn, ground.Ground.Fresh, ground.Snow, ground.Ice);
        if (now == _season) return;
        _season = now;
        _look.SetShaderParameter("turn", (float)Math.Max(0, now.Turn));
        _look.SetShaderParameter("fresh", (float)Math.Max(0, now.Fresh));
        _look.SetShaderParameter("snow", (float)now.Snow);
        _look.SetShaderParameter("ice", (float)now.Ice);
    }
}
