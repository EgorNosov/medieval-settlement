using System;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.People;

namespace Settlement.Game.View;

/// <summary>One thing set up for a wedding (stage С3): an arch with ribbons, a laid table or a bonfire. Looks only; stands among the people, sorted by depth.</summary>
public partial class WeddingView : Node2D
{
    private static readonly Color Wood = new(0.42f, 0.29f, 0.18f), WoodLight = new(0.62f, 0.45f, 0.28f), Cloth = new(0.93f, 0.9f, 0.82f), ClothShade = new(0.76f, 0.72f, 0.64f),
        Leaf = new(0.33f, 0.5f, 0.25f), Bread = new(0.78f, 0.55f, 0.28f), Clay = new(0.55f, 0.32f, 0.22f);
    private static readonly Color[] Ribbons = [new(0.78f, 0.2f, 0.2f), new(0.92f, 0.75f, 0.3f), new(0.95f, 0.93f, 0.88f), new(0.3f, 0.45f, 0.7f)];

    private Fire? _fire;

    public WeddingPiece Piece { get; private set; }
    public Vec2 Ground { get; private set; }

    public static WeddingView Create(WeddingPiece piece, Vec2 at)
    {
        var view = new WeddingView { Name = "Wedding" + piece, Piece = piece, Ground = at, Position = Units.ToScreen(at) };
        if (piece == WeddingPiece.Bonfire) view.AddChild(view._fire = new Fire());
        return view;
    }

    /// <summary>Metres of height in pixels, at the size people are drawn.</summary>
    private static float H(double metres) => Units.ToPixels(metres * Units.Iso.HeightScale * PeopleSprites.Look.FigureScale);

    /// <summary>A point on the screen: metres to the right and up.</summary>
    private static Vector2 P(double right, double up) => new(Units.ToPixels(right * PeopleSprites.Look.FigureScale), -H(up));

    /// <summary>Flames and ribbons follow the game's time, so they stand still on pause.</summary>
    public void Advance(double gameTime)
    {
        if (_fire is not null) _fire.Time = (float)(gameTime % 1000);
        else if (Piece == WeddingPiece.Arch && Mathf.Snapped((float)gameTime, 0.12f) is var t && t != _sway) { _sway = t; QueueRedraw(); }
    }

    private float _sway;

    public override void _Draw()
    {
        switch (Piece)
        {
            case WeddingPiece.Arch: DrawArch(); break;
            case WeddingPiece.Table: DrawTable(); break;
            default: DrawLogs(); break;
        }
    }

    private void DrawArch()
    {
        const double half = 0.95, height = 2.3, rise = 0.45;
        PeopleSprites.Shadow(this, P(-half, 0), 0.18, 1);
        PeopleSprites.Shadow(this, P(half, 0), 0.18, 1);
        var thick = Units.ToPixels(0.13);
        foreach (var side in new[] { -half, half })
        {
            DrawLine(P(side, 0), P(side, height), Wood, thick);
            DrawLine(P(side - 0.02, 0), P(side - 0.02, height), WoodLight, thick * 0.35f);
        }
        const int steps = 14;
        var bow = new Vector2[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (double)steps;
            bow[i] = P(-half + 2 * half * t, height + rise * Math.Sin(t * Math.PI));
        }
        DrawPolyline(bow, Wood, thick);
        for (var i = 0; i <= steps; i++)
        {
            DrawCircle(bow[i], thick * 0.85f, Leaf.Darkened(i % 2 * 0.15f));
            if (i % 3 == 1) DrawCircle(bow[i] + new Vector2(0, -thick * 0.2f), thick * 0.4f, Ribbons[i / 3 % 2 * 2]);
        }
        // Ribbons hang from the arch and stir in the air.
        for (var i = 0; i < 6; i++)
        {
            var from = bow[1 + i * 2 + i / 3];
            var sway = Mathf.Sin(_sway * 1.7f + i * 1.3f) * H(0.07);
            var length = H(i is 0 or 5 ? 1.5 : 0.7);
            DrawPolyline([from, from + new Vector2(sway * 0.5f, length * 0.5f), from + new Vector2(sway * 1.6f, length)], Ribbons[i % Ribbons.Length], thick * 0.5f);
        }
    }

