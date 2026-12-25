using System.Text.RegularExpressions;
using Settlement.Pictures;

namespace Settlement.Tests;

/// <summary>The site must not promise what the game has not: its lists and version come from the game.</summary>
public class SitePageTests
{
    private static readonly string Site = Path.Combine(TestData.RepoRoot, "site");
    private static readonly string Page = File.ReadAllText(Path.Combine(Site, "index.html")).Replace("\r\n", "\n");

    [Fact]
    public void Lists_of_the_page_follow_the_data() =>
        Assert.True(SitePage.Fill(Page, TestData.Defs) == Page,
            "run: dotnet run --project tools/Settlement.Pictures -- site site");

    [Fact]
    public void Page_offers_the_version_of_the_game()
    {
        var project = File.ReadAllText(Path.Combine(TestData.RepoRoot, "game", "project.godot"));
        var version = Regex.Match(project, "config/version=\"(.+?)\"").Groups[1].Value;
        Assert.Contains($"<span data-version>{version}</span>", Page);
        var files = Regex.Matches(Page, "data-file=\"(.+?)\" href=\"(.+?)\"");
        Assert.Equal(2, files.Count);
        foreach (Match m in files) Assert.EndsWith($"/v{version}/MedievalSettlement-{version}-{m.Groups[1].Value}", m.Groups[2].Value);
    }

    [Fact]
    public void Everything_shown_is_in_the_folder_of_the_site()
    {
        var style = File.ReadAllText(Path.Combine(Site, "style.css"));
        var script = File.ReadAllText(Path.Combine(Site, "site.js"));
        var used = Regex.Matches(Page, "(?:src|href|content)=\"((?:img|fonts)/[^\"]+|[a-z]+\\.(?:css|js))\"").Select(m => m.Groups[1].Value)
            .Concat(Regex.Matches(style, @"url\((.+?)\)").Select(m => m.Groups[1].Value))
            .Concat(Regex.Matches(script, "^  ([a-z]+): \"", RegexOptions.Multiline).Select(m => $"img/{m.Groups[1].Value}.webp"));
        Assert.All(used.Distinct(), file => Assert.True(File.Exists(Path.Combine(Site, file)), file));
        Assert.DoesNotMatch("(?:src|rel=\"stylesheet\" href)=\"(?:https?:)?//", Page); // nothing is fetched from strangers
    }

    [Fact]
    public void Links_within_the_page_lead_somewhere() =>
        Assert.All(Regex.Matches(Page, "href=\"#(.+?)\""), m => Assert.Contains($"id=\"{m.Groups[1].Value}\"", Page));
}
