using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>
/// Map cell grid around the cursor, shown only while building (placing, moving, roads, walls).
/// Lies in the ground layer, so the isometric transform turns it into a diamond grid that fades
/// out with distance from the cursor.
/// </summary>
public partial class BuildGridView : Node2D
{
    private const int RadiusCells = 14;
    private double _cell = 2;
    private Vec2 _focus;

    public void SetCellSize(double metres) => _cell = metres;

    /// <summary>World point the grid is centred on (the cursor).</summary>
    public void Focus(Vec2 world)
    {
        if (world == _focus) return;
        _focus = world;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var cx = Mathf.FloorToInt(_focus.X / _cell);
        var cy = Mathf.FloorToInt(_focus.Y / _cell);
        var cell = Units.ToPixels(_cell);
        for (var i = -RadiusCells; i <= RadiusCells + 1; i++)
        {
            // Lines along Y at x = (cx + i) and along X at y = (cy + i); alpha falls off from the centre.
            var alpha = 0.35f * (1f - Mathf.Abs(i - 0.5f) / (RadiusCells + 1));
            var colour = new Color(1, 1, 1, alpha);
            var x = (cx + i) * cell;
            var y = (cy + i) * cell;
            DrawLine(new Vector2(x, (cy - RadiusCells) * cell), new Vector2(x, (cy + RadiusCells + 1) * cell), colour, 1f);
            DrawLine(new Vector2((cx - RadiusCells) * cell, y), new Vector2((cx + RadiusCells + 1) * cell, y), colour, 1f);
        }
    }
}
