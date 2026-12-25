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

    private static readonly string[] Others = ["news.html", "roadmap.html", "help.html"];
    private static string Read(string page) => File.ReadAllText(Path.Combine(Site, page)).Replace("\r\n", "\n");

    [Fact]
    public void Links_and_pictures_of_every_page_are_there()
    {
        foreach (var name in Others.Append("index.html"))
        {
            var html = Read(name);
            Assert.DoesNotMatch("(?:src|rel=\"stylesheet\" href)=\"(?:https?:)?//", html); // nothing is fetched from strangers
            foreach (Match m in Regex.Matches(html, "(?:href|src)=\"(?!https://)([^\"#]*)(?:#([^\"]+))?\""))
            {
                var (file, id) = (m.Groups[1].Value == "" ? name : m.Groups[1].Value, m.Groups[2].Value);
                Assert.True(File.Exists(Path.Combine(Site, file)), $"{name}: {file}");
                if (id != "") Assert.True(Read(file).Contains($"id=\"{id}\""), $"{name}: {file}#{id}");
            }
        }
        Assert.All(Others, o => Assert.Contains($"href=\"{o}\"", Page));
    }

    [Fact]
    public void Help_names_the_keys_of_the_game()
    {
        var help = Read("help.html");
        var told = string.Join(" ", Regex.Matches(help[help.IndexOf("class=\"keys\"", StringComparison.Ordinal)..], "<dt>(.+?)</dt>").Select(m => m.Groups[1].Value));
        var words = told.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        var code = File.ReadAllText(Path.Combine(TestData.RepoRoot, "game", "src", "Controls", "InputActions.cs"));
        var keys = Regex.Matches(code, @"new\(\w+, "".+?"", nameof\(Key\.(\w+)\)\)").Select(m => m.Groups[1].Value).ToList();
        Assert.True(keys.Count >= 15);
        Assert.All(keys, k => Assert.Contains(k == "Space" ? "Пробіл" : k.Length == 4 && k.StartsWith("Key") ? k[3..] : k, words));
    }

    [Fact]
    public void Newest_post_tells_of_the_version_offered()
    {
        var project = File.ReadAllText(Path.Combine(TestData.RepoRoot, "game", "project.godot"));
        var version = Regex.Match(project, "config/version=\"(.+?)\"").Groups[1].Value;
        Assert.Contains($"<h2>Версія {version}", Read("news.html"));
    }
}
