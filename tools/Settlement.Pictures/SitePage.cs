using System.Net;
using System.Text;
using Settlement.Core.Defs;

namespace Settlement.Pictures;

/// <summary>
/// The parts of the site's page that come from the game's data: neighbours and buildings, between
/// "name:begin" and "name:end" comments. SitePageTests fails when the page falls behind the data.
/// </summary>
public static class SitePage
{
    public static string Fill(string html, DefDatabase defs)
    {
        html = Between(html, "factions", "folk", defs.Diplomacy.Factions.Select(f =>
            $"<li style=\"--flag: {Text(f.Color)}\"><strong>{Text(f.Name)}</strong>{Text(f.Description)}</li>"));
        return Between(html, "buildings", "build", defs.Buildings.Select(b =>
            $"<li><img src=\"img/{Text(b.Id)}.png\" alt=\"\" width=\"96\" height=\"96\" loading=\"lazy\">{Text(b.Name)}</li>"));
    }

    private static string Text(string s) => WebUtility.HtmlEncode(s).Replace("&#39;", "'");

    private static string Between(string html, string name, string list, IEnumerable<string> items)
    {
        var (begin, end) = ($"<!-- {name}:begin -->", $"<!-- {name}:end -->");
        var (from, to) = (html.IndexOf(begin, StringComparison.Ordinal), html.IndexOf(end, StringComparison.Ordinal));
        if (from < 0 || to < from) throw new InvalidDataException($"no place for {name} in the page");
        var text = new StringBuilder($"\n    <ul class=\"{list}\">\n");
        foreach (var item in items) text.Append("      ").Append(item).Append('\n');
        return html[..(from + begin.Length)] + text + "    </ul>\n    " + html[to..];
    }
}
