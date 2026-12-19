using Godot;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>Road ghost while placing: one straight segment in the ground layer (built roads are drawn by <see cref="RoadNetworkView"/>).</summary>
public partial class RoadView : Node2D
{
    private RoadDef _def = null!;
    private Vector2 _a;
    private Vector2 _b;
    private GhostState _ghost;

    public static RoadView Create(RoadDef def) => new() { _def = def };

    public void SetSegment(Vec2 start, Vec2 end, GhostState ghost = GhostState.None)
    {
        _a = Units.ToFlat(start);
        _b = Units.ToFlat(end);
        _ghost = ghost;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var colour = Units.ParseColour(_def.Color);
        colour = _ghost switch
        {
            GhostState.Valid => colour.Lerp(new Color(0.35f, 0.9f, 0.35f), 0.5f) with { A = 0.75f },
            GhostState.Invalid => colour.Lerp(new Color(0.95f, 0.25f, 0.2f), 0.7f) with { A = 0.75f },
            _ => colour,
        };
        var width = Units.ToPixels(_def.Width);
        DrawLine(_a, _b, colour, width);
        // Slightly darker centre line reads as a worn track.
        DrawLine(_a, _b, colour.Darkened(0.12f), width * 0.35f);
    }
}
