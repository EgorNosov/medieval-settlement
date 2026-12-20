namespace Settlement.Game.View;

/// <summary>What the land shows of the year now: position 0..1, snow cover, ice, season index, and how cold it feels to people (0..1).</summary>
public readonly record struct SeasonView(double Year, double Snow, double Ice, int Season, double Cold = 0);
