using Settlement.Core.Geometry;

namespace Settlement.Simulation.Navigation;

/// <summary>Moves a point along a path of waypoints, paying the terrain cost of the cell it stands on.</summary>
public static class Walker
{
    /// <summary>
    /// Spends <paramref name="budget"/> metres (on plain ground) walking from <paramref name="position"/>
    /// along <paramref name="path"/> from <paramref name="index"/>. Returns the new position and index.
    /// </summary>
    public static (Vec2 Position, int Index) Walk(NavGrid nav, Vec2 position, IReadOnlyList<Vec2> path, int index, double budget)
    {
        while (budget > 1e-9 && index < path.Count)
        {
            var (cx, cy) = nav.CellOf(position);
            var cost = nav.IsWalkable(cx, cy) ? nav.Cost(cx, cy) : 1f;
            var target = path[index];
            var distance = position.DistanceTo(target);
            var reach = budget / cost;
            if (reach >= distance)
            {
                position = target;
                index++;
                budget -= distance * cost;
            }
            else
            {
                position += (target - position) * (reach / distance);
                budget = 0;
            }
        }
        return (position, index);
    }
}
