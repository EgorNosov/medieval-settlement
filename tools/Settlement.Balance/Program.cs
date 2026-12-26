using System.Collections.Concurrent;
using System.Globalization;
using Settlement.Balance;
using Settlement.Core.Defs;

// Balance check: plays many games by script and prints how the settlements fare.
//   dotnet run -c Release --project tools/Settlement.Balance -- [--styles=careful,slow] [--seeds=1-40]
//     [--days=62] [--start=1] [--soil=1] [--peaceful] [--difficulty=hard] [--csv=<file>] [--battles] [--defs=<folder>]
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var options = args.Select(a => a.TrimStart('-').Split('=', 2)).ToDictionary(a => a[0], a => a.Length > 1 ? a[1] : "true");
string Option(string name, string otherwise) => options.GetValueOrDefault(name, otherwise);

var dir = Option("defs", Path.Combine("data", "defs"));
var defs = DefDatabase.LoadFromDirectory(dir);
if (Option("start", "1") is var start && start != "1") defs = BalanceRun.WithStart(defs, double.Parse(start));
if (Option("soil", "1") is var soil && soil != "1") defs = BalanceRun.WithSoil(defs, double.Parse(soil));
var days = int.Parse(Option("days", "62"));
var range = Option("seeds", "1-20").Split('-').Select(int.Parse).ToArray();
var styles = Option("styles", "careful,slow,careless,fast").Split(',').Select(n => PlayStyle.All.First(s => s.Name == n)).ToList();
var games = (from s in styles from seed in Enumerable.Range(range[0], range[^1] - range[0] + 1) select (Style: s, Seed: (ulong)seed)).ToList();

var results = new ConcurrentBag<BalanceResult>();
Parallel.ForEach(Partitioner.Create(games, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
    g => results.Add(BalanceRun.Play(defs, g.Seed, g.Style, days, threats: !options.ContainsKey("peaceful"), difficulty: options.GetValueOrDefault("difficulty"))));

var marks = new[] { 24, 36, 48, 62, 96, 144 }.Where(d => d <= days).ToList();
Console.WriteLine($"{"style",-9} {"n",3}  {"gone",4} {"<8",3} {">=8",4} {">=20",4}  {"most",4} {"deaths",6} {"starved",7} {"hungry d.",9} {"after 3 d.",10} {"food work",9}  median people on day {string.Join("/", marks)}  births  children  died old  journeymen/masters/families on day {string.Join("/", marks.Where(d => d >= 48))}");
foreach (var style in styles)
{
    var r = results.Where(x => x.Style == style.Name).OrderBy(x => x.Seed).ToList();
    var after = r.Select(x => x.AliveAfterHunger(3)).OfType<double>().ToList();
    Console.WriteLine($"{style.Name,-9} {r.Count,3}  {r.Count(x => x.People == 0),4} {r.Count(x => x.People is > 0 and < 8),3} {r.Count(x => x.People >= 8),4} {r.Count(x => x.People >= 20),4}  "
        + $"{Median(r.Select(x => (double)x.MostPeople)),4:0} {Median(r.Select(x => (double)x.TotalDeaths)),6:0.#} {Median(r.Select(x => (double)x.Starved)),7:0.#} {Median(r.Select(x => (double)x.StarvedDays)),9:0.#} "
        + $"{(after.Count == 0 ? "-" : $"{Median(after):0%} ({after.Count})"),10} {r.Average(x => x.FoodWorkShare),9:0%}  {string.Join("/", marks.Select(d => Median(r.Select(x => (double)x.PeopleOn(d)))))}  {r.Average(x => x.Days[^1].Births):0.0}  {r.Average(x => x.Days[^1].Children):0.0}  {r.Average(x => x.OldAge):0.0}  "
        + string.Join("; ", marks.Where(d => d >= 48).Select(d => r.Where(x => x.Days.Count >= d).Select(x => x.Days[d - 1]).ToList()).Where(x => x.Count > 0).Select(x => $"{x.Average(d => d.Journeymen):0.0}/{x.Average(d => d.Masters):0.0}/{x.Average(d => d.Families):0.0}")));
}

foreach (var style in styles.Where(s => s.UnderArms > 0))
{
    var r = results.Where(x => x.Style == style.Name).OrderBy(x => x.Seed).ToList();
    var war = r.Select(x => x.War).ToList();
    Console.WriteLine($"{style.Name}: storms {war.Average(x => x.Campaigns):0.0} a game, won {war.Sum(x => x.Won) / Math.Max(1.0, war.Sum(x => x.Campaigns)):0%}, fell in them {war.Average(x => x.Dead):0.0}, "
        + $"factions ended {war.Average(x => x.Fallen):0.0} (first on day {Median(war.Where(x => x.FirstFall >= 0).Select(x => (double)x.FirstFall)):0}); "
        + $"loot {war.Average(x => x.Loot):0} coins: {war.Average(x => x.LootPerDayAway):0.0} per soldier-day away, {war.Average(x => x.LootPerSoldierDay):0.0} per soldier-day of service; made at home {war.Average(x => x.MadePerPersonDay):0.0} per person-day");
    if (options.ContainsKey("battles")) foreach (var x in r) Console.WriteLine($"  seed {x.Seed}: " + string.Join("\n    ", x.Battles));
}

if (options.TryGetValue("csv", out var file))
    File.WriteAllLines(file, results.OrderBy(r => r.Style, StringComparer.Ordinal).ThenBy(r => r.Seed)
        .SelectMany(r => r.Days.Select(d => $"{r.Style},{r.Seed},{d.Day},{d.Season},{d.People},{d.Starving},{d.FoodDays:0.0},{d.Grain},{d.Flour},{d.Bread},{d.Berries},{d.Firewood},{d.Wood},{d.Stone},{d.Fields},{d.FoodWorkers},{d.FreeSpace},{d.Outlook.Stored:0},{d.Outlook.Coming:0},{d.Outlook.Gathered:0},{d.Outlook.Missing:0},{d.Outlook.RunsOutIn},{d.Outlook.SowDaysLeft},{d.Children},{d.Births},{d.Journeymen},{d.Masters},{d.Families},{d.ForestDays:0},{d.DeedNames},{d.Old},{d.Nicknames}"))
        .Prepend("style,seed,day,season,people,starving,food_days,grain,flour,bread,berries,firewood,wood,stone,fields,food_workers,free_space,stored,coming,gathered,missing,runs_out_in,sow_days,children,births,journeymen,masters,families,forest_days,deed_names,old,nicknames"));

static double Median(IEnumerable<double> values)
{
    var v = values.Order().ToList();
    return v.Count == 0 ? 0 : (v[(v.Count - 1) / 2] + v[v.Count / 2]) / 2;
}
