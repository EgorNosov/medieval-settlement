using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Presentation.Interface;

namespace Settlement.Game.View;

/// <summary>
/// Marks of the map seen from afar (stage R12d), as big on the screen at any zoom: warnings of
/// buildings and enemies, those near each other gathered into one with a number.
/// </summary>
public partial class FarMarksView : Node2D
{
    private float _zoom = 1;

    public IReadOnlyList<(Vec2 At, int Count)> Warnings { get; private set; } = [];
    public IReadOnlyList<(Vec2 At, int Count)> Enemies { get; private set; } = [];

    /// <param name="radius">Marks nearer than this on the screen gather, pixels.</param>
    public void Show(IReadOnlyList<Vec2> warnings, IReadOnlyList<Vec2> enemies, float zoom, double radius)
    {
        if (warnings.Count + enemies.Count == 0 && Warnings.Count + Enemies.Count == 0) return;
        var (w, e) = (MarkClusters.Of(warnings, radius / zoom), MarkClusters.Of(enemies, radius / zoom));
        if (zoom == _zoom && w.SequenceEqual(Warnings) && e.SequenceEqual(Enemies)) return;
        (Warnings, Enemies, _zoom) = (w, e, zoom);
        QueueRedraw();
    }

    /// <summary>Where the factions' roads lead, readable at any distance.</summary>
    public IReadOnlyList<(Vec2 At, string Text, Color Colour)> Names { get; private set; } = [];

    public void ShowNames(IReadOnlyList<(Vec2 At, string Text, Color Colour)> names, float zoom)
    {
        if (zoom == _zoom && names.SequenceEqual(Names) || names.Count + Names.Count == 0) return;
        (Names, _zoom) = (names, zoom);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        foreach (var (at, text, colour) in Names)
        {
            var width = font.GetStringSize(text, HorizontalAlignment.Left, -1, 15).X;
            DrawSetTransform(Units.ToGodot(at), 0, Vector2.One / _zoom);
            DrawStringOutline(font, new Vector2(-width / 2, 24), text, HorizontalAlignment.Left, -1, 15, 5, new Color(0, 0, 0, 0.75f));
            DrawString(font, new Vector2(-width / 2, 24), text, HorizontalAlignment.Left, -1, 15, colour);
        }
        foreach (var (at, count) in Warnings) Mark(at, count, new Color(0.15f, 0.05f, 0, 0.85f), new Color(1f, 0.55f, 0.3f), "!");
        foreach (var (at, count) in Enemies) Mark(at, count, new Color(0.75f, 0.1f, 0.05f, 0.9f), Colors.White, "×");
    }

    private void Mark(Vec2 at, int count, Color back, Color ink, string sign)
    {
        var font = ThemeDB.FallbackFont;
        var text = count > 1 ? sign == "!" ? $"! {count}" : $"×{count}" : sign;
        var width = font.GetStringSize(text, HorizontalAlignment.Left, -1, 15).X;
        DrawSetTransform(Units.ToGodot(at), 0, Vector2.One / _zoom);
        var half = Math.Max(11, width / 2 + 6);
        DrawCircle(new Vector2(-half + 11, 0), 11, back);
        DrawCircle(new Vector2(half - 11, 0), 11, back);
        DrawRect(new Rect2(-half + 11, -11, 2 * half - 22, 22), back);
        DrawString(font, new Vector2(-width / 2, 5), text, HorizontalAlignment.Left, -1, 15, ink);
    }
}
