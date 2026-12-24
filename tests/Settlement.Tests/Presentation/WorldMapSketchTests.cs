using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.World;

namespace Settlement.Tests.Presentation;

/// <summary>Factions stage Ф2: the picture of the wider world and the words of the diplomacy window.</summary>
public class WorldMapSketchTests
{
    private static readonly Dictionary<string, Landmark> Lands = new() { ["lisovyky"] = Landmark.Tree, ["brama"] = Landmark.Mountain };

    [Fact]
    public void TheMapIsTheSameEveryTimeAndKeepsTownsClear()
    {
        var w = TestData.FlatWorld(40);
        var (a, b) = (new WorldMapSketch(w, Lands), new WorldMapSketch(w, Lands));
        Assert.Equal(a.Signs, b.Signs);
        Assert.Equal(a.River, b.River);
        Assert.True(a.Signs.Count > 60, $"{a.Signs.Count} signs");
        foreach (var f in w.Diplomacy.Factions)
            foreach (var t in f.Towns)
                Assert.All(a.Signs, s => Assert.True(s.At.DistanceTo(t.Position) > 4, $"{s} stands on {t.Name}"));
        Assert.Equal(w.Diplomacy.Factions.Sum(f => f.Towns.Count), a.Roads.Count);
        // Mountains stand by the dwarfs, and nowhere else.
        var brama = w.Diplomacy.Get("brama")!;
        Assert.Contains(a.Signs, s => s.Kind == Landmark.Mountain);
        Assert.All(a.Signs.Where(s => s.Kind == Landmark.Mountain), s => Assert.True(brama.Towns.Min(t => t.Position.DistanceTo(s.At)) < 11));
    }

    [Fact]
    public void TravellersFollowTheRoadAndTheDaysRunDown()
    {
        Vec2 from = new(10, 10), to = new(60, 40);
        Assert.Equal(from, WorldMapSketch.Along(from, to, 0));
        Assert.True(WorldMapSketch.Along(from, to, 1).DistanceTo(to) < 1e-9);
        Assert.True(WorldMapSketch.Along(from, to, 0.3).DistanceTo(WorldMapSketch.Along(to, from, 0.7)) < 1e-9, "the same road both ways");

        var j = new Journey { From = from, To = to, StartDay = 5, ArrivesDay = 8 };
        Assert.Equal(0, WorldMapSketch.Progress(j, 5));
        Assert.Equal(0.5, WorldMapSketch.Progress(j, 6.5), 9);
        Assert.Equal([3, 3, 2, 1, 1], new[] { 5, 5.4, 6, 7.9, 8 }.Select(t => WorldMapSketch.DaysLeft(j, t)));
    }

    [Fact]
    public void NamesDoNotLieOnEachOther()
    {
        MapName N(double x, double y) => new(new Vec2(x, y), 60, 14, 8);
        var at = NamePlacer.Place([N(100, 100), N(120, 100), N(5, 60), N(100, 195)], 200, 200);
        Assert.Equal(new Vec2(70, 108), at[0]);
        Assert.Equal(new Vec2(90, 78), at[1]); // below there is no room any more
        Assert.Equal(new Vec2(2, 68), at[2]); // moved in from the edge
        Assert.Equal(new Vec2(70, 173), at[3]);
        // So crowded that a name is left out.
        Assert.Contains(NamePlacer.Place(Enumerable.Range(0, 8).Select(i => N(100 + i, 100)).ToList(), 200, 200), p => p is null);
    }

    [Fact]
    public void TheReasonsAddUpToTheAttitude()
    {
        var w = TestData.FlatWorld(40);
        var f = w.Diplomacy.Get("lypova")!;
        FactionLore.Remember(w, f, DeedKind.Gift, 6, "bread", 10);
        FactionLore.Remember(w, f, DeedKind.SupportedEnemy, -15, "chornogor");
        f.Attitude += 3; // something older than its memory
        var reasons = FactionWords.Reasons(w, f);
        Assert.Equal(f.Attitude, reasons.Sum(r => r.Now), 6);
        Assert.Equal("Їхня вдача", reasons[0].Text);
        Assert.Equal("День 1: ви підтримали їхнього ворога, «Баронство Чорногор»", reasons[1].Text);
        Assert.Equal("День 1: ваш подарунок, Хліб 10", reasons[2].Text);
        Assert.Equal("Давні справи", reasons[3].Text);
        foreach (var kind in Enum.GetValues<DeedKind>()) Assert.NotEmpty(FactionWords.Deed(w, new Deed { Kind = kind }));
        Assert.Equal(["+6", "−2.5", "0", "+12"], new[] { 6, -2.5, 0.01, 12.3 }.Select(FactionWords.Signed));
    }

    [Fact]
    public void AnArmyIsCountedOnlyByThoseWhoKnow()
    {
        var w = TestData.FlatWorld(40);
        var f = w.Diplomacy.Get("chornogor")!;
        var j = new Journey { Faction = f.Id, Kind = PartyKind.Army, Count = 6, StartDay = 0, ArrivesDay = 2 };
        Assert.Equal("Військо проти вас · Баронство Чорногор · воїнів 5–10 · 2 дн.", FactionWords.March(w, j, 0));
        FactionLore.Learn(w, f);
        Assert.Contains("воїнів 6 ·", FactionWords.March(w, j, 0));
        j.Target = "lisovyky";
        Assert.Contains("іде на «Лісові общини»", FactionWords.March(w, j, 0));
        Assert.Equal("до 5", FactionWords.Number(FactionLore.Rough(3)));
    }
}
