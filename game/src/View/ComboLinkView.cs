using System.Collections.Generic;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>How a combination link is drawn.</summary>
public enum ComboLinkKind
{
    /// <summary>An active combination of the selected building: a solid golden band.</summary>
    Active,
    /// <summary>A combination the building being placed would make here: a dashed green band.</summary>
    Preview,
    /// <summary>A combination the selected building has, inactive now (partner damaged, burning or unfinished): dashed grey.</summary>
    Paused,
}

/// <summary>
/// One link on the ground: from the edge of one building to the edge of its partner, whose
/// footprint is outlined in the same colour (close partners have only a short link).
/// </summary>
public readonly record struct ComboLink(Vec2 From, Vec2 To, ComboLinkKind Kind, OrientedRect? Partner = null);

/// <summary>
/// Links between the buildings of a combination, drawn on the ground (the ground layer projects
/// them): shown for the selected building and for the ghost while placing one. Pure view: the links
/// come from the simulation's active combinations and its placement preview.
/// </summary>
public partial class ComboLinkView : Node2D
{
    private static readonly Color ActiveColour = new(1f, 0.82f, 0.3f, 0.9f);
    private static readonly Color PreviewColour = new(0.45f, 1f, 0.45f, 0.9f);
    private static readonly Color PausedColour = new(0.75f, 0.75f, 0.75f, 0.7f);

    private readonly List<ComboLink> _links = [];

    /// <summary>Links drawn now (for the automated test).</summary>
    public IReadOnlyList<ComboLink> Links => _links;

    public void SetLinks(IEnumerable<ComboLink> links)
    {
        var next = new List<ComboLink>(links);
        if (next.Count == _links.Count)
        {
            var same = true;
            for (var i = 0; i < next.Count && same; i++) same = next[i] == _links[i];
            if (same) return;
        }
        _links.Clear();
        _links.AddRange(next);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var width = Units.ToPixels(0.35);
        var dot = Units.ToPixels(0.45);
        foreach (var link in _links)
        {
            var a = Units.ToFlat(link.From);
            var b = Units.ToFlat(link.To);
            var colour = link.Kind switch
            {
                ComboLinkKind.Active => ActiveColour,
                ComboLinkKind.Preview => PreviewColour,
                _ => PausedColour,
            };
            var outline = Colors.Black with { A = 0.45f };
            if (link.Kind == ComboLinkKind.Active)
            {
                DrawLine(a, b, outline, width * 1.8f, antialiased: true);
                DrawLine(a, b, colour, width, antialiased: true);
            }
            else
            {
                var dash = Units.ToPixels(0.9);
                DrawDashedLine(a, b, outline, width * 1.8f, dash, antialiased: true);
                DrawDashedLine(a, b, colour, width, dash, antialiased: true);
            }
            if (link.Partner is { } partner)
            {
                var corners = partner.Corners();
                var ring = new Vector2[corners.Length + 1];
                for (var i = 0; i <= corners.Length; i++) ring[i] = Units.ToFlat(corners[i % corners.Length]);
                DrawPolyline(ring, outline, width * 1.6f, antialiased: true);
                DrawPolyline(ring, colour with { A = colour.A * 0.85f }, width * 0.8f, antialiased: true);
            }
            DrawCircle(a, dot * 1.3f, outline);
            DrawCircle(a, dot, colour);
            DrawCircle(b, dot * 1.3f, outline);
            DrawCircle(b, dot, colour);
        }
    }
}
