using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Economy;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Research;
using Settlement.Simulation.Threats;
using Settlement.Simulation.Trade;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Engine;

/// <summary>
/// Writes the settlement's history (stage R12d): turns domain events into lines of
/// <see cref="GameWorld.EventLog"/> with their places. Raids, random events and diplomacy are
/// written by their own systems. The events come at the end of each step, so the history does not
/// depend on who watches the game. Changes nothing but the history.
/// </summary>
public sealed class Chronicle
{
    private readonly GameWorld _w;
    private BuildingId? _struck;

    public Chronicle(GameWorld world, EventBus events)
    {
        _w = world;
        // Lightning is told by its event; the fire it lit is the same news.
        events.Subscribe<LightningStruck>(e => _struck = e.Id);
        events.Subscribe<FireStarted>(e =>
        {
            var told = _struck == e.Id;
            _struck = null;
            if (!told && _w.GetBuilding(e.Id) is { } b) Bad(FireEvent, $"Пожежа: {Name(b.DefId)}", At(e.Id));
        });
        events.Subscribe<BuildingDestroyed>(e => Bad(Destroyed, $"Знищено: {Name(e.DefId)} ({CauseName(_w, e.Cause)})", At(e.Id)));
        events.Subscribe<SettlerDied>(e => Bad("died", $"{(e.Age < _w.Defs.Population.Life.AdultAge ? "Не стало дитини:" : e.Sex switch { Sex.Male => "Помер", Sex.Female => "Померла", _ => "Помер(ла)" })} {e.Name}{(e.Age is { } age ? $", {AgeWords.Years(age)}" : "")}: {CauseName(_w, e.Cause)}", new EventPlace(e.Position)));
        events.Subscribe<SettlerFellSick>(e =>
        {
            if (_w.GetSettler(e.Id) is { } s) Bad("sick", $"Хворіє {s.Name}: {_w.Defs.Disease(e.Disease).Name.ToLowerInvariant()}", At(s));
        });
        events.Subscribe<SettlerWounded>(e => { if (_w.GetSettler(e.Id) is { } s) Bad("wounded", $"Поранено: {s.Name} ({CauseName(_w, e.Cause)})", At(s)); });
        events.Subscribe<SettlerDied>(e => WarnOfNoBell(e.Cause));
        events.Subscribe<WoundedCarried>(e =>
        {
            if (_w.GetSettler(e.Id) is { } s && _w.GetSettler(e.Bearer) is { } b) Good("carried", $"{b.Name} доносить до травниці: {s.Name}", At(s));
        });
        events.Subscribe<WoundFestered>(e => { if (_w.GetSettler(e.Id) is { } s) Bad("festered", $"Рана загноїлась: {s.Name}. Потрібна травниця", At(s)); });
        events.Subscribe<WoundHealed>(e =>
        {
            if (_w.GetSettler(e.Id) is { } s) Good("healed", $"Рана загоїлась: {s.Name}" + (e.Lame ? " (кульгатиме до кінця життя)" : e.Scar ? " (лишився шрам)" : ""), At(s));
        });
        events.Subscribe<SettlerBuried>(e => Good("buried", $"Поховано: {e.Name}", At(e.Cemetery)));
        events.Subscribe<BodyDecayed>(e => Bad("unburied", $"Тіло зотліло без поховання: {e.Name}", new EventPlace(e.Position)));
        events.Subscribe<FamineChanged>(e => { if (e.Famine) Bad("famine", "Голод! Їжі не вистачає", null); });
        events.Subscribe<DayEnded>(e => { WarnOfHunger(); WarnOfNoRoom(); WarnOfSeed(); TellSpoiled(e.Record); WarnOfNoGraves(); TellMemorial(); WarnOfAgeing(); });
        events.Subscribe<BuildingPlaced>(e => WarnOfLastWood(e.Building));
        events.Subscribe<SettlerArrived>(e => Good("arrived", $"Новий мешканець: {e.Settler.Name}", At(e.Settler)));
        events.Subscribe<CouplePromised>(e =>
        {
            if (_w.GetSettler(e.Bride) is { } a && _w.GetSettler(e.Groom) is { } b) Good("promised", $"Заручилися {b.Name} і {a.Name}", At(a));
        });
        events.Subscribe<WeddingHeld>(e =>
        {
            if (_w.GetSettler(e.Bride) is not { } a || _w.GetSettler(e.Groom) is not { } b) return;
            if (e.Feast) _w.Log(WeddingFeast, $"Усе село гуляє на весіллі: {b.Name} і {a.Name}", new EventPlace(e.Place), major: true);
            else Good("wedding", $"Весілля: {b.Name} і {a.Name}", new EventPlace(e.Place));
        });
        events.Subscribe<ChildBorn>(e =>
        {
            if (_w.GetSettler(e.Child) is { } s) Good("born", $"{(s.Sex == Sex.Male ? "Народився" : "Народилася")} {s.Name}" + (s.Namesake is not null ? ", на честь похованої людини" : ""), At(s));
        });
        events.Subscribe<OrphanTakenIn>(e =>
        {
            if (_w.GetSettler(e.Child) is not { } s || _w.GetSettler(e.Guardian) is not { } g) return;
            var both = DealRules.Married(_w, g) && _w.GetSettler(new SettlerId(g.Spouse!.Value)) is { } other ? $"{g.Name} і {other.Name} взяли" : g.Sex == Sex.Male ? $"{g.Name} узяв" : $"{g.Name} узяла";
            Good("taken_in", $"{both} сироту до себе: {s.Name}", At(s));
        });
        // These name people and families, so each keeps its own line.
        events.Subscribe<SkillRaised>(e =>
        {
            if (e.Level == SkillLevel.Master && _w.GetSettler(e.Id) is { } s && _w.Defs.Skill(e.Skill) is { } skill)
                _w.Log("master", $"Майстер своєї справи: {ClanRules.FullName(_w, s)}, {skill.Title(s.Sex)}", At(s));
        });
        events.Subscribe<PupilTaken>(e =>
        {
            if (_w.GetSettler(e.Child) is { } s && _w.GetSettler(e.Master) is { } m && _w.Defs.Skill(e.Skill) is { } skill)
                _w.Log("pupil", $"{m.Name}, {skill.Title(m.Sex)}, вчить ремесла: {s.Name}", At(s));
        });
        events.Subscribe<ClanNamed>(e =>
        {
            if ((_w.GetSettler(e.Member) ?? _w.GetAway(e.Member)) is { } s)
                _w.Log("clan", e.Deed is { } id && _w.Defs.Deed(id) is { } deed
                    ? (e.Before is null ? $"Нове прізвище в поселенні: {e.Family}" : $"Рід {e.Before} тепер звуть {e.Family}") + $", {deed.For} ({s.Name})"
                    : e.Before is null ? $"Нове прізвище в поселенні: {e.Family} ({s.Name})" : $"Рід {e.Before} тепер живе з іншого ремесла, і звуть їх {e.Family}", At(s));
        });
        events.Subscribe<SecretFound>(e =>
        {
            if (_w.GetSettler(e.Member) is { } s && _w.Clans.GetValueOrDefault(e.Clan) is { } clan && _w.Defs.Skill(clan.Skill) is { } skill)
                _w.Log("secret", $"Рід {ClanRules.Family(_w, clan)} знає таємницю ремесла: уже {_w.Defs.Skills.SecretGenerations} покоління майстрів ({s.Name}, {skill.Title(s.Sex)})", At(s));
        });
        events.Subscribe<SkilledNewcomer>(e =>
        {
            if (_w.GetSettler(e.Id) is { } s && _w.Defs.Skill(e.Skill) is { } skill) _w.Log("skilled", $"Серед новачків є підмайстер: {s.Name}, {skill.Title(s.Sex)}", At(s));
        });
        events.Subscribe<ElderFades>(e =>
        {
            if (_w.GetSettler(e.Id) is not { } s) return;
            var days = Math.Max(1, (int)Math.Round(_w.Defs.Population.OldAge.FadingDays));
            _w.Log("fading", $"{ClanRules.KnownAs(_w, s)}, {AgeWords.Years(_w.AgeOf(s))}, доживає останні дні (≈{days} дн.)"
                + (e.LostSkill is { } id && _w.Defs.Skill(id) is { } skill ? $". Ремесло передати нікому: {skill.Title(s.Sex)}" : ""), At(s), bad: true);
        });
        events.Subscribe<ElderRetired>(e =>
        {
            if (_w.GetSettler(e.Id) is { } s) _w.Log("retired", $"{ClanRules.FullName(_w, s)}: {AgeWords.Years(_w.AgeOf(s))}, служба позаду, зброя на складі", At(s));
        });
        events.Subscribe<FamilyArrived>(e =>
        {
            var people = e.Members.Select(_w.GetSettler).OfType<Settler>().ToList();
            if (people.Count < 2) return;
            var children = string.Join(", ", people.Skip(2).Select(s => $"{s.Name} ({_w.AgeOf(s)})"));
            _w.Log("family_came", $"Оселилася родина: {people[0].Name} і {people[1].Name}" + (children.Length > 0 ? $", діти: {children}" : ""), At(people[0]));
        });
        events.Subscribe<HeirloomLeft>(e =>
        {
            if (_w.GetSettler(e.Heir) is { Heirloom: { } left } s) _w.Log("heirloom", $"У спадок від {left.From}: {_w.Defs.Resource(left.Resource).Name.ToLowerInvariant()}. Тепер у вжитку: {s.Name}", At(s));
        });
        events.Subscribe<CouncilChanged>(e =>
        {
            var elders = e.Elders.Select(_w.GetSettler).OfType<Settler>().ToList();
            if (elders.Count > 0) _w.Log("council", $"Рада старійшин: {string.Join(", ", elders.Take(4).Select(s => s.Name))}. До них дослухається все село", At(elders[0]));
            else _w.Log("council", "Ради старійшин більше немає: поважних старих лишилося замало", null, bad: true);
        });
        events.Subscribe<NicknameGiven>(e =>
        {
            if (_w.GetSettler(e.Id) is { } s && NicknameRules.Of(_w, s) is { } def) _w.Log("nickname", $"Прізвисько від сусідів: {ClanRules.FullName(_w, s)} — {NicknameRules.Text(_w, s)}, {def.For}", At(s));
        });
        events.Subscribe<ForestRunsOut>(e => _w.Log(ForestEnds, $"Ліс довкола лісорубів закінчується: дерева лишилось на {e.Days} дн. Позначте «Гай» або ввімкніть лісорубам «Садити ліс»", null, bad: true));
        events.Subscribe<MasterGone>(e =>
        {
            if (_w.Defs.Skill(e.Master.Skill) is not { } skill) return;
            var who = $"{e.Master.Name}, {skill.Title(e.Master.Sex)}";
            if (e.Heir is { } id && (_w.GetSettler(id) ?? _w.GetAway(id)) is { } heir) _w.Log("heir", $"Не стало майстра: {who}. Справу продовжить {heir.Name}", null);
            else _w.Log("craft_lost", $"Не стало майстра, і учня немає: {who}. Вміння втрачено", null, bad: true);
        });
        events.Subscribe<BlessingGiven>(e =>
        {
            if (_w.GetSettler(e.Id) is { } s) Good("blessing", $"Подарунок від батьків на весілля: {s.Name}, {_w.Defs.Resource(e.Resource).Name.ToLowerInvariant()}", At(s));
        });
        events.Subscribe<ChildLost>(e => { if (_w.GetSettler(e.Mother) is { } s) Bad("child_lost", $"Дитина не вижила під час пологів. Мати: {s.Name}", At(s)); });
        events.Subscribe<SoldierTrained>(e =>
        {
            if (_w.GetSettler(e.Settler) is { } s) Good("trained", $"Навчено: {s.Name} ({_w.Defs.Unit(e.Unit).Name.ToLowerInvariant()})", At(s));
        });
        // In the creative game everything stands at once: no news.
        events.Subscribe<BuildingCompleted>(e =>
        {
            if (!_w.Creative.Enabled && _w.GetBuilding(e.Id) is { } b) Good(Built + b.DefId, $"Збудовано: {Name(b.DefId)}", At(e.Id));
        });
        events.Subscribe<BuildingUpgraded>(e =>
        {
            if (!_w.Creative.Enabled && _w.GetBuilding(e.Id) is { } b) Good(Upgraded + b.DefId, $"Покращено до рівня {e.Level}: {Name(b.DefId)}", At(e.Id));
        });
        events.Subscribe<CropRipe>(e => Good("ripe:" + e.Crop, $"Дозріло: {_w.Defs.Crop(e.Crop).Name}", At(e.Field)));
        events.Subscribe<CropLost>(e => Bad("lost:" + e.Crop, $"Урожай загинув: {_w.Defs.Crop(e.Crop).Name}", At(e.Field)));
        events.Subscribe<TechResearched>(e => { if (!_w.Creative.Enabled) Good(Tech + e.Tech, $"Досліджено: {_w.Defs.Tech(e.Tech).Name}", null); });
        events.Subscribe<CaravanSpawned>(e => Good("caravan", "Іде торговий караван", new EventPlace(e.Caravan.Position, e.Caravan.Post)));
    }

