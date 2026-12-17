namespace Settlement.Core.Defs;

// Plain data loaded from data/defs/*.json. Only fields that stage 1 actually uses
// are defined here; later stages extend these records (costs, workers, upgrades…).

public sealed record TerrainDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Hex colour "#RRGGBB" used by the placeholder renderer.</summary>
    public string Color { get; init; } = "#000000";
    public bool Buildable { get; init; }
    public bool Water { get; init; }
}

public sealed record BuildingCategoryDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
}

public sealed record BuildingDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    /// <summary>Footprint size along local X, metres.</summary>
    public double Width { get; init; }
    /// <summary>Footprint size along local Y, metres.</summary>
    public double Depth { get; init; }
    public string Color { get; init; } = "#888888";
    /// <summary>Short text drawn on the placeholder shape.</summary>
    public string Label { get; init; } = "";
}

public sealed record RoadDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public double Width { get; init; }
    public double MinLength { get; init; }
    public double MaxLength { get; init; }
    public string Color { get; init; } = "#8b6b45";
}

public sealed record NoiseSettings
{
    /// <summary>Noise frequency per map cell.</summary>
    public double Scale { get; init; }
    public int Octaves { get; init; }
    public double Persistence { get; init; } = 0.5;
}

public sealed record ElevationLevels
{
    public double DeepWater { get; init; }
    public double Water { get; init; }
    public double Beach { get; init; }
    public double Hills { get; init; }
    public double Mountain { get; init; }
}

public sealed record RiverSettings
{
    public int Count { get; init; }
    public double MinSourceHeight { get; init; }
    public int MaxLength { get; init; }
    public int MinLength { get; init; }
}

/// <summary>Which terrain id each generated band maps to.</summary>
public sealed record TerrainMapping
{
    public string DeepWater { get; init; } = "";
    public string Water { get; init; } = "";
    public string Beach { get; init; } = "";
    public string Grass { get; init; } = "";
    public string Forest { get; init; } = "";
    public string Hills { get; init; } = "";
    public string Mountain { get; init; } = "";
    public string River { get; init; } = "";
}

public sealed record WorldGenSettings
{
    public int Width { get; init; }
    public int Height { get; init; }
    /// <summary>Size of one internal map cell in metres. The grid is never shown to the player.</summary>
    public double CellSize { get; init; }
    public NoiseSettings Elevation { get; init; } = new();
    public NoiseSettings Moisture { get; init; } = new();
    public ElevationLevels Levels { get; init; } = new();
    public double ForestMoisture { get; init; }
    public RiverSettings Rivers { get; init; } = new();
    public TerrainMapping Terrain { get; init; } = new();
    /// <summary>Side of the square area (metres) that must be fully buildable at the start position.</summary>
    public double StartAreaSize { get; init; }
}
