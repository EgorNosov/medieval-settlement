namespace Settlement.Simulation.World;

/// <summary>How fast goods go bad (stage С1): the goods, the season and the place they lie in.</summary>
public static class SpoilRules
{
    /// <summary>Share of the stock lost per day now in a place with this factor (1 = an ordinary storehouse).</summary>
    public static double PerDay(GameWorld w, string resource, double place = 1) =>
        w.Defs.Resource(resource).SpoilPerDay * w.Season.Spoil * place;

    /// <summary>Goods that must be eaten soon: they go to a cellar first and are eaten first.</summary>
    public static bool IsQuick(GameWorld w, string resource) => w.Defs.Resource(resource).SpoilPerDay >= w.Defs.Storing.QuickSpoil;

    /// <summary>How soon goods have to be eaten: their spoilage if it is quick, 0 for all that keep.</summary>
    public static double Haste(GameWorld w, string resource) => IsQuick(w, resource) ? w.Defs.Resource(resource).SpoilPerDay : 0;

    /// <summary>The slowest spoiling among the finished stores of the settlement.</summary>
    public static double BestPlace(GameWorld w) =>
        w.Storages().Select(x => w.Defs.Building(x.Building.DefId).SpoilFactor).DefaultIfEmpty(1).Min();
}