    /// <summary>EventIds of the warnings: too little food until next year's harvest, no room for the coming one, too little left for a workshop.</summary>
    public const string FoodShort = "food_short", NoRoom = "no_room", LastOf = "last_of";
    /// <summary>EventIds of stage С1: too little seed for the spring, food that went bad.</summary>
    public const string SeedShort = "seed_short", SpoiledFood = "spoiled";

    /// <summary>
    /// On the morning when it is nearly too late to sow and on the first of every season in which
    /// nothing can be sown any more: tells how much food is missing until next year's harvest.
    /// </summary>
    private void WarnOfHunger()
    {
        if (_w.Creative.Enabled || _w.SettlerCount == 0) return;
        var defs = _w.Defs;
        var lastCall = FoodOutlookRules.MainCrop(defs) is { } crop && FoodOutlookRules.SowDaysLeft(_w, crop) is var left && left == defs.NeedSettings.Outlook.SowWarningDays;
        var newSeason = defs.SeasonIndexOfDay(_w.Day) != defs.SeasonIndexOfDay(_w.Day - 1);
        if (!lastCall && !newSeason) return;
        var o = FoodOutlookRules.Of(_w);
        if (o.Missing <= 0) return;
        if (lastCall)
            Bad(FoodShort, $"Сіяти ще {o.SowDaysLeft} дн., а до нового врожаю бракує {o.MissingGrain} зерна", null);
        else if (o.SowDaysLeft == 0)
            Bad(FoodShort, $"До нового врожаю бракує {o.MissingGrain} зерна: їжі на {o.RunsOutIn} дн.", null);
    }

