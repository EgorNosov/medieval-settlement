using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Buildings;

namespace Settlement.Game.View;

/// <summary>
/// Scaffolding over a building being repaired or upgraded (stage R9e): the pieces from
/// <see cref="Scaffolding"/>, drawn as wooden lines over the walls turned to the viewer. A plain
/// child of the building's view, so the scene light darkens it like the building.
/// </summary>
public partial class ScaffoldView : Node2D
{
    private static readonly Color Pole = new(0.40f, 0.28f, 0.17f);
    private static readonly Color Ledger = new(0.62f, 0.47f, 0.3f);
    private static readonly Color Brace = new(0.48f, 0.35f, 0.22f);
    private (Vector2 From, Vector2 To, ScaffoldPiece Piece)[] _lines = [];

    public ScaffoldView() => Name = "Scaffold";

    /// <summary>Pieces in the parent's canvas space, nearest drawn last.</summary>
    public int PieceCount => _lines.Length;

    public void Set(IEnumerable<ScaffoldSegment> pieces, Vector2 origin)
    {
        _lines = pieces
            .OrderBy(p => Settlement.Presentation.Iso.IsoProjection.Depth((p.From.Ground + p.To.Ground) * 0.5))
            .Select(p => (Units.ToScreen(p.From.Ground, p.From.Z) - origin, Units.ToScreen(p.To.Ground, p.To.Z) - origin, p.Piece))
            .ToArray();
        Visible = _lines.Length > 0;
        QueueRedraw();
    }

    public override void _Draw()
    {
        // Braces and poles first, ledgers with their boards over them.
        foreach (var (a, b, piece) in _lines.Where(l => l.Piece != ScaffoldPiece.Ledger))
            DrawLine(a, b, piece == ScaffoldPiece.Pole ? Pole : Brace, piece == ScaffoldPiece.Pole ? 1.6f : 1f, true);
        foreach (var (a, b, _) in _lines.Where(l => l.Piece == ScaffoldPiece.Ledger))
        {
            DrawLine(a + new Vector2(0, 1.2f), b + new Vector2(0, 1.2f), Ledger.Darkened(0.35f), 1.2f, true);
            DrawLine(a, b, Ledger, 1.8f, true);
        }
    }
}
