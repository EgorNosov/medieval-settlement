using System.Text.RegularExpressions;
using Settlement.Pictures;

namespace Settlement.Tests;

/// <summary>The wiki is made from data/defs: it must say what the game does now, and every link in it must lead somewhere.</summary>
public class WikiTests
{
    private static readonly string Folder = Path.Combine(TestData.RepoRoot, "site", "wiki");
    private static readonly IReadOnlyDictionary<string, string> Pages = Wiki.Pages(TestData.Defs);

    [Fact]
    public void Pages_follow_the_data()
    {
        Assert.Equal(Pages.Keys.Order(StringComparer.Ordinal), Directory.GetFiles(Folder, "*.html").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
        Assert.All(Pages, p => Assert.True(File.ReadAllText(Path.Combine(Folder, p.Key)).Replace("\r\n", "\n") == p.Value,
            $"{p.Key} is behind; run: dotnet run --project tools/Settlement.Pictures -- wiki site"));
    }

    [Fact]
    public void Every_link_and_picture_is_there()
    {
        foreach (var (name, html) in Pages)
        {
            foreach (Match m in Regex.Matches(html, "(?:href|src)=\"([^\"#]*)(?:#([^\"]+))?\""))
            {
                var (file, id) = (m.Groups[1].Value == "" ? name : m.Groups[1].Value, m.Groups[2].Value);
                Assert.DoesNotContain("//", file); // nothing is fetched from strangers
                Assert.True(File.Exists(Path.Combine(Folder, file)), $"{name}: {file}");
                if (id != "") Assert.True(Pages[file].Contains($"id=\"{id}\""), $"{name}: {file}#{id}");
            }
            var ids = Regex.Matches(html, " id=\"(.+?)\"").Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(ids.Distinct(), ids);
        }
    }

    [Fact]
    public void Everything_in_the_game_can_be_found()
    {
        var d = TestData.Defs;
        var names = d.Buildings.Select(b => b.Name).Concat(d.Resources.Select(r => r.Name)).Concat(d.Races.Select(r => r.Name))
            .Concat(d.Units.Select(u => u.Name)).Concat(d.Threats.Enemies.Select(e => e.Name)).Concat(d.Factions.Select(f => f.Name));
        Assert.All(names, n => Assert.Contains($">{n}</a> <span>", Pages["index.html"]));
    }

    [Fact]
    public void Numbers_come_from_the_data()
    {
        var changed = Wiki.Pages(new(TestData.Defs.Set with { Calendar = TestData.Defs.Calendar with { SecondsPerDay = 120 } }));
        Assert.Contains("а доба — 5 хвилин ", Pages["index.html"]);
        Assert.Contains("а доба — 2 хвилини ", changed["index.html"]);
    }
}
