using Settlement.Presentation.Interface;
using Settlement.Simulation.Threats;

namespace Settlement.Tests.Presentation;

/// <summary>Picture quality, keys, camera bookmarks, parts of the history (stage R12e).</summary>
public class SettingsTests
{
    private static KeyMap Keys() => new([new("road", "дорога", "R"), new("pause", "пауза", "Space"), new("demolish", "знесення", "X")], ["Escape", "Left"]);

    [Fact]
    public void EveryActionKeepsOneKeyOfItsOwn()
    {
        var keys = Keys();
        Assert.True(keys.Bind("road", "T", out var swapped));
        Assert.Null(swapped);
        Assert.True(keys.Bind("road", "X", out swapped)); // demolish had it: they change places
        Assert.Equal("demolish", swapped!.Id);
        Assert.Equal(("X", "T"), (keys["road"], keys["demolish"]));
        Assert.False(keys.Bind("road", "Escape", out _));
        Assert.True(keys.Bind("road", "X", out swapped));
        Assert.Null(swapped);
        Assert.Equal(3, keys.Actions.Select(a => keys[a.Id]).Distinct().Count());
        keys.Reset();
        Assert.Empty(keys.Changes());
    }

    [Fact]
    public void KeysGoThroughTheSettingsFile()
    {
        var keys = Keys();
        keys.Bind("road", "X", out _);
        var changes = keys.Changes();
        Assert.Equal(["demolish", "road"], changes.Keys);
        var read = Keys();
        read.Load(changes, _ => true);
        Assert.Equal(("X", "R", "Space"), (read["road"], read["demolish"], read["pause"]));

        read.Load(new Dictionary<string, string> { ["road"] = "Nonsense", ["fly"] = "F", ["pause"] = "Escape", ["demolish"] = "D" }, k => k != "Nonsense");
        Assert.Equal(("R", "Space", "D"), (read["road"], read["pause"], read["demolish"]));
        read.Load(new Dictionary<string, string> { ["road"] = "X" }, _ => true); // two actions on one key
        Assert.Empty(read.Changes());
        read.Load(null, _ => true);
        Assert.Empty(read.Changes());
    }

    [Fact]
    public void BookmarksBelongToAMap()
    {
        var maps = new List<MapBookmarks>();
        var marks = new CameraBookmarks(maps);
        marks.Set(7, 1, new CameraBookmark(10, 20, 1.5));
        marks.Set(7, 2, new CameraBookmark(1, 2, 1));
        marks.Set(7, 9, new CameraBookmark(1, 2, 1)); // no such number
        marks.Set(8, 1, new CameraBookmark(5, 5, 1));
        Assert.Equal([1, 2], marks.Of(7).Keys);
        Assert.Equal(new CameraBookmark(10, 20, 1.5), marks.Of(7)[1]);
        Assert.Empty(marks.Of(9));
        var read = System.Text.Json.JsonSerializer.Deserialize<List<MapBookmarks>>(System.Text.Json.JsonSerializer.Serialize(maps))!;
        Assert.Equal(marks.Of(7), new CameraBookmarks(read).Of(7));

        for (var seed = 100ul; seed < 100 + CameraBookmarks.MapsKept - 1; seed++) marks.Set(seed, 1, new CameraBookmark(0, 0, 1));
        Assert.Equal(CameraBookmarks.MapsKept, maps.Count);
        Assert.Empty(marks.Of(7)); // the oldest map is forgotten
        Assert.NotEmpty(marks.Of(8));
    }

    [Fact]
    public void TheHistoryIsReadInParts()
    {
        bool Shows(string id, HistoryKind kind, bool bad = false) => HistoryFilter.Shows(TestData.Defs, new LogEntry(0, id, "") { Bad = bad }, kind);
        foreach (var id in new[] { "built:house", "destroyed", "wolves", "arrived", LogEntry.Diplomacy }) Assert.True(Shows(id, HistoryKind.All));
        Assert.True(Shows("wolves", HistoryKind.Trouble)); // the raid is over: good news, but of the same trouble
        Assert.True(Shows("died", HistoryKind.Trouble, bad: true));
        Assert.False(Shows("migrants", HistoryKind.Trouble));
        Assert.False(Shows("built:house", HistoryKind.Trouble));
        Assert.True(Shows("built:house", HistoryKind.Building) && Shows("upgraded:house", HistoryKind.Building) && Shows("destroyed", HistoryKind.Building));
        Assert.False(Shows("arrived", HistoryKind.Building));
        Assert.True(Shows(LogEntry.Diplomacy, HistoryKind.Diplomacy) && Shows(LogEntry.Battle, HistoryKind.Diplomacy) && Shows("war_x", HistoryKind.Diplomacy));
        Assert.True(Shows("war_x", HistoryKind.Trouble));
        Assert.False(Shows("wolves", HistoryKind.Diplomacy));
    }

    [Fact]
    public void QualityLevelsComeFromTheData()
    {
        var look = GraphicsLook.Parse(File.ReadAllText(Path.Combine(TestData.RepoRoot, "data", "visuals", GraphicsLook.FileName)));
        Assert.Equal(["high", "medium", "low"], look.Levels.Select(l => l.Id));
        // The best level hides nothing, and no level is richer than the one before it.
        Assert.Equal(new GraphicsLevel("high", "висока"), look.Levels[0]);
        foreach (var (better, worse) in look.Levels.Zip(look.Levels.Skip(1)))
            Assert.True(worse.Grass <= better.Grass && worse.MinPixels >= better.MinPixels && (!worse.PlantShadows || better.PlantShadows));
        Assert.Equal("high", look.Level("nonsense").Id);
        Assert.Equal("medium", look.After("high").Id);
        Assert.Equal("high", look.After("low").Id);
        Assert.Throws<InvalidDataException>(() => GraphicsLook.Parse("""{ "levels": [] }"""));
        Assert.Throws<InvalidDataException>(() => GraphicsLook.Parse("""{ "levels": [ { "id": "a", "name": "a", "grass": 2 } ] }"""));
        Assert.Throws<InvalidDataException>(() => GraphicsLook.Parse("""{ "levels": [ { "id": "a", "name": "a", "gras": 1 } ] }"""));
    }
}
