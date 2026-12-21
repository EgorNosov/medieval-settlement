using System.Text.RegularExpressions;

namespace Settlement.Tests;

/// <summary>
/// Guards the module layering from docs/ARCHITECTURE.md by scanning <c>using</c> directives:
///   data modules (Buildings, Roads, Resources, Construction, Navigation, Population)
///   → World → Systems / Commands → Engine.
/// A lower layer must never use a higher one, data modules must not form cycles,
/// and the pure C# projects must not touch Godot.
/// </summary>
public partial class ArchitectureTests
{
    private static readonly string[] DataModules =
        ["Buildings", "Roads", "Resources", "Construction", "Navigation", "Population", "Economy", "Climate", "Farming", "Research", "Trade",
         "Military", "Threats", "Creative", "Diplomacy"];

    private static int Layer(string module) => module switch
    {
        "World" => 1,
        "Systems" or "Commands" => 2,
        "Engine" => 3,
        "Persistence" => 4,
        _ => 0,
    };

    [GeneratedRegex(@"^\s*using\s+(?:static\s+)?([\w\.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex UsingRegex();

    private static IEnumerable<(string Module, string File, string Namespace)> Usings(string project)
    {
        var root = Path.Combine(TestData.RepoRoot, "src", project);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(root, file);
            if (rel.StartsWith("bin") || rel.StartsWith("obj")) continue;
            var module = rel.Contains(Path.DirectorySeparatorChar) ? rel[..rel.IndexOf(Path.DirectorySeparatorChar)] : "";
            foreach (Match m in UsingRegex().Matches(File.ReadAllText(file)))
                yield return (module, rel, m.Groups[1].Value);
        }
    }

    [Fact]
    public void SimulationLayersOnlyDependDownwards()
    {
        var violations = Usings("Settlement.Simulation")
            .Where(u => u.Namespace.StartsWith("Settlement.Simulation."))
            .Select(u => (u.File, u.Module, Target: u.Namespace.Split('.')[2]))
            .Where(u => u.Target != u.Module)
            .Where(u => Layer(u.Target) > Layer(u.Module) || (Layer(u.Module) == 2 && Layer(u.Target) == 2))
            .Select(u => $"{u.File}: {u.Module} -> {u.Target}")
            .ToList();
        Assert.True(violations.Count == 0, string.Join("\n", violations));
    }

    [Fact]
    public void DataModulesHaveNoCycles()
    {
        var edges = Usings("Settlement.Simulation")
            .Where(u => DataModules.Contains(u.Module) && u.Namespace.StartsWith("Settlement.Simulation."))
            .Select(u => (From: u.Module, To: u.Namespace.Split('.')[2]))
            .Where(e => e.From != e.To && DataModules.Contains(e.To))
            .Distinct()
            .ToList();

        // Kahn's algorithm: every node must be removable.
        var remaining = DataModules.ToHashSet();
        var removed = true;
        while (removed)
        {
            removed = false;
            foreach (var m in remaining.Order(StringComparer.Ordinal).ToList())
                if (!edges.Any(e => e.From == m && remaining.Contains(e.To)))
                {
                    remaining.Remove(m);
                    removed = true;
                }
        }
        Assert.True(remaining.Count == 0, "cycle among: " + string.Join(", ", remaining));
    }

    [Theory]
    [InlineData("Settlement.Core")]
    [InlineData("Settlement.Simulation")]
    [InlineData("Settlement.Presentation")]
    public void PureProjectsDoNotUseGodot(string project) =>
        Assert.DoesNotContain(Usings(project), u => u.Namespace.StartsWith("Godot"));

    [Fact]
    public void CoreDoesNotUseSimulation() =>
        Assert.DoesNotContain(Usings("Settlement.Core"), u => u.Namespace.StartsWith("Settlement.Simulation"));

    [Theory]
    [InlineData("Settlement.Core")]
    [InlineData("Settlement.Simulation")]
    public void GameRulesDoNotKnowHowTheyAreDrawn(string project) =>
        Assert.DoesNotContain(Usings(project), u => u.Namespace.StartsWith("Settlement.Presentation"));

    /// <summary>
    /// Stage R9: the simulation alone decides a building's condition. The look has no condition
    /// type of its own and nothing in it computes one (no method returns a condition).
    /// </summary>
    [Fact]
    public void ThePresentationNeverDecidesABuildingsCondition()
    {
        var presentation = typeof(Settlement.Presentation.Buildings.ConditionLook).Assembly;
        var condition = typeof(Settlement.Simulation.Buildings.BuildingCondition);
        Assert.DoesNotContain(presentation.GetTypes(), t => t.Name == condition.Name);
        var deciders = presentation.GetTypes()
            .SelectMany(t => t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
            .Where(m => m.ReturnType == condition && !m.IsSpecialName)
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .ToList();
        Assert.True(deciders.Count == 0, "the look decides a condition in: " + string.Join(", ", deciders));
    }
}
