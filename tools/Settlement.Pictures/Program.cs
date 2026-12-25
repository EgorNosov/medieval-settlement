using Settlement.Core.Defs;
using Settlement.Pictures;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Interface;

// Pictures of the game for what stands around it: the installer now, the site later. Drawn by the
// same code and data as in the game (IconArt, data/visuals), so they never differ from it.
//   dotnet run --project tools/Settlement.Pictures -- icons <folder> [size]     every building and resource, PNG
//   dotnet run --project tools/Settlement.Pictures -- site <folder>             icons, parchment and wood into its img/, lists into its index.html, the wiki
//   dotnet run --project tools/Settlement.Pictures -- installer <folder>        game.ico, game.png, side.bmp, header.bmp
if (args.Length < 2)
{
    Console.Error.WriteLine("usage: icons <folder> [size] | site <folder> | installer <folder>");
    return 2;
}
var root = AppContext.BaseDirectory;
while (!Directory.Exists(Path.Combine(root, "data", "defs")))
    root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException("data/defs");
var defs = DefDatabase.LoadFromDirectory(Path.Combine(root, "data", "defs"));
var visuals = VisualCatalog.LoadFromDirectory(Path.Combine(root, "data", "visuals"), defs);
var folder = args[1];
Directory.CreateDirectory(folder);

switch (args[0])
{
    case "wiki": // only the pages, without the pictures: quick
        foreach (var (name, html) in Wiki.Pages(defs)) Save("wiki/" + name, System.Text.Encoding.UTF8.GetBytes(html));
        break;
    case "icons":
        var size = args.Length > 2 ? int.Parse(args[2]) : 256;
        foreach (var b in defs.Buildings) Save($"building_{b.Id}.png", Files.Png(IconArt.Building(b, visuals, size)));
        foreach (var r in defs.Resources) Save($"resource_{r.Id}.png", Files.Png(IconArt.Resource(r, visuals, size)));
        break;
    case "site":
        Directory.CreateDirectory(Path.Combine(folder, "img"));
        var page = Path.Combine(folder, "index.html");
        File.WriteAllText(page, SitePage.Fill(File.ReadAllText(page), defs));
        foreach (var (name, html) in Wiki.Pages(defs)) Save("wiki/" + name, System.Text.Encoding.UTF8.GetBytes(html));
        // At twice the size they are shown at, for sharp screens.
        foreach (var b in defs.Buildings) Save($"img/{b.Id}.png", Files.Png(IconArt.Building(b, visuals, 192)));
        Save("img/panel.png", Files.Png(PanelArt.Panel(visuals.Interface.Colours).Image));
        foreach (var look in new[] { ButtonLook.Normal, ButtonLook.Hover, ButtonLook.Pressed })
            Save($"img/button_{look.ToString().ToLowerInvariant()}.png", Files.Png(PanelArt.Button(visuals.Interface.Colours, look).Image));
        foreach (var r in defs.Resources) Save($"img/goods/{r.Id}.png", Files.Png(IconArt.Resource(r, visuals, 64)));
        foreach (var (name, image) in new Portraits(defs, Path.Combine(root, "data", "visuals")).All()) Save($"img/people/{name}.png", Files.Png(image));
        break;
    case "installer":
        var art = new InstallerArt(defs, visuals);
        Save("game.ico", Files.Ico(new[] { 16, 24, 32, 48, 64, 128, 256 }.Select(art.Icon)));
        Save("game.png", Files.Png(art.Icon(256)));
        Save("side.bmp", Files.Bmp(art.Side(164, 314)));
        Save("header.bmp", Files.Bmp(art.Header(150, 57)));
        break;
    default:
        Console.Error.WriteLine($"unknown: {args[0]}");
        return 2;
}
return 0;

void Save(string name, byte[] bytes)
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, name))!);
    File.WriteAllBytes(Path.Combine(folder, name), bytes);
    Console.WriteLine(name);
}
