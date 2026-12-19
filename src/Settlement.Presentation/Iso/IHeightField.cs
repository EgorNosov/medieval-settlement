using Settlement.Core.Geometry;

namespace Settlement.Presentation.Iso;

/// <summary>
/// Visual height of the ground, metres. The map is drawn flat for now (relief is read from light
/// and shadow), so the only implementation is <see cref="FlatHeightField"/>; a real height field
/// later plugs in here without touching collisions, placement or navigation.
/// </summary>
public interface IHeightField
{
    double HeightAt(Vec2 world);
}

public sealed class FlatHeightField : IHeightField
{
    public static readonly FlatHeightField Instance = new();

    public double HeightAt(Vec2 world) => 0;
}