    /// <summary>On the first of a season without sowing: what the fields will need after it, if it is not there (stage С1).</summary>
    private void WarnOfSeed()
    {
        var defs = _w.Defs;
        if (_w.Creative.Enabled || defs.SeasonIndexOfDay(_w.Day) == defs.SeasonIndexOfDay(_w.Day - 1)) return;
        foreach (var crop in defs.Crops)
        {
            if (crop.SowSeasons.Contains(_w.Season.Id)) continue;
            var need = SoilRules.SeedNeeded(_w, crop.Resource);
            var have = _w.StockTotal(crop.Resource);
            if (have < need) Bad(SeedShort, $"На насіння треба {need} ({defs.Resource(crop.Resource).Name.ToLowerInvariant()}), є {have}: навесні поля засіють абияк", null);
        }
    }

    /// <summary>Somebody lies unburied and there is nowhere to carry them (stage С2).</summary>
    private void WarnOfNoGraves()
    {
        if (BurialRules.Unburied(_w) == 0 || BurialRules.HasRoom(_w) || _w.Defs.Buildings.FirstOrDefault(b => b.Graves > 0) is not { } cemetery) return;
        Bad(NoGraves, _w.Buildings.Any(b => b.DefId == cemetery.Id && _w.IsComplete(b.Id)) ? "На цвинтарі не лишилося місця: потрібен ще один" : $"Померлих ніде ховати: потрібен {cemetery.Name.ToLowerInvariant()}", null);
    }

