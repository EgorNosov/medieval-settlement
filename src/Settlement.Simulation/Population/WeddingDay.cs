using Settlement.Core.Geometry;

namespace Settlement.Simulation.Population;

/// <summary>The weddings of one day (С3): where the guests gather and who marries. Plain data, saved as is.</summary>
public sealed record WeddingDay(long Day, bool Feast, Vec2 Place, List<int> Couples);
