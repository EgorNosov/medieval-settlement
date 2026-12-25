using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Presentation.People;

namespace Settlement.Game.View;

/// <summary>
/// The people atlas for the whole run: painted once on a worker thread at start-up (it depends
/// only on data/visuals/people.json, not on the map), uploaded to the GPU on first use.
/// </summary>
public static class PeopleSprites
{
    private static Task<(PeopleLook Look, PeopleAtlas Atlas)>? _painting;
    private static ImageTexture? _texture;

    public static PeopleLook Look { get; private set; } = null!;
    public static PeopleAtlas Atlas { get; private set; } = null!;
    public static Texture2D Texture => _texture!;
    public static bool Ready => _texture is not null;

    /// <summary>Starts painting in the background (call as early as possible).</summary>
    public static void Start(PeopleLook look) =>
        _painting ??= Task.Run(() => (look, PeopleAtlas.Paint(look, Units.Iso)));

    /// <summary>Waits for the painting (if not done yet) and uploads the atlas. Main thread only.</summary>
    public static void Ensure()
    {
        if (_texture is not null) return;
        var (look, atlas) = _painting!.GetAwaiter().GetResult();
        var image = Image.CreateFromData(atlas.Width, atlas.Height, false, Image.Format.Rgba8, atlas.Rgba);
        image.GenerateMipmaps();
        _texture = ImageTexture.CreateFromImage(image);
        Look = look;
        Atlas = atlas;
        GD.Print($"People atlas: {atlas.Width}x{atlas.Height}, {atlas.SpriteCount} sprites, painted in {atlas.PaintMilliseconds:0} ms");
    }

    public static Color ToColor(Settlement.Presentation.Colour.Rgb c) => new((float)c.R, (float)c.G, (float)c.B);

    /// <summary>
    /// Draws one person's layers on <paramref name="item"/> with the foot at <paramref name="foot"/>
    /// (canvas pixels at zoom 1), faded by <paramref name="alpha"/>. <paramref name="scale"/>: size
    /// against life size (0 = the size of people outdoors).
    /// </summary>
    public static void Draw(CanvasItem item, Vector2 foot, PersonLook person, ReadOnlySpan<PersonLayer> layers, float alpha, double scale = 0)
    {
        var s = (float)(scale > 0 ? scale : Look.FigureScale) / Look.SpriteScale;
        var sx = s * (float)person.WidthScale;
        var sy = s * (float)person.HeightScale;
        foreach (var l in layers)
        {
            var r = l.Rect;
            var dest = new Rect2(foot.X + (float)(l.Offset.X - r.AnchorX) * sx, foot.Y + (float)(l.Offset.Y - r.AnchorY) * sy,
                r.Width * sx, r.Height * sy);
            var c = ToColor(l.Tint);
            c.A = alpha;
            item.DrawTextureRectRegion(Texture, dest, new Rect2(r.X, r.Y, r.Width, r.Height), c);
        }
    }

    /// <summary>The layers of a person who just stands (a body nobody saw fall, stage С2).</summary>
    public static PersonLayer[] Standing(PersonLook person)
    {
        var layers = new PersonLayer[PersonDrawList.MaxLayers];
        var idle = new PersonAction(Look.AnimationIndex("idle"), null, null, false);
        return layers[..PersonDrawList.Build(Atlas, Look, person, idle, 0, Facing.SouthEast, layers)];
    }

    /// <summary>How strong the sun's shadows are now (the scene light; faint by night).</summary>
    public static float ShadowStrength { get; set; } = 1f;

    /// <summary>
    /// The scene's ambient light (stage R8, in steps): what shines by itself in a figure (a torch's
    /// flame) is divided by it, so the scene light leaves it bright without a node of its own.
    /// </summary>
    public static Color Ambient { get; set; } = Colors.White;

    /// <summary>Soft shadow under the feet (on the ground, flattened like the iso ground).</summary>
    public static void Shadow(CanvasItem item, Vector2 foot, double radius, float alpha)
    {
        var w = Units.ToPixels(radius) * 1.1f;
        item.DrawSetTransform(foot, 0, new Vector2(1, 0.5f));
        item.DrawCircle(Vector2.Zero, w, new Color(0, 0, 0, 0.22f * alpha * ShadowStrength));
        item.DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    public static PersonLook Person(string race, Appearance appearance, ulong seed, long key, SoldierGear? gear = null, Color? faction = null) =>
        PersonLooks.For(Look, race, appearance, seed, key, gear,
            faction is { } f ? new Settlement.Presentation.Colour.Rgb(f.R, f.G, f.B) : null);
}