    /// <summary>EventIds of an enemy that came unnoticed and of the day of memory.</summary>
    public const string WeddingFeast = "wedding_feast";
    public const string NoBell = "no_bell", Memorial = "memorial";

    /// <summary>Somebody was killed and there was no bell to warn them: told once in a while.</summary>
    private void WarnOfNoBell(string cause)
    {
        if (_w.Defs.Threats.Enemies.All(x => x.Id != cause) || _w.Defs.Buildings.FirstOrDefault(b => b.Alarm is not null) is not { } bell) return;
        if (_w.Buildings.Any(b => b.DefId == bell.Id) || _w.EventLog.Any(x => x.EventId == NoBell && _w.Day - x.Day < NoBellDays)) return;
        Bad(NoBell, $"Ворога помітили запізно: {bell.Name.ToLowerInvariant()} попередить усіх завчасу", null);
    }

    private const int NoBellDays = 12;

    private void TellMemorial()
    {
        if (MemorialRules.IsDay(_w) && MemorialRules.Graveyards(_w).FirstOrDefault() is { } yard) Good(Memorial, "День пам'яті: село збирається на цвинтарі", At(yard.Id));
    }

    /// <summary>EventId of the warning that the woodcutters will soon have nothing to fell.</summary>
    public const string ForestEnds = "forest";

