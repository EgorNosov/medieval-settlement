using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>
/// The page of campaigns (factions stage Ф6): which town of the enemy to storm, with how many soldiers and
/// allies, after how long a siege and what for; the campaign under way; and the reports of past battles.
/// </summary>
public sealed partial class DiplomacyPanel
{
    private const int TownSlots = 4, AllySlots = 7;

    private VBoxContainer _campaign = null!, _warForm = null!;
    private HFlowContainer _aims = null!;
    private HBoxContainer _marchRow = null!;
    private Label _warStatus = null!, _men = null!, _siege = null!, _warPlan = null!, _allyNote = null!, _reports = null!;
    private int _town, _soldiers, _siegeDays;
    private CampaignAim _aim;
    private readonly HashSet<string> _asked = [];

    /// <summary>What the page of campaigns says.</summary>
    public string CampaignText => string.Join("\n", new[] { _warStatus, _men, _siege, _allyNote, _warPlan, _reports }.Where(l => l.IsVisibleInTree()).Select(l => l.Text));

    private Embassy? Marching => World.Diplomacy.Embassies.FirstOrDefault(e => e.Campaign && e.Faction == Selected?.Id);

    /// <summary>Whoever could march, the strongest first.</summary>
    private List<Settler> Fighters() => [.. World.Settlers.Where(s => CampaignRules.MayMarch(World, s)).OrderByDescending(s => CampaignRules.Worth(World, s)).ThenBy(s => s.Id.Value)];

    private void BuildCampaign(VBoxContainer content)
    {
        _campaign = new VBoxContainer();
        content.AddChild(_campaign);
        _warStatus = AddBody(_campaign, wrap: true);
        _warForm = new VBoxContainer();
        _campaign.AddChild(_warForm);
        var towns = AddFlow(_warForm, lineGap: 4);
        for (var i = 0; i < TownSlots; i++)
        {
            var slot = i;
            AddButton(towns, $"dip:town{slot}", "", () => { _town = slot; Refresh(); }).ToggleMode = true;
        }
        _men = Stepper("dip:men", "Солдатів", d => _soldiers = Math.Clamp(_soldiers + d, 0, Fighters().Count));
        _siege = Stepper("dip:siege", "Днів облоги", d => _siegeDays = Math.Clamp(_siegeDays + d, 0, World.Defs.Diplomacy.Campaign.MaxSiegeDays));
        _allyNote = AddBody(_warForm, wrap: true);
        var allies = AddFlow(_warForm, lineGap: 4);
        for (var i = 0; i < AllySlots; i++)
        {
            var slot = i;
            AddButton(allies, $"dip:ally{slot}", "", () =>
            {
                if (Allies().ElementAtOrDefault(slot) is { } ally && !_asked.Remove(ally.Id)) _asked.Add(ally.Id);
                Refresh();
            }).ToggleMode = true;
        }
        _aims = AddFlow(_campaign, lineGap: 4);
        AddButton(_aims, "dip:plunder", "Пограбувати", () => SetAim(CampaignAim.Plunder), "Монети й товари один раз; місто бідніє й меншає").ToggleMode = true;
        AddButton(_aims, "dip:taxes", "Данина щосезону", () => SetAim(CampaignAim.Tribute), "Менше зараз, але місто платитиме щосезону, доки у вас є солдати").ToggleMode = true;
        AddButton(_aims, "dip:spare", "Пощадити", () => SetAim(CampaignAim.Spare), "Без здобичі, зате добра слава, і місто не мститься; фракція, чию столицю пощадили, укладе мир").ToggleMode = true;
        _warPlan = AddBody(_warForm, wrap: true);
        _reports = AddBody(_campaign, wrap: true);

        Label Stepper(string key, string name, Action<int> step)
        {
            var row = AddRow(_warForm);
            AddButton(row, key + "_less", "−", () => { step(-1); Refresh(); }, name + ": менше");
            AddButton(row, key + "_more", "+", () => { step(1); Refresh(); }, name + ": більше");
            var text = AddBody(row, wrap: true);
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            return text;
        }
    }

