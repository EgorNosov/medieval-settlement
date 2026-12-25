namespace Settlement.Simulation.Population;

/// <summary>Ages in words.</summary>
public static class AgeWords
{
    /// <summary>«1 рік», «23 роки», «11 років».</summary>
    public static string Years(int n) => $"{n} {(n % 100 is >= 11 and <= 14 ? "років" : (n % 10) switch { 1 => "рік", >= 2 and <= 4 => "роки", _ => "років" })}";
}