    /// <summary>EventId of the warning that there are many old and hardly a child.</summary>
    public const string Ageing = "ageing";

    /// <summary>The settlement is ageing, and what keeps the young away: food, beds or gloom.</summary>
    private void WarnOfAgeing()
    {
        if (_w.Creative.Enabled || !ElderRules.IsAgeing(_w) || _w.EventLog.Any(e => e.EventId == Ageing && _w.Day - e.Day < _w.Defs.Population.OldAge.AgeingWarnDays)) return;
        var why = _w.Famine || !FoodOutlookRules.AllowsNewcomers(_w, 1 + _w.AwayCount) ? "Молодь не прийде, поки бракує їжі до врожаю"
            : NewcomerRules.Room(_w) < 2 ? "Збудуйте хати для молодих родин"
            : _w.Settlers.Average(s => s.Mood) < _w.Defs.NeedSettings.Immigration.MinMood ? "Молодь не йде туди, де поганий настрій"
            : "Місце для молодих родин є: бережіть запас їжі й добрий настрій";
        Bad(Ageing, $"Село старіє: старих {_w.Settlers.Count(s => AgeRules.IsOld(_w, s))} із {_w.SettlerCount}, дітей {_w.Settlers.Count(s => FamilyRules.IsChild(_w, s))}. {why}", null);
    }

    /// <summary>EventId of the dead with nowhere to bury them.</summary>
    public const string NoGraves = "no_graves";

