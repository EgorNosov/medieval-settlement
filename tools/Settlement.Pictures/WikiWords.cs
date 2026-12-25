using System.Globalization;
using System.Net;
using System.Text;
using Settlement.Core.Defs;

namespace Settlement.Pictures;

/// <summary>Words, numbers and links the wiki's pages are made of.</summary>
public sealed partial class Wiki
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    private static string T(string s) => WebUtility.HtmlEncode(s).Replace("&#39;", "'");
    private static string N(double v) => v.ToString("0.##", Uk);
    /// <summary>A share as whole per cent.</summary>
    private static string P(double share) => (share * 100).ToString("0.#", Uk) + "\u00a0%";
    /// <summary>A factor as a change: 1.3 → "+30 %".</summary>
    private static string Change(double factor) => (factor >= 1 ? "+" : "−") + P(Math.Abs(factor - 1));
    private static string Signed(double v) => v == 0 ? "0" : (v > 0 ? "+" : "−") + N(Math.Abs(v));

    /// <summary>The number with the right form of the word: 1 день, 2 дні, 5 днів, 1,5 дня.</summary>
    private static string Count(double n, string one, string few, string many, string? part = null)
    {
        if (n != Math.Floor(n)) return $"{N(n)} {part ?? few}";
        var (tens, last) = ((long)n % 100, (long)n % 10);
        return $"{N(n)} {(tens is >= 11 and <= 14 ? many : last == 1 ? one : last is >= 2 and <= 4 ? few : many)}";
    }

    private static string Days(double n) => Count(n, "день", "дні", "днів", "дня");
    private static string People(double n) => Count(n, "людина", "людини", "людей", "людини");
    private static string Coins(double n) => Count(n, "монета", "монети", "монет", "монети");

    private ResourceDef Goods(string id) => _d.Resources.First(r => r.Id == id);
    private BuildingDef Building(string id) => _d.Buildings.First(b => b.Id == id);

    private string LinkGoods(string id) => $"<a href=\"goods.html#{T(id)}\">{T(Goods(id).Name)}</a>";
    private string LinkBuilding(string id) => $"<a href=\"buildings.html#{T(id)}\">{T(Building(id).Name)}</a>";
    /// <summary>The same in the middle of a sentence.</summary>
    private string InText(string building) => $"<a href=\"buildings.html#{T(building)}\">{T(Low(Building(building).Name))}</a>";
    private static string Low(string name) => name[..1].ToLower(Uk) + name[1..];
    private static string When(SeasonDef s) => s.Id switch
    {
        "spring" => "навесні", "summer" => "влітку", "autumn" => "восени", "winter" => "взимку",
        _ => throw new InvalidDataException($"the wiki has no word for the season '{s.Id}'"),
    };
    private static string LinkFaction(FactionDef f) => $"<a href=\"neighbours.html#{T(f.Id)}\">{T(f.Name)}</a>";
    private string Tech(string id) => $"<a href=\"buildings.html#techs\">{T(_d.Techs.First(t => t.Id == id).Name)}</a>";
    private string Season(string id) => T(_d.Seasons.First(s => s.Id == id).Name.ToLower(Uk));
    private string Seasons(IEnumerable<string> ids) => string.Join(", ", ids.Select(Season));

    private string Amount(string id, double n) =>
        $"<span class=\"good\"><img src=\"../img/goods/{T(id)}.png\" alt=\"\" width=\"24\" height=\"24\" loading=\"lazy\">{LinkGoods(id)} {N(n)}</span>";
    private string Amounts(IEnumerable<KeyValuePair<string, int>> goods) => $"<span class=\"goods\">{string.Join(" ", goods.Select(g => Amount(g.Key, g.Value)))}</span>";

    private static string Rows(params (string Name, string? Value)[] rows)
    {
        var text = new StringBuilder("<dl>");
        foreach (var (name, value) in rows)
            if (!string.IsNullOrEmpty(value)) text.Append($"<dt>{name}</dt><dd>{value}</dd>");
        return text.Append("</dl>").ToString();
    }

    private static string Table(string caption, IReadOnlyList<string> head, IEnumerable<IReadOnlyList<string>> rows)
    {
        var text = new StringBuilder($"<div class=\"scroll\" tabindex=\"0\" role=\"region\" aria-label=\"{caption}\"><table><thead><tr>");
        foreach (var h in head) text.Append($"<th scope=\"col\">{h}</th>");
        text.Append("</tr></thead><tbody>\n");
        foreach (var row in rows)
        {
            text.Append($"<tr><th scope=\"row\">{row[0]}</th>");
            foreach (var cell in row.Skip(1)) text.Append($"<td>{cell}</td>");
            text.Append("</tr>\n");
        }
        return text.Append("</tbody></table></div>\n").ToString();
    }

    private static string List(IEnumerable<string> items, string tag = "ul") =>
        $"<{tag}>\n" + string.Concat(items.Select(i => $"<li>{i}</li>\n")) + $"</{tag}>\n";

    /// <summary>One thing with its picture. Its id is where links to it lead.</summary>
    private string Entry(string page, string id, string name, string picture, string body, string kind)
    {
        _entries.Add((name, $"{page}.html#{id}", kind));
        return $"<article class=\"entry\" id=\"{T(id)}\">\n<div class=\"pic\">{picture}</div>\n<div>\n<h3>{T(name)}</h3>\n{body}\n</div>\n</article>\n";
    }

    private static string Picture(string file, string kind = "") =>
        $"<img src=\"../img/{T(file)}.png\" alt=\"\" loading=\"lazy\"{(kind == "" ? "" : $" class=\"{kind}\"")}>";

    /// <summary>A text that must be there for every thing in the data: a new building without one stops the tool (and SitePageTests).</summary>
    private static string Told(IReadOnlyDictionary<string, string> texts, string id) =>
        texts.TryGetValue(id, out var text) ? text : throw new InvalidDataException($"the wiki says nothing about '{id}': add it to WikiTexts.cs");

    private static readonly (string File, string Name)[] Contents =
    [
        ("index", "Вікі"), ("first-year", "Перший рік"), ("food", "Їжа й поля"), ("people", "Люди"), ("buildings", "Будівлі"),
        ("goods", "Товари й ремесла"), ("weather", "Пори року й погода"), ("threats", "Напасті й військо"), ("neighbours", "Сусіди"),
    ];

    private static string Shell(string file, string title, string lead, string body)
    {
        var links = string.Concat(Contents.Select(c => $"      <a href=\"{c.File}.html\"{(c.File == file ? " aria-current=\"page\"" : "")}>{c.Name}</a>\n"));
        var top = file == "index" ? "Вікі гри Medieval Settlement" : $"{title} — вікі Medieval Settlement";
        return $"""
            <!DOCTYPE html>
            <html lang="uk">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{top}</title>
            <meta name="description" content="{T(lead)}">
            <meta name="theme-color" content="#2b1c12">
            <link rel="icon" href="../img/icon.png">
            <link rel="stylesheet" href="../style.css">
            <link rel="stylesheet" href="wiki.css">
            <script src="wiki.js" defer></script>
            </head>
            <body>
            <!-- Made by tools/Settlement.Pictures from data/defs: change the texts there, not here. -->
            <a class="skip" href="#content">До змісту</a>
            <div class="wiki">
              <header>
                <a class="home" href="../index.html">Medieval Settlement</a>
                <nav aria-label="Сторінки вікі">
            {links}    </nav>
              </header>
              <main class="sheet" id="content">
            <h1>{title}</h1>
            <p class="lead">{lead}</p>
            {body}
              </main>
            </div>
            </body>
            </html>

            """.Replace("\r\n", "\n");
    }
}
