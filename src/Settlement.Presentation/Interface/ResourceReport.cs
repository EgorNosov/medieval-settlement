using Settlement.Core.Defs;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

public enum ResourceUseKind { Recipe, Need, Fuel, Tools, Equipment, Construction }

/// <summary>A kind of building that gives a resource and those of it that stand finished, by id.</summary>
public sealed record ResourceMaker(BuildingDef Def, IReadOnlyList<BuildingId> Standing);

/// <summary>What a resource goes to. <paramref name="Id"/> names the building type, the need or the unit; empty for the rest.</summary>
/// <param name="Amount">Units still to be brought to the sites (construction only).</param>
public sealed record ResourceUse(ResourceUseKind Kind, string Id, int Amount = 0);

/// <summary>Who makes a resource, where it goes and where it lies (stage R12c). Reads the data and the world only.</summary>
public sealed record ResourceReport(IReadOnlyList<ResourceMaker> Makers, IReadOnlyList<ResourceUse> Uses, IReadOnlyList<(BuildingId Building, int Amount)> Stores)
{
    public static ResourceReport Of(GameWorld w, string resource)
    {
        var defs = w.Defs;
        var grown = defs.Crops.Any(c => c.Resource == resource);
        var makers = defs.Buildings
            .Where(d => w.ProductsOf(d).Contains(resource) || grown && d.Farming is not null)
            .Select(d => new ResourceMaker(d, [.. w.Buildings.Where(b => b.DefId == d.Id && w.IsComplete(b.Id)).Select(b => b.Id).OrderBy(id => id.Value)]))
            .ToList();

        var uses = new List<ResourceUse>();
        var def = defs.Resource(resource);
        uses.AddRange(defs.Needs.Where(n => def.Needs.ContainsKey(n.Id)).Select(n => new ResourceUse(ResourceUseKind.Need, n.Id)));
        if (def.BurnDays > 0) uses.Add(new ResourceUse(ResourceUseKind.Fuel, ""));
        uses.AddRange(defs.Buildings.Where(d => defs.RecipeFor(d.Id) is { } r && r.Inputs.ContainsKey(resource)).Select(d => new ResourceUse(ResourceUseKind.Recipe, d.Id)));
        if (defs.Population.ToolResource == resource) uses.Add(new ResourceUse(ResourceUseKind.Tools, ""));
        uses.AddRange(defs.Units.Where(u => u.Equipment.ContainsKey(resource)).Select(u => new ResourceUse(ResourceUseKind.Equipment, u.Id)));
        if (defs.Buildings.Any(d => d.Cost.ContainsKey(resource) || d.Levels.Any(l => l.Cost.ContainsKey(resource))))
            uses.Add(new ResourceUse(ResourceUseKind.Construction, "",
                w.ConstructionSites().Sum(x => Math.Max(0, x.Site.Required.GetValueOrDefault(resource) - x.Site.DeliveredAmount(resource)))));

        var stores = w.Storages().Select(x => (x.Building.Id, Amount: x.Storage.Amount(resource))).Where(x => x.Amount > 0)
            .OrderByDescending(x => x.Amount).ThenBy(x => x.Id.Value).ToList();
        return new ResourceReport(makers, uses, stores);
    }
}
