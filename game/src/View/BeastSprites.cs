using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Beasts;

namespace Settlement.Game.View;

/// <summary>The beast atlas for the whole run: painted on a worker thread at start-up, uploaded on first use (like <see cref="PeopleSprites"/>).</summary>
public static class BeastSprites
{
    private static Task<(BeastLooks Looks, BeastAtlas Atlas)>? _painting;
    private static ImageTexture? _texture;

    public static BeastLooks Looks { get; private set; } = null!;
    public static BeastAtlas Atlas { get; private set; } = null!;

    public static void Start(BeastLooks looks) => _painting ??= Task.Run(() => (looks, BeastAtlas.Paint(looks, Units.Iso)));

    /// <summary>Waits for the painting (if not done yet) and uploads the atlas. Main thread only.</summary>
    public static void Ensure()
    {
        if (_texture is not null) return;
        (Looks, Atlas) = _painting!.GetAwaiter().GetResult();
        var image = Image.CreateFromData(Atlas.Width, Atlas.Height, false, Image.Format.Rgba8, Atlas.Rgba);
        image.GenerateMipmaps();
        _texture = ImageTexture.CreateFromImage(image);
    }

    /// <summary>Beasts are drawn bigger than life by as much as people are.</summary>
    public static double ScaleOf(BeastFigure beast) => PeopleSprites.Look.FigureScale * beast.Size;

    public static void Draw(CanvasItem item, Vector2 foot, BeastFigure beast, int anim, int frame, int facing, float alpha = 1)
    {
        var r = Atlas.Sprite(beast.Look, beast.Variant, anim, frame, facing);
        if (r.IsEmpty) return;
        var s = (float)ScaleOf(beast) / Looks.SpriteScale;
        item.DrawTextureRectRegion(_texture, new Rect2(foot.X - (float)r.AnchorX * s, foot.Y - (float)r.AnchorY * s, r.Width * s, r.Height * s),
            new Rect2(r.X, r.Y, r.Width, r.Height), PeopleSprites.ToColor(beast.Coat) with { A = alpha });
    }

    /// <summary>Eyes shining in the dark (<paramref name="glow"/> 0..1): not dimmed by the scene light, and big enough to be seen from afar.</summary>
    public static void DrawEyes(CanvasItem item, BeastFigure beast, int anim, int frame, int facing, float glow)
    {
        var s = (float)ScaleOf(beast) / Looks.SpriteScale;
        var a = PeopleSprites.Ambient;
        var e = PeopleSprites.ToColor(beast.Look.Eyes);
        var colour = new Color(e.R / Mathf.Max(a.R, 0.05f), e.G / Mathf.Max(a.G, 0.05f), e.B / Mathf.Max(a.B, 0.05f));
        foreach (var eye in Atlas.Eyes(beast.Look, beast.Variant, anim, frame, facing))
        {
            var at = new Vector2((float)eye.X, (float)eye.Y) * s;
            item.DrawCircle(at, 1.6f, colour with { A = 0.22f * glow });
            item.DrawCircle(at, 0.7f, colour with { A = glow });
        }
    }
}
