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

    public static void Draw(CanvasItem item, Vector2 foot, BeastFigure beast, int anim, int frame, int facing)
    {
        var r = Atlas.Sprite(beast.Look, anim, frame, facing);
        if (r.IsEmpty) return;
        var s = (float)ScaleOf(beast) / Looks.SpriteScale;
        item.DrawTextureRectRegion(_texture, new Rect2(foot.X - (float)r.AnchorX * s, foot.Y - (float)r.AnchorY * s, r.Width * s, r.Height * s),
            new Rect2(r.X, r.Y, r.Width, r.Height), PeopleSprites.ToColor(beast.Coat));
    }
}
