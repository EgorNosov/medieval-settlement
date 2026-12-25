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
    public IReadOnlyList<KindMark> Enemies { get; private set; } = [];

    /// <summary>Somebody of the kind now on the map: their picture stands on the mark.</summary>
    public Func<string, EnemyView?> PictureOf { get; set; } = _ => null;

    /// <param name="radius">Marks nearer than this on the screen gather, pixels.</param>
    public void Show(IReadOnlyList<Vec2> warnings, IReadOnlyList<(Vec2 At, string Kind)> enemies, float zoom, double radius)
    {
        if (warnings.Count + enemies.Count == 0 && Warnings.Count + Enemies.Count == 0) return;
        var (w, e) = (MarkClusters.Of(warnings, radius / zoom), MarkClusters.OfKinds(enemies, radius / zoom));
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
        foreach (var mark in Enemies) Foes(mark);
    }

    /// <summary>Enemies near each other: who they are and how many of each.</summary>
    private void Foes(KindMark mark)
    {
        const float half = 15, picture = 28, slot = 28;
        var font = ThemeDB.FallbackFont;
        var texts = mark.Kinds.Select(k => $"{k.Count}").ToList();
        var width = texts.Sum(t => slot + font.GetStringSize(t, HorizontalAlignment.Left, -1, 15).X + 4);
        DrawSetTransform(Units.ToGodot(mark.At), 0, Vector2.One / _zoom);
        var back = new Color(0.62f, 0.08f, 0.04f);
        DrawCircle(new Vector2(-width / 2, 0), half, back);
        DrawCircle(new Vector2(width / 2, 0), half, back);
        DrawRect(new Rect2(-width / 2, -half, width, 2 * half), back);
        var x = -width / 2;
        for (var i = 0; i < texts.Count; i++)
        {
            if (PictureOf(mark.Kinds[i].Kind) is { } one && IsInstanceValid(one))
            {
                // As high as the mark; a beast on four legs is twice as long as high and has to fit its place.
                var wide = one.Beast is { Look.Shape: Settlement.Presentation.Beasts.BeastShape.Quadruped } ? 1.9f : 0.9f;
                var k = Math.Min(picture / one.FigureHeight, slot / (wide * one.FigureHeight));
                DrawSetTransform(Units.ToGodot(mark.At) + new Vector2(x + slot / 2, one.FigureHeight * k / 2) / _zoom, 0, Vector2.One * k / _zoom);
                one.DrawFigure(this, Vector2.Zero);
                DrawSetTransform(Units.ToGodot(mark.At), 0, Vector2.One / _zoom);
            }
            else DrawString(font, new Vector2(x + slot / 2 - 5, 5), "×", HorizontalAlignment.Left, -1, 15, Colors.White);
            DrawString(font, new Vector2(x + slot, 5), texts[i], HorizontalAlignment.Left, -1, 15, Colors.White);
            x += slot + font.GetStringSize(texts[i], HorizontalAlignment.Left, -1, 15).X + 4;
        }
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