    /// <summary>Yesterday's loss, when it is worth a line, and what to do against it.</summary>
    private void TellSpoiled(DayRecord day)
    {
        var defs = _w.Defs;
        var need = defs.NeedSettings.FoodNeed;
        var eaten = _w.Settlers.Sum(s => _w.NeedFactor(s, need)) * defs.Needs[defs.NeedIndex(need)].DecayPerDay;
        if (day.Spoiled.Sum(kv => kv.Value * defs.FoodWorth(kv.Key)) is not (> 0 and var lost) || lost < eaten * defs.Storing.TellShare) return;
        var goods = string.Join(", ", day.Spoiled.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{defs.Resource(kv.Key).Name.ToLowerInvariant()} {kv.Value}"));
        var cellar = _w.Storages().Any(x => x.Storage.FoodOnly) ? null : defs.Buildings.FirstOrDefault(b => b.FoodOnly);
        Bad(SpoiledFood, $"Зіпсувалося за добу: {goods}" + (cellar is null ? "" : $". Допоможе {cellar.Name.ToLowerInvariant()}"), null);
    }

    /// <summary>A harvest is coming that the stores have no room for: there is still time to build one. Not told again for some days.</summary>
    private void WarnOfNoRoom()
    {
        if (_w.Creative.Enabled || FoodOutlookRules.HarvestWithoutRoom(_w) is not (> 0 and var units)) return;
        if (_w.EventLog.Any(e => e.EventId == NoRoom && _w.Day - e.Day < _w.Defs.NeedSettings.Outlook.RoomWarningDays)) return;
        Bad(NoRoom, $"Урожай не вміститься: бракує місця на {units} од. Потрібен склад", null);
    }

    /// <summary>
    /// A building that leaves too little for the first workshop bringing the very goods it is built of
    /// (wood for the woodcutter's hut) may be a dead end: say so while it can still be called off.
    /// </summary>
    private void WarnOfLastWood(Building placed)
    {
        if (_w.Creative.Enabled) return;
        foreach (var def in _w.Defs.Buildings)
        {
            if (def.Harvest is not { } harvest || !def.Cost.TryGetValue(harvest.Resource, out var cost) || placed.DefId == def.Id) continue;
            if (!_w.Defs.Building(placed.DefId).Cost.ContainsKey(harvest.Resource) || _w.Buildings.Any(b => b.DefId == def.Id)) continue;
            var promised = _w.ConstructionSites().Sum(x => x.Site.Required.GetValueOrDefault(harvest.Resource) - x.Site.DeliveredAmount(harvest.Resource));
            var left = _w.StockTotal(harvest.Resource) - promised;
            if (left < cost)
                Bad(LastOf + ":" + def.Id, $"{_w.Defs.Resource(harvest.Resource).Name}: лишається {Math.Max(0, left)}, а «{def.Name}» потребує {cost}", new EventPlace(placed.Position, placed.Id));
        }
    }

    /// <summary>EventId of a fire that lightning did not light.</summary>
    public const string FireEvent = "fire";

    /// <summary>Beginnings of the ids of lines about buildings and technologies; the definition follows.</summary>
    public const string Built = "built:", Upgraded = "upgraded:", Tech = "tech:";
    public const string Destroyed = "destroyed";

    /// <summary>Whether a line tells of a building put up, improved or lost.</summary>
    public static bool IsBuilding(string eventId) =>
        eventId == Destroyed || eventId.StartsWith(Built, StringComparison.Ordinal) || eventId.StartsWith(Upgraded, StringComparison.Ordinal);

    private void Good(string id, string text, EventPlace? place) => _w.Log(id, text, place, join: true);
    private void Bad(string id, string text, EventPlace? place) => _w.Log(id, text, place, bad: true, join: true);

    private string Name(string def) => _w.Defs.Building(def).Name;
    private static EventPlace At(Settler s) => new(s.Position, Settler: s.Id);
    private EventPlace? At(BuildingId id) =>
        _w.GetBuilding(id) is { } b ? new EventPlace(b.Position, id) : _w.GetRuin(id) is { } r ? new EventPlace(r.Position, id) : null;

    /// <summary>What killed a settler or destroyed a building, in words.</summary>
    public static string CauseName(GameWorld w, string cause)
    {
        var defs = w.Defs;
        if (cause == BuildingDestroyed.Fire) return "пожежа";
        if (cause == BuildingDestroyed.Decay) return "занепад";
        if (cause == BuildingDestroyed.Storm) return "буря";
        if (cause == Systems.WoundSystem.FesterCause) return "загноєна рана";
        if (cause == AgeRules.Cause) return "старість";
        if (cause == FamilyRules.BirthCause) return "пологи";
        if (cause == Systems.NeedsSystem.WeaknessCause) return "виснаження";
        if (cause == DebugWreckBuildingCommand.Cause) return "налагодження";
        if (cause == ChangeConditionCommand.Cause) return "творчий інструмент";
        if (defs.Threats.Enemies.FirstOrDefault(e => e.Id == cause) is { } enemy) return enemy.Name.ToLowerInvariant();
        if (defs.Threats.Diseases.FirstOrDefault(d => d.Id == cause) is { } disease) return disease.Name.ToLowerInvariant();
        if (defs.TryGetNeedIndex(cause, out var need)) return "брак: " + defs.Needs[need].Name.ToLowerInvariant();
        return cause;
    }
}
