using Settlement.Core.Geometry;

namespace Settlement.Presentation.People;

public enum WeddingPiece { Arch, Table, Bonfire }

/// <summary>
/// What is set up where a wedding is held (stage С3): an arch with ribbons behind the couple and a laid table;
/// when the whole settlement celebrates, a second table and a bonfire. Pure function of its inputs.
/// </summary>
public static class WeddingDecor
{
    private const double Apart = 1.9;

    /// <param name="free">Whether a point of the ground may be stood on.</param>
    /// <param name="seen">Whether a piece standing there is in plain sight; spots behind trees are taken only if there is no other.</param>
    public static IReadOnlyList<(WeddingPiece Piece, Vec2 At)> Plan(Vec2 place, bool feast, Func<Vec2, bool> free, Func<Vec2, bool>? seen = null)
    {
        // On the screen: behind the couple, to the right, to the left, before them.
        (WeddingPiece Piece, double X, double Y)[] wished = feast
            ? [(WeddingPiece.Arch, -1.1, -1.1), (WeddingPiece.Table, 2.3, -2.3), (WeddingPiece.Table, -2.3, 2.3), (WeddingPiece.Bonfire, 2.6, 2.6)]
            : [(WeddingPiece.Arch, -1.1, -1.1), (WeddingPiece.Table, 2.3, -2.3)];
        var result = new List<(WeddingPiece, Vec2)>();
        foreach (var (piece, x, y) in wished)
        {
            var wish = new Vec2(x, y);
            // The nearest free spot to the wished one: the ground about a well or a door is seldom empty all round.
            Vec2? best = null;
            var least = double.MaxValue;
            for (var i = -10; i <= 10; i++)
            for (var j = -10; j <= 10; j++)
            {
                var from = new Vec2(i, j) * 0.6;
                if (from.DistanceTo(default) is < 1.4 or > 6) continue; // the couple stands in the middle
                var at = place + from;
                var d = from.DistanceTo(wish);
                if (d < least && seen?.Invoke(at) == false) d += 100;
                if (d >= least || result.Any(r => r.Item2.DistanceTo(at) < Apart) || !Clear(at)) continue;
                (best, least) = (at, d);
            }
            if (best is { } spot) result.Add((piece, spot));
        }
        return result;

        bool Clear(Vec2 at) => free(at) && free(at + new Vec2(0.7, -0.7)) && free(at + new Vec2(-0.7, 0.7));
    }
}