    private void BuildMarchRow(VBoxContainer right)
    {
        _marchRow = AddRow(right);
        AddButton(_marchRow, "dip:march", "У похід!", () =>
        {
            if (Selected is { } f && Goal(f) is { } town)
                Sim.Enqueue(new SendCampaignCommand(f.Id, town.Name, [.. Fighters().Take(_soldiers).Select(s => s.Id.Value)], _siegeDays, Aim(town), [.. Called(f, town).Select(a => a.Id)]));
            RequestRefresh();
        });
        AddButton(_marchRow, "dip:withdraw", "Відкликати військо", () => { if (Marching is { } e) Sim.Enqueue(new RecallEmbassyCommand(e.Id)); RequestRefresh(); });
    }

    /// <summary>A fresh form: all soldiers, the first town, a day of siege.</summary>
    private void ResetCampaign()
    {
        _asked.Clear();
        (_siegeDays, _aim) = (Math.Min(1, World.Defs.Diplomacy.Campaign.MaxSiegeDays), CampaignAim.Plunder);
        _soldiers = Fighters().Count;
        _town = Selected is { } f ? Math.Max(0, f.Towns.FindIndex(t => !t.Capital)) : 0;
    }

    private Town? Goal(Faction f) => f.Towns.ElementAtOrDefault(_town);

    /// <summary>With its capital plundered the faction ends, and there is nobody left to pay.</summary>
    private CampaignAim Aim(Town t) => t.Capital && _aim == CampaignAim.Tribute ? CampaignAim.Plunder : _aim;

    private void SetAim(CampaignAim aim)
    {
        _aim = aim;
        if (Marching is { } e) Sim.Enqueue(new SetCampaignAimCommand(e.Id, aim));
        Refresh();
        RequestRefresh();
    }

    private List<Faction> Allies() => [.. World.Diplomacy.Factions.Where(a => a != Selected && a.Alliance).Take(AllySlots)];

    private double Side(Faction a) => CampaignRules.MenOf(World, a) * World.Defs.Diplomacy.StrengthPerWarrior;

    /// <summary>What an ally would answer, with these soldiers and the other allies already chosen.</summary>
    private AllyRefusal Answer(Faction a, Faction f, Town t)
    {
        var others = CampaignRules.Worth(World, Fighters().Take(_soldiers)) + Allies().Where(o => o != a && _asked.Contains(o.Id)).Sum(Side);
        return CampaignRules.Refuses(World, a, f, others, CampaignRules.Defence(World, f, t, _siegeDays));
    }

    private List<Faction> Called(Faction f, Town t) => [.. Allies().Where(a => _asked.Contains(a.Id) && Answer(a, f, t) == AllyRefusal.None)];