    private void DrawTable()
    {
        const double half = 1.05, high = 0.78, deep = 0.5;
        PeopleSprites.Shadow(this, Vector2.Zero, 0.95, 1);
        foreach (var side in new[] { -half + 0.12, half - 0.12 }) DrawLine(P(side, 0), P(side, high), Wood, Units.ToPixels(0.12));
        // The cloth hangs over the near side.
        DrawColoredPolygon([P(-half, high), P(half, high), P(half, high - 0.38), P(-half, high - 0.38)], ClothShade);
        DrawColoredPolygon([P(-half, high), P(half, high), P(half - 0.1, high + deep), P(-half + 0.1, high + deep)], Cloth);
        for (var i = 0; i < 7; i++) DrawCircle(P(-half + 0.15 + i * 0.3, high - 0.3), Units.ToPixels(0.05), Ribbons[0]);
        for (var i = 0; i < 3; i++) DrawSetTransformed(P(-0.68 + i * 0.68, high + 0.22), 0.17, Bread.Darkened(i * 0.05f));
        foreach (var x in new[] { -0.36, 0.33 })
        {
            DrawRect(new Rect2(P(x - 0.07, high + 0.5), Units.ToPixels(0.18), H(0.28)), Clay);
            DrawCircle(P(x + 0.02, high + 0.5), Units.ToPixels(0.09), Clay.Lightened(0.2f));
        }
    }

    /// <summary>A flat round thing seen from above and aside.</summary>
    private void DrawSetTransformed(Vector2 at, double radius, Color colour)
    {
        DrawSetTransform(at, 0, new Vector2(1, 0.6f));
        DrawCircle(Vector2.Zero, Units.ToPixels(radius * PeopleSprites.Look.FigureScale), colour);
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    private void DrawLogs()
    {
        PeopleSprites.Shadow(this, Vector2.Zero, 0.6, 1);
        var thick = Units.ToPixels(0.16);
        foreach (var (a, b) in new[] { (-0.5, 0.5), (0.5, -0.5), (-0.55, 0.1), (0.55, -0.1) }) DrawLine(P(a, 0.02), P(b * 0.3, 0.42), Wood, thick);
        for (var i = 0; i < 9; i++)
        {
            var a = i * Mathf.Tau / 9;
            DrawCircle(new Vector2(Mathf.Cos(a) * Units.ToPixels(0.62), Mathf.Sin(a) * Units.ToPixels(0.34)), Units.ToPixels(0.1), new Color(0.5f, 0.48f, 0.45f).Darkened(i % 3 * 0.1f));
        }
    }

    /// <summary>The bonfire's flames: they give light themselves, so the night does not darken them.</summary>
    private partial class Fire : Node2D
    {
        private float _time;
        public float Time { set { if (Mathf.Abs(value - _time) < 0.05f) return; _time = value; QueueRedraw(); } }

        public Fire() => Material = Marks.Unlit;

        public override void _Draw()
        {
            (float Size, Color Colour)[] layers = [(1f, new(0.86f, 0.3f, 0.08f, 0.8f)), (0.7f, new(0.98f, 0.58f, 0.14f, 0.9f)), (0.4f, new(1f, 0.9f, 0.5f, 0.95f))];
            foreach (var (size, colour) in layers)
                for (var i = 0; i < 5; i++)
                {
                    var x = Units.ToPixels((i - 2) * 0.17 * size);
                    var height = H((1.15 - Math.Abs(i - 2) * 0.22) * size) * (0.8f + 0.2f * Mathf.Sin(_time * (6 + i) + i * 2.1f));
                    var lean = Mathf.Sin(_time * 4 + i) * height * 0.12f;
                    var width = Units.ToPixels(0.17 * size);
                    DrawColoredPolygon([new(x - width, -H(0.1)), new(x, H(0.02)), new(x + width, -H(0.1)), new(x + width * 0.55f + lean * 0.5f, -height * 0.6f), new(x + lean, -height), new(x - width * 0.55f + lean * 0.5f, -height * 0.6f)], colour);
                }
        }
    }
}
