using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Beasts;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Interface;
using Settlement.Presentation.Iso;
using Settlement.Presentation.People;

namespace Settlement.Pictures;

/// <summary>People, soldiers and enemies for the wiki: the figures of the game, painted larger.</summary>
public sealed class Portraits(DefDatabase defs, string visuals)
{
    private const ulong Seed = 777;
    private readonly PeopleLook _people = PeopleLook.LoadFromFile(Path.Combine(visuals, PeopleLook.FileName), defs);
    private readonly BeastLooks _beasts = BeastLooks.LoadFromFile(Path.Combine(visuals, BeastLooks.FileName), defs);

    /// <summary>Names of all the pictures <see cref="All"/> makes.</summary>
    public static IEnumerable<string> Names(DefDatabase defs) =>
        defs.Races.Select(r => $"race_{r.Id}").Concat(defs.Military.Units.Select(u => $"unit_{u.Id}")).Concat(defs.Threats.Enemies.Select(e => $"enemy_{e.Id}"));

    public IEnumerable<(string Name, IconImage Image)> All()
    {
        var standing = PeopleAtlas.Paint(_people, new IsoProjection(24), only: ("idle", [Facing.SouthEast, Facing.SouthWest]));
        var fighting = PeopleAtlas.Paint(_people, new IsoProjection(24), only: ("fight", [Facing.SouthEast]));
        foreach (var race in defs.Races)
            yield return ($"race_{race.Id}", Row([
                Person(standing, "idle", PersonLooks.For(_people, race.Id, Appearance.Masculine, Seed, 3)),
                Person(standing, "idle", PersonLooks.For(_people, race.Id, Appearance.Feminine, Seed, 8), Facing.SouthWest)]));
        foreach (var unit in defs.Military.Units)
            yield return ($"unit_{unit.Id}", Row([Person(standing, "idle",
                PersonLooks.For(_people, defs.Start.Race, Appearance.Masculine, Seed, 5, _people.Soldier(unit.Id), _people.SettlementColour))]));
        var beasts = BeastAtlas.Paint(_beasts, new IsoProjection(10));
        foreach (var enemy in defs.Threats.Enemies)
            yield return ($"enemy_{enemy.Id}", Row(_beasts.Beast(enemy.Id) is { } beast
                ? [Beast(beasts, beast)]
                : [Person(fighting, "fight", Foe(_people.Enemy(enemy.Id)!))]));
    }

    private PersonLook Foe(EnemyLook e) =>
        PersonLooks.For(_people, e.Race ?? defs.Start.Race, e.Appearances[0], Seed, EnemyLooks.Key(1), e.Gear[0], e.Colours[0]);

    private Layered Person(PeopleAtlas atlas, string anim, PersonLook look, Facing facing = Facing.SouthEast)
    {
        Span<PersonLayer> layers = new PersonLayer[PersonDrawList.MaxLayers];
        var n = PersonDrawList.Build(atlas, _people, look, new PersonAction(_people.AnimationIndex(anim), null, null, false), 0, facing, layers);
        var picture = new Layered();
        foreach (var layer in layers[..n]) picture.Add(atlas.Rgba, atlas.Width, layer.Rect, layer.Offset, layer.Tint);
        return picture;
    }

    private static Layered Beast(BeastAtlas atlas, BeastLook look)
    {
        var figure = BeastLooks.Figure(look, Seed, EnemyLooks.Key(1));
        var picture = new Layered();
        picture.Add(atlas.Rgba, atlas.Width, atlas.Sprite(look, 0, look.AnimationIndex("idle"), 0, 0), default, figure.Coat);
        return picture;
    }

    /// <summary>Side by side on the same ground, trimmed to what is painted.</summary>
    private static IconImage Row(IReadOnlyList<Layered> figures)
    {
        const int gap = 6;
        var (up, down) = (figures.Max(f => -f.Top), figures.Max(f => f.Bottom));
        var canvas = new Canvas(figures.Sum(f => f.Right - f.Left) + gap * (figures.Count - 1), up + down);
        var x = 0;
        foreach (var f in figures)
        {
            f.Draw(canvas, x - f.Left, up);
            x += f.Right - f.Left + gap;
        }
        return canvas.Image();
    }

    /// <summary>Sprites over one another around a point on the ground.</summary>
    private sealed class Layered
    {
        private readonly List<(byte[] Atlas, int Width, AtlasRect Rect, int X, int Y, Rgb Tint)> _layers = [];
        public int Left => _layers.Min(l => l.X);
        public int Top => _layers.Min(l => l.Y);
        public int Right => _layers.Max(l => l.X + (int)l.Rect.Width);
        public int Bottom => _layers.Max(l => l.Y + (int)l.Rect.Height);

        public void Add(byte[] atlas, int width, AtlasRect r, Vec2 offset, Rgb tint)
        {
            if (!r.IsEmpty) _layers.Add((atlas, width, r, (int)Math.Round(offset.X - r.AnchorX), (int)Math.Round(offset.Y - r.AnchorY), tint));
        }

        public void Draw(Canvas canvas, int x, int y)
        {
            foreach (var l in _layers)
                for (var row = 0; row < l.Rect.Height; row++)
                    for (var col = 0; col < l.Rect.Width; col++)
                    {
                        var i = (((int)l.Rect.Y + row) * l.Width + (int)l.Rect.X + col) * 4;
                        if (l.Atlas[i + 3] == 0) continue;
                        canvas.Blend(x + l.X + col, y + l.Y + row, new Rgb(l.Atlas[i] / 255.0 * l.Tint.R, l.Atlas[i + 1] / 255.0 * l.Tint.G, l.Atlas[i + 2] / 255.0 * l.Tint.B), l.Atlas[i + 3] / 255.0);
                    }
        }
    }
}