    private void RefreshCampaign(Faction f)
    {
        var w = World;
        var s = w.Defs.Diplomacy.Campaign;
        var marching = Marching;
        var active = marching?.Phase is EmbassyPhase.Gathering or EmbassyPhase.Going or EmbassyPhase.Staying;
        var war = f.Stance == Stance.War;
        _warStatus.Text = marching is not null
            ? FactionWords.Embassy(w, marching, Sim.GameSeconds / w.Defs.Calendar.SecondsPerDay) + ". Пішли: " + string.Join(", ", EmbassyRules.People(w, marching).Select(x => x.Name)) + "."
            : war ? "Оберіть місто. Поки солдати в поході, поселення лишається без них." : "Похід можливий лише на того, з ким ви воюєте: спершу оголосіть війну («Відомості»).";
        _reports.Visible = w.Diplomacy.Battles.Count > 0;
        _reports.Text = "Останні битви:\n" + string.Join("\n", w.Diplomacy.Battles.AsEnumerable().Reverse().Take(3).Select(r => FactionWords.Report(w, r)));
        _warForm.Visible = war && marching is null;
        Buttons["dip:march"].Visible = marching is null;
        Buttons["dip:withdraw"].Visible = active;
        var town = marching is null ? Goal(f) : f.Towns.FirstOrDefault(t => t.Name == marching.Town);
        _aims.Visible = war && town is not null && (marching is null || active);
        var aim = marching?.Aim ?? (town is null ? _aim : Aim(town));
        Buttons["dip:taxes"].Visible = town is { Capital: false };
        Buttons["dip:spare"].SetPressedNoSignal(aim == CampaignAim.Spare);
        Buttons["dip:plunder"].SetPressedNoSignal(aim == CampaignAim.Plunder);
        Buttons["dip:taxes"].SetPressedNoSignal(aim == CampaignAim.Tribute);
        Buttons["dip:taxes"].Disabled = marching is null && town?.TributeUntil >= 0;
        if (!_warForm.Visible || town is null)
        {
            Buttons["dip:march"].Disabled = true;
            return;
        }

        for (var i = 0; i < TownSlots; i++)
        {
            var button = Buttons[$"dip:town{i}"];
            button.Visible = i < f.Towns.Count;
            if (i >= f.Towns.Count) continue;
            button.Text = f.Towns[i].Name + (f.Towns[i].Capital ? " (столиця)" : "");
            button.SetPressedNoSignal(i == _town);
        }
        var all = Fighters();
        _soldiers = Math.Clamp(_soldiers, 0, all.Count);
        var people = all.Take(_soldiers).ToList();
        _men.Text = $"Солдатів: {people.Count} з {all.Count}" + (all.Count == 0 ? " (потрібна казарма; ополчення боронить лише дім)" : "");
        _siege.Text = $"Днів облоги: {_siegeDays}" + (_siegeDays > 0 ? $" (захист слабшає на {(1 - Math.Pow(1 - s.SiegeWeakens, _siegeDays)) * 100:0}%)" : " (одразу штурм)");

        var allies = Allies();
        _allyNote.Text = allies.Count == 0 ? "Союзників немає. Союзник, який не ладнає із цією фракцією, пішов би з вами."
            : "Покликати союзників: " + string.Join("; ", allies.Select(a => $"{DiplomacyRules.Name(w, a.Id)} — {FactionWords.Refusal(Answer(a, f, town))}")) + ".";
        for (var i = 0; i < AllySlots; i++)
        {
            var button = Buttons[$"dip:ally{i}"];
            button.Visible = i < allies.Count;
            if (i >= allies.Count) continue;
            var why = Answer(allies[i], f, town);
            button.Text = $"{allies[i].Capital.Name}: воїнів {CampaignRules.MenOf(w, allies[i])}";
            button.Disabled = why != AllyRefusal.None;
            button.TooltipText = $"{DiplomacyRules.Name(w, allies[i].Id)}: {FactionWords.Refusal(why)}";
            button.SetPressedNoSignal(why == AllyRefusal.None && _asked.Contains(allies[i].Id));
        }

        var ours = CampaignRules.Worth(w, people) + Called(f, town).Sum(Side);
        var theirs = CampaignRules.KnownDefence(w, f, town, _siegeDays);
        var food = EmbassyRules.Provisions(w, people, CampaignRules.DaysAway(w, town, _siegeDays));
        _warPlan.Text = $"Ваші сили {ours:0} проти захисту {FactionWords.Number(theirs)}: {FactionWords.Odds(ours, theirs, s.Luck)}.\n"
            + (CampaignRules.KeepsWatch(w, town) ? $"Місто насторожі після грабунку: захист +{s.TownWatch * 100:0}% до дня {town.WatchUntil + 1}.\n" : "")
            + (town.Capital ? "Тут боронитиметься все військо. " + (aim == CampaignAim.Spare ? "Пощадите столицю — фракція лишиться й укладе мир.\n" : "Якщо столиця впаде, фракція зникне.\n")
                : FameRules.Surrenders(w, f, town, aim, ours, theirs.High) ? $"Вас бояться: місто радше здасться без бою. Данина: {CampaignRules.TownTribute(w, town)} монет щосезону, {s.TributeDays} дн.\n"
                : aim == CampaignAim.Spare ? "Здобичі не буде, зате піде добра слава.\n"
                : aim == CampaignAim.Tribute ? $"Данина: {CampaignRules.TownTribute(w, town)} монет щосезону, {s.TributeDays} дн.\n" : "")
            + $"Дорога: {WorldMapRules.DaysToPlayer(w, town)} дн. в один бік. Їжа: "
            + (people.Count == 0 ? "—" : food is null ? "бракує" : string.Join(", ", food.Select(x => $"{w.Defs.Resource(x.Resource).Name} {x.Amount}"))) + ".";
        var ready = CampaignRules.Check(w, f, town, people, _siegeDays, Aim(town));
        // Set once only: a button disabled for a moment forgets that it is being pressed, and the click is lost.
        Buttons["dip:march"].Disabled = ready != PlacementError.None;
        Buttons["dip:march"].TooltipText = ready switch
        {
            PlacementError.None => "Солдати підуть до краю карти й далі світом",
            PlacementError.NotEnoughResources => "Бракує їжі на дорогу",
            _ => $"Потрібні здорові солдати; удома має лишитися щонайменше {w.Defs.Diplomacy.Embassy.StayHome} людей",
        };
    }
}
