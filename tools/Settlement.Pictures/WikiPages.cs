using Settlement.Core.Defs;

namespace Settlement.Pictures;

/// <summary>
/// The wiki of the site: every number is read from data/defs, so it changes with the game.
/// What the data does not say is in WikiTexts.cs. SitePageTests fails when the pages fall behind.
/// </summary>
public sealed partial class Wiki
{
    private readonly DefDatabase _d;
    private readonly List<(string Name, string Link, string Kind)> _entries = [];

    private Wiki(DefDatabase defs) => _d = defs;

    /// <summary>File name → the whole page.</summary>
    public static IReadOnlyDictionary<string, string> Pages(DefDatabase defs)
    {
        var w = new Wiki(defs);
        var pages = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["first-year.html"] = w.FirstYear(), ["food.html"] = w.Food(), ["people.html"] = w.PeoplePage(), ["generations.html"] = w.Generations(), ["buildings.html"] = w.BuildingsPage(),
            ["goods.html"] = w.GoodsPage(), ["weather.html"] = w.WeatherPage(), ["threats.html"] = w.Threats(), ["neighbours.html"] = w.Neighbours(),
        };
        pages["index.html"] = w.Index(); // last: it lists what the others tell of
        return pages;
    }

    // ----- What follows from the data -----

    private NeedDef Need(string id) => _d.Needs.First(n => n.Id == id);
    private double EatenPerDay(string food) => Need(_d.NeedSettings.FoodNeed).DecayPerDay / Goods(food).Needs[_d.NeedSettings.FoodNeed];
    private RecipeDef RecipeFor(string product) => _d.Recipes.First(r => r.Outputs.ContainsKey(product));
    private CropDef Grain => _d.Crops.First(c => c.Id == "grain");
    private double FieldArea => Building("field").Width * Building("field").Depth / 100;
    private double Harvest(CropDef c) => FieldArea * c.YieldPer100M2;
    private double BreadPerGrain
    {
        get
        {
            var (mill, bake) = (RecipeFor("flour"), RecipeFor("bread"));
            return (double)mill.Outputs["flour"] / mill.Inputs["grain"] * bake.Outputs["bread"] / bake.Inputs["flour"];
        }
    }
    /// <summary>People one field of wheat feeds for a year, at the share of a full harvest the game itself counts on.</summary>
    private double FedByField =>
        (Harvest(Grain) * _d.NeedSettings.Outlook.HarvestShare - FieldArea * Grain.SeedPer100M2) * BreadPerGrain / EatenPerDay("bread") / _d.Calendar.DaysPerYear;
    private double FirewoodPerDay(SeasonDef s) => Need("warmth").DecayPerDay * s.NeedDecay.GetValueOrDefault("warmth", 1) / Goods("firewood").Needs["warmth"];
    private SeasonDef Winter => _d.Seasons.First(s => s.Id == "winter");
    private EventDef Event(string id) => _d.Threats.Events.First(e => e.Id == id);

    // ----- Pages -----

    private string Index()
    {
        var o = _d.Threats.Company;
        var c = _d.Threats.Memorial;
        var facts = new[]
        {
            $"Рік у грі триває {Days(_d.Calendar.DaysPerYear)}, а доба — {Count(_d.Calendar.SecondsPerDay / 60, "хвилину", "хвилини", "хвилин", "хвилини")} на звичайній швидкості.",
            $"Вовки не наважуються напасти, коли поруч тримаються {People(o.Safe)} чи більше. Восени й узимку ті, хто працює в лісі, самі чекають одне одного, щоб іти гуртом.",
            $"На {c.Day}-й день осені все село йде на цвинтар згадати померлих. Кому є кого згадувати, тому потім кілька днів легше на душі.",
            $"Кульгавий залишиться кульгавим. Після глибокої рани це стається з кожним другим, а якщо рану перев'язала травниця — лише з {P(_d.Threats.Wounds.LameChanceTreated)}.",
            $"Сусіди дають вашому селу прізвисько за вчинками: {string.Join(", ", new[] { "refugeesTaken", "loanRepaid", "treatyBroken", "plundered" }.Select(k => $"«{T(_d.Diplomacy.Fame.Nicknames[k])}»"))}.",
            $"Чутка про вас іде дорогами від міста до міста й забувається за {Days(_d.Diplomacy.Fame.Days)}. Кобзар, якого нагодували, нагадає всім про найкраще.",
            "Замерзле озеро — це коротша дорога. Але коли починає танути, люди самі його обходять.",
            "Слабша фракція знає, що вона слабша, і не піде на вас війною, якщо за вами стоять сильні друзі.",
            "Пожежа за вітром перекидається далі. Хати, що стоять із навітряного боку від палаючої, у більшій безпеці.",
            "Вашого мешканця можна одружити з кимось із дружньої фракції. Поки молоді живуть у вас, та фракція війни не оголосить.",
        };
        var all = _entries.OrderBy(e => e.Name, StringComparer.Create(Uk, false)).ThenBy(e => e.Link, StringComparer.Ordinal).ToList();
        return Shell("index", "Вікі", "Усе про гру: що скільки коштує, хто на кого нападає і чому люди голодують поруч із повним складом. Усі числа — для звичайної складності.", $"""
            <p>Уперше в грі? Прочитайте <a href="first-year.html">«Перший рік»</a>: там по кроках, що будувати до зими. Якщо люди голодують, вам на сторінку <a href="food.html">«Їжа й поля»</a>.</p>
            <div class="find">
            <label for="find">Що шукаєте?</label>
            <input id="find" type="search" autocomplete="off" placeholder="хліб, вовк, казарма">
            <p id="found" aria-live="polite"></p>
            <ul class="all">
            {string.Concat(all.Select(e => $"<li><a href=\"{e.Link}\">{T(e.Name)}</a> <span>{e.Kind}</span></li>\n"))}</ul>
            </div>
            <h2>Чи знали ви</h2>
            {List(facts)}
            """);
    }

    private string FirstYear()
    {
        var s = _d.Start;
        var need = _d.NeedSettings;
        var steps = new[]
        {
            $"<strong>Поставте хати.</strong> У вас {People(s.Settlers)}, а в хаті {Count(Building("house").Beds, "ліжко", "ліжка", "ліжок")}. Без хати не зігрітися, і нові люди не прийдуть.",
            $"<strong>Ліс і ягоди.</strong> Потрібні {InText("woodcutter")} біля лісу й {InText("gatherer")} там, де видно ягідні кущі. Ягоди годують, поки не дозріє перше поле.",
            $"<strong>{LinkBuilding("farm")} і поля — ще навесні.</strong> Пшениця росте щонайменше {Days(Grain.GrowDays)}, а восени вже ледве-ледве. Шукайте місце з доброю родючістю: її видно, коли ставите поле.",
            $"<strong>Млин і пекарня до жнив.</strong> Зерна не їдять. Спершу {InText("mill")} робить із нього борошно, потім {InText("bakery")} пече хліб. Поставте їх поруч, так виходить швидше.",
            $"<strong>{LinkBuilding("woodshed")} до осені.</strong> Узимку одній людині треба {N(FirewoodPerDay(Winter))} дров на день, тобто {N(FirewoodPerDay(Winter) * Winter.Days)} на всю зиму.",
            $"<strong>{LinkBuilding("watchtower")} і кілька списів.</strong> Вовки виходять із лісу з {Event("wolves").MinDay}-го дня, бандити з {Event("bandits").MinDay}-го. {LinkBuilding("belfry")} зажене всіх по хатах, а наказ «До зброї!» роздасть списи.",
            $"<strong>{LinkBuilding("healer")} і {InText("cemetery")}.</strong> Хтось обов'язково захворіє або потрапить вовкові на зуб. Краще, щоб травниця вже була.",
            $"<strong>Дивіться на рядок про їжу вгорі.</strong> Він каже, чи вистачить її до наступного врожаю. Поки там «бракує», не будуйте нових хат, а досівайте поля.",
        };
        var mistakes = new[]
        {
            $"Багато хат і мало полів. Нові люди їдять із першого дня, а поле дозріває щонайменше {Days(Grain.GrowDays)}.",
            $"Один склад на все. Коли він повний, зерно лишається в полі. Другий коштує {Amounts(Building("storehouse").Cost)}.",
            "Далекий колодязь. По воду ходять щодня, і кожен зайвий метр забирає час у роботи.",
            "Жодного вільного мешканця. Нести поранених, гасити пожежу й лагодити дахи теж комусь треба.",
            $"Старі дахи перед осінніми бурями. Зношена будівля втрачає від бурі до {N(1 + _d.Condition.StormWearFactor)} разів більше, ніж нова.",
        };
        return Shell("first-year", "Перший рік", "Навесні у вас кілька людей і запас на кілька днів. До зими треба мати дах, хліб і дрова.", $"""
            <h2>З чим ви починаєте</h2>
            <p>{People(s.Settlers)}, {string.Join(" і ", s.Buildings.Select(b => InText(b.Id)))}. На складі:</p>
            <p>{Amounts(s.Resources)}</p>
            <h2>Що робити по черзі</h2>
            {List(steps, "ol")}
            <h2>Коли прийдуть нові люди</h2>
            <p>Раз на {Days(need.Immigration.IntervalDays)} можуть прийти до {need.Immigration.MaxPerArrival} новачків, якщо є вільні ліжка, настрій у селі не нижчий за {P(need.Immigration.MinMood)}, на складі є їжа, і її має вистачити до врожаю. Після {Event("migrants").MinDay}-го дня часом приходить і цілий гурт переселенців. Інколи це <a href="generations.html#newcomers">родина з дітьми</a>, але тільки коли в хатах є місце на всіх.</p>
            <h2>На чому спотикаються</h2>
            {List(mistakes)}
            <h2 id="difficulty">Складність</h2>
            {Table("Складність", ["", "Початкові запаси", "Урожай", "Голод шкодить", "Шанс біди", "Розмір нападу"], _d.Difficulties.Select(l => (IReadOnlyList<string>)
                [T(l.Name), P(l.StartGoods), P(l.Harvest), P(l.Hunger), P(l.ThreatChance), P(l.RaidSize)]))}
            <p>Складність вибирають у головному меню перед новою грою. Є ще «Творчість»: там можна будувати вільно й самому викликати бурю.</p>
            """);
    }

    private string Food()
    {
        var foods = _d.Resources.Where(r => r.Category == "food").ToList();
        var soil = _d.Soil;
        var h = _d.NeedSettings;
        var food = Need(h.FoodNeed);
        var hunger = (food.DamagePerDay ?? h.Health.DamagePerDay);
        return Shell("food", "Їжа й поля", "Більшість сіл гине не від мечів, а від того, що навесні забули порахувати зерно.", $"""
            <h2>Скільки їдять</h2>
            <p>Одній людині на день вистачить чогось одного: {string.Join(" або ", foods.Where(f => f.Needs.ContainsKey(h.FoodNeed)).Select(f => Amount(f.Id, EatenPerDay(f.Id))))}. Зерно й борошно сирими не їдять.</p>
            <p>З повного поля пшениці виходить {N(Harvest(Grain))} зерна, а з нього {N(Harvest(Grain) * BreadPerGrain)} хліба. Але повний урожай — рідкість: погода, пізній посів і виснажена земля забирають своє. Рахуйте, що <strong>одне поле годує {N(Math.Floor(FedByField * 2) / 2)} людини на рік</strong>. Гра рахує так само обережно.</p>

            <h2>Голод</h2>
            <p>Голодні працюють на {P(food.LackWorkSpeed)} звичайної швидкості й слабнуть на {P(hunger)} здоров'я за день. Тобто від першого голодного дня до смерті десь {Days(Math.Round(1 / hunger))}, у кожного по-своєму. Без води все стається швидше: здоров'я падає на {P(Need("water").DamagePerDay ?? h.Health.DamagePerDay)} за день.</p>
            <p>Якщо голод уже почався, посіяне не врятує. Ставте збирачів ягід, купуйте зерно в каравану, просіть допомоги в союзника.</p>

            <h2 id="crops">Що сіють</h2>
            {Table("Культури", ["", "Росте", "З повного поля", "Насіння на поле", "Виснажує землю", "Сіють"], _d.Crops.Select(c => (IReadOnlyList<string>)
                [T(c.Name), "від " + Days(c.GrowDays).Replace("день", "дня").Replace("дні", "днів").Replace("днівв", "днів"), Amount(c.Resource, Harvest(c)), c.SeedPer100M2 > 0 ? N(Math.Ceiling(FieldArea * c.SeedPer100M2)) : "не треба", "на " + P(c.Exhausts), Seasons(c.SowSeasons)]))}
            <p>Насіння беруть із того самого зерна, що й на хліб. Мірошник залишає його сам, доки ви не натиснете «З'їсти насіння». Без насіння поле вродить лише {P(soil.WildSowing)} звичайного.</p>

            <h2>Земля втомлюється</h2>
            <p>Кожні жнива забирають у землі силу. Якщо сіяти по черзі різне, то вдвічі менше. Поле без посіву відпочиває, а з кнопкою «Під пар» відновлюється в {N(soil.RestFactor)} рази швидше. Гірше за {P(soil.Floor)} земля не стає ніколи.</p>
            <p>Родючість залежить і від місця: {string.Join(", ", _d.Terrains.Where(t => t.Buildable && t.Fertility > 0).OrderByDescending(t => t.Fertility).Select(t => $"{T(t.Name.ToLower(Uk))} — {P(t.Fertility)}"))}. Волога земля після дощу родить краще.</p>

            <h2 id="spoil">Що псується</h2>
            {Table("Псування", ["", "За день на складі", "За день у льоху"], foods.OrderByDescending(f => f.SpoilPerDay).Select(f => (IReadOnlyList<string>)
                [LinkGoods(f.Id), P(f.SpoilPerDay), P(f.SpoilPerDay * Building("cellar").SpoilFactor)]))}
            <p>Так навесні. Інакше {string.Join(", ", _d.Seasons.Where(s => s.Spoil != 1).Select(s => $"{When(s)} {Change(s.Spoil)}"))}. Тому зерно зберігайте зерном, а печіть потроху; ягоди, яких забагато, <a href="buildings.html#drying_shed">сушіть</a>.</p>
            """);
    }

    private string WorkName(string key) => key == "construction" ? "будівництво"
        : _d.Buildings.FirstOrDefault(b => b.Id == key) is { } b ? LinkBuilding(b.Id)
        : T(_d.Categories.First(c => c.Id == key).Name.ToLower(Uk)) + " будівлі";

    private string PeoplePage()
    {
        var w = _d.Threats.Wounds;
        var b = _d.Threats.Burial;
        var fever = _d.Threats.Diseases[0];
        var races = _d.Races.Select(r => Entry("people", r.Id, r.Name, Picture($"people/race_{r.Id}", "folk-pic"),
            $"<p>{T(r.Description)} {Told(AboutRaces, r.Id)}</p>" + Rows(
                ("Ходять", r.SpeedMultiplier == 1 ? null : Change(r.SpeedMultiplier)),
                ("Краще", string.Join(", ", r.WorkSpeed.Where(k => k.Value > 1).Select(k => $"{WorkName(k.Key)} {Change(k.Value)}"))),
                ("Гірше", string.Join(", ", r.WorkSpeed.Where(k => k.Value < 1).Select(k => $"{WorkName(k.Key)} {Change(k.Value)}"))),
                ("Потреби", string.Join(", ", r.NeedRates.Select(k => $"{T(Need(k.Key).Name.ToLower(Uk))} {Change(k.Value)}"))),
                ("Витривалість", r.HpMultiplier == 1 ? null : Change(r.HpMultiplier)),
                ("Удар", r.AttackMultiplier == 1 ? null : Change(r.AttackMultiplier))), "раса"));
        return Shell("people", "Люди", "Ви не керуєте кожним. Люди самі знаходять роботу, самі голоднішають і самі вирішують, куди тікати.", $"""
            <h2 id="needs">Чого вони хочуть</h2>
            {Table("Потреби", ["", "Як задовольнити", "Чого варта для настрою"], _d.Needs.Select(n => (IReadOnlyList<string>)
                [T(n.Name) + (n.Vital ? " <small>без цього гинуть</small>" : ""), Told(AboutNeeds, n.Id), P(Math.Round(n.Weight / _d.Needs.Sum(x => x.Weight), 2))]))}
            <p>З потреб складається настрій. Щасливі працюють на повну, а зовсім нещасні лише на {P(_d.NeedSettings.Mood.MinEfficiency)}. Інструмент у руках додає ще {P(_d.Population.ToolBonus)} швидкості.</p>

            <h2 id="races">Хто живе у вашому світі</h2>
            {string.Concat(races)}
            <p>Расу засновників вибирають перед новою грою. Згодом можуть прийти й інші: дружні сусіди відпускають до вас своїх.</p>

            <h2 id="wounds">Рани</h2>
            <p>Після сильного удару людина не працює, а лежить удома. Сама рана гоїться {Days(w.HealDays)}, перев'язана — {Days(w.TreatedHealDays)}. Неперев'язана може загноїтися: шанс {P(w.FesterPerDay)} на день, і тоді здоров'я тане на {P(w.FesterLossPerDay)} щодня. Тяжкопораненого до травниці донесе сусід.</p>
            <p>Глибока рана лишає слід назавжди: шрам або кульгавість. Кульгавий ходить на {P(1 - w.LameSpeed)} повільніше.</p>

            <h2 id="fever">{T(fever.Name)}</h2>
            <p>Приходить {string.Join(", ", _d.Seasons.Where(s => Event("fever").Seasons.Contains(s.Id)).Select(When))}. Триває {Days(fever.DurationDays)}, забирає {P(fever.HealthLossPerDay)} здоров'я на день і переходить на тих, хто поруч. Хворі працюють на {P(fever.WorkSpeed)} звичайного. Хто перехворів, {Days(fever.ImmuneDays)} не заразиться знову. Лікує {InText("healer")}.</p>

            <h2 id="death">Коли хтось помирає</h2>
            <p>Тіло несуть на цвинтар. Поки воно лежить непоховане, настрій у всіх падає. Чоловік чи дружина сумує {Days(b.GriefDays)}, сусіди по хаті {Days(b.HouseGriefDays)}; похорон скорочує жалобу до {Days(b.BuriedGriefDays).Replace("1 день", "одного дня")}.</p>
            """);
    }

    private string BuildingsPage()
    {
        string Fact(BuildingDef b)
        {
            var recipe = _d.Recipes.FirstOrDefault(r => r.Building == b.Id);
            var level = b.Levels.FirstOrDefault();
            string? Upgrade()
            {
                if (level is null) return null;
                var gives = new List<string>();
                if (level.Beds is { } beds) gives.Add($"ліжок {beds}");
                if (level.StorageCapacity is { } room) gives.Add($"місць {room}");
                if (level.Workers is { } hands) gives.Add($"робітників {hands}");
                if (level.WorkSpeed != 1) gives.Add($"робота {Change(level.WorkSpeed)}");
                return $"{Amounts(level.Cost)} → {string.Join(", ", gives)}" + (level.RequiresTech is { } t ? $"; технологія {Tech(t)}" : "");
            }
            var combos = _d.Combos.Where(c => c.A == b.Id || c.B == b.Id).Select(c => LinkBuilding(c.A == b.Id ? c.B : c.A)).Distinct();
            return Rows(
                ("Коштує", Amounts(b.Cost)),
                ("Технологія", b.RequiresTech is { } tech ? Tech(tech) : null),
                ("Розмір", $"{N(b.Width)} × {N(b.Depth)} м"),
                ("Робітників", b.Workers > 0 ? N(b.Workers) : null),
                ("Потрібні", b.ToolsRequired ? LinkGoods(_d.Population.ToolResource) : null),
                ("Добуває", b.Harvest is { } h ? $"{LinkGoods(h.Resource)} у межах {N(h.Radius)} м" : null),
                ("Робить", recipe is null ? null : $"{Amounts(recipe.Inputs)} → {Amounts(recipe.Outputs)}"),
                ("Поля", b.Farming is { } f ? $"у межах {N(f.Radius)} м" : null),
                ("Ліжок", b.Beds > 0 ? N(b.Beds) : null),
                ("Вміщує", b.StorageCapacity > 0 ? N(b.StorageCapacity) + (b.FoodOnly ? ", лише їжу" : "") : null),
                ("Їжа псується", b.SpoilFactor != 1 ? Change(b.SpoilFactor) : null),
                ("Заспокоює", b.CoverageRadius > 0 ? $"хати в межах {N(b.CoverageRadius)} м" : null),
                ("Солдатів на вежі", b.Defense is { } def ? $"{def.Garrison}, стріляють на {N(def.Range)} м" : null),
                ("Чує ворога", b.Alarm is { } bell ? $"за {N(bell.Notice)} м, скликає людей у межах {N(bell.Hearing)} м" : null),
                ("Могил", b.Graves > 0 ? N(b.Graves) : null),
                ("Міцність", b.Wall || b.Gate || b.Defense is not null || b.Barracks is not null ? N(b.Hp) : null),
                ("Горить", b.Flammable ? null : "ні"),
                ("Покращення", Upgrade()),
                ("Добре поруч", string.Join(", ", combos)));
        }
        var c = _d.Condition;
        string Bonus(ComboDef k) => string.Join("; ", k.Bonuses.Select(x =>
        {
            var who = x.Target switch { ComboTarget.A => T(Building(k.A).Name), ComboTarget.B => T(Building(k.B).Name), _ => "обидві" };
            return x.Kind switch
            {
                ComboBonusKind.WorkSpeed => $"{who}: робота +{P(x.Amount)}",
                ComboBonusKind.Carry => $"{who}: +{N(x.Amount)} за ходку",
                _ => $"{who}: настрій +{P(x.Amount)}",
            };
        }));
        var groups = _d.Categories.Where(g => _d.Buildings.Any(b => b.Category == g.Id)).Select(g =>
            $"<h2 id=\"group-{g.Id}\">{T(g.Name)}</h2>\n" + string.Concat(_d.Buildings.Where(b => b.Category == g.Id).Select(b =>
                Entry("buildings", b.Id, b.Name, Picture(b.Id), $"<p>{Told(AboutBuildings, b.Id)}</p>{Fact(b)}", "будівля"))));
        return Shell("buildings", "Будівлі", "Матеріали носять зі складу, будують люди. Що далі від складу, то довше.", $"""
            <p class="jump">{string.Join(" ", _d.Categories.Where(g => _d.Buildings.Any(b => b.Category == g.Id)).Select(g => $"<a href=\"#group-{g.Id}\">{T(g.Name)}</a>"))} <a href="#combos">Сусідство</a> <a href="#wear">Старіння</a> <a href="#techs">Технології</a></p>
            {string.Concat(groups)}
            <h2 id="combos">Хто з ким дружить</h2>
            <p>Деякі будівлі працюють краще поруч. Відстань міряють між стінами, а пошкоджена чи недобудована не рахується.</p>
            {Table("Сусідство будівель", ["", "Хто", "Не далі", "Що дає"], _d.Combos.Select(k => (IReadOnlyList<string>)
                [T(k.Name), $"{LinkBuilding(k.A)} і {LinkBuilding(k.B)}", $"{N(k.Within)} м", Bonus(k)]))}

            <h2 id="wear">Старіння й ремонт</h2>
            <p>Будівля зношується за {Days(c.WearDays)}, себто за {Count(c.WearDays / _d.Calendar.DaysPerYear, "рік", "роки", "років")}, трохи швидше або повільніше. На півдорозі її вже треба лагодити, і люди беруться до цього самі, якщо є матеріали. Ремонт дешевий, до {P(c.RepairCostShare)} вартості. Занедбана врешті розвалиться.</p>
            <p>Пошкоджена працює на {P(c.DamagedWorkPenalty)} повільніше. Згоріла чи розвалена лишає руїну: її можна розчистити або відбудувати за {P(c.RestoreCostShare)} ціни. Якщо знести цілу будівлю самому, повернеться {P(_d.Population.DemolishRefund)} матеріалів.</p>

            <h2 id="techs">Технології</h2>
            <p>Їх відкриває {LinkBuilding("school")}: виберіть технологію, і вчителі назбирають очки.</p>
            {Table("Технології", ["", "Очок", "Спершу треба", "Що дає"], _d.Techs.Select(t => (IReadOnlyList<string>)
                [T(t.Name), N(t.Cost), t.Requires.Count == 0 ? "нічого" : string.Join(", ", t.Requires.Select(Tech)), TechGives(t)]))}
            """);
    }

    /// <summary>From the buildings, levels and soldiers themselves, so nothing is left out.</summary>
    private string TechGives(TechDef t) => string.Join(", ",
        _d.Buildings.Where(b => b.RequiresTech == t.Id).Select(b => LinkBuilding(b.Id))
            .Concat(_d.Buildings.Where(b => b.Levels.Any(l => l.RequiresTech == t.Id)).Select(b => $"{LinkBuilding(b.Id)} 2 рівня"))
            .Concat(_d.Units.Where(u => u.RequiresTech == t.Id).Select(u => $"<a href=\"threats.html#{u.Id}\">{T(u.Name)}</a>")));

    private string GoodsPage()
    {
        string From(ResourceDef r)
        {
            var from = _d.Buildings.Where(b => b.Harvest?.Resource == r.Id).Select(b => LinkBuilding(b.Id))
                .Concat(_d.Crops.Any(c => c.Resource == r.Id) ? [LinkBuilding("farm")] : [])
                .Concat(_d.Recipes.Where(x => x.Outputs.ContainsKey(r.Id)).Select(x => $"{LinkBuilding(x.Building)}: {Amounts(x.Inputs)} → {Amount(r.Id, x.Outputs[r.Id])}")).ToList();
            return from.Count > 0 ? string.Join(", ", from) : r.Id == _d.Trade.Currency ? "торгівля" : "лише купити";
        }
        string Use(ResourceDef r)
        {
            var use = r.Needs.Select(n => $"{T(Need(n.Key).Name.ToLower(Uk))} +{P(n.Value)}")
                .Concat(_d.Recipes.Where(x => x.Inputs.ContainsKey(r.Id)).Select(x => LinkBuilding(x.Building)))
                .Concat(_d.Units.Where(u => u.Equipment.ContainsKey(r.Id)).Select(u => $"<a href=\"threats.html#{u.Id}\">{T(u.Name)}</a>")).ToList();
            if (_d.Buildings.Any(b => b.Cost.ContainsKey(r.Id) || b.Levels.Any(l => l.Cost.ContainsKey(r.Id)))) use.Add("будівництво");
            if (r.Id == _d.Population.ToolResource) use.Add($"робота +{P(_d.Population.ToolBonus)}");
            if (r.Id == _d.Trade.Currency) use.Add("торгівля й дипломатія");
            return string.Join(", ", use);
        }
        var trade = _d.Trade;
        var all = _d.ResourceCategories.Where(g => _d.Resources.Any(r => r.Category == g.Id)).Select(g => $"<h2 id=\"group-{g.Id}\">{T(g.Name)}</h2>\n" +
            string.Concat(_d.Resources.Where(r => r.Category == g.Id).Select(r => Entry("goods", r.Id, r.Name, Picture($"goods/{r.Id}", "goods-pic"), Rows(
                ("Звідки", From(r)), ("Навіщо", Use(r)), ("Псується", r.SpoilPerDay > 0 ? $"{P(r.SpoilPerDay)} на день" : null),
                ("Ціна", r.Price > 0 ? Coins(r.Price) : null)), "товар"))));
        return Shell("goods", "Товари й ремесла", "Від колоди до обладунку: звідки все береться і на що йде.", $"""
            <p class="jump">{string.Join(" ", _d.ResourceCategories.Where(g => _d.Resources.Any(r => r.Category == g.Id)).Select(g => $"<a href=\"#group-{g.Id}\">{T(g.Name)}</a>"))} <a href="#trade">Торгівля</a></p>
            {string.Concat(all)}
            <h2 id="trade">Торгівля</h2>
            <p>Каравани приходять до <a href="buildings.html#trading_post">торгового пункту</a>, пори: {Seasons(trade.Seasons)}. Зазвичай раз на {Days(trade.IntervalDays)}. Узимку дороги порожні, тож закупіться восени.</p>
            <p>Продаєте ви за ціною з цієї сторінки, купуєте на {P(trade.Markup - 1)} дорожче. Кожна продана одиниця збиває ціну на {P(trade.PriceStep)}, кожна куплена піднімає; за кілька днів ціни повертаються. За один раз караван забере до {trade.BuyCapacity} одиниць. Договір із сусідом зменшує націнку й приводить його купців частіше.</p>
            """);
    }

    private string WeatherPage()
    {
        var ground = _d.Climate.Ground;
        return Shell("weather", "Пори року й погода", "Погода приходить фронтами й тримається днями. Надворі все видно раніше, ніж стане пізно.", $"""
            <h2 id="seasons">Пори року</h2>
            {Table("Пори року", ["", "Днів", "Посіви ростуть", "Дров на людину за день", "Їжа псується", "Будівлі старіють"], _d.Seasons.Select(s => (IReadOnlyList<string>)
                [T(s.Name), N(s.Days), s.Growth == 0 ? "ні, гинуть" : P(s.Growth), N(FirewoodPerDay(s)), P(s.Spoil), P(s.Wear)]))}
            <p>Узимку поля гинуть, а {string.Join(", ", Winter.BlockedHarvest.Select(g => T(Low(Goods(g).Name))))} не збирають. Що не прибрали восени, те втрачено.</p>

            <h2 id="weather">Погода</h2>
            {string.Concat(_d.Weather.Select(x => $"<article class=\"entry plain\" id=\"{x.Id}\">\n<div>\n<h3>{T(x.Name)}</h3>\n<p>{Told(AboutWeather, x.Id)}</p>\n" + Rows(
                ("Шанс прийти", string.Join(", ", _d.Seasons.Where(s => x.Chance.GetValueOrDefault(s.Id) > 0).Select(s => $"{T(s.Name.ToLower(Uk))} {P(x.Chance[s.Id])}"))),
                ("Посіви ростуть", x.Growth == 1 ? null : Change(x.Growth)),
                ("Посіви гинуть", x.CropDamage > 0 ? $"{P(x.CropDamage)} на день" : null),
                ("Ходьба", x.WalkSpeed == 1 ? null : Change(x.WalkSpeed)),
                ("Потреби", string.Join(", ", x.NeedDecay.Select(k => $"{T(Need(k.Key).Name.ToLower(Uk))} {Change(k.Value)}"))),
                ("Видно", x.Visibility == 1 ? null : $"на {P(x.Visibility)} звичайного"),
                ("Шкодить будівлям", x.BuildingDamage > 0 ? $"{P(x.BuildingDamage)} міцності на день, старим більше" : null)) + "\n</div>\n</article>\n"))}
            <p>Це за найсильнішої погоди. Легкий дощ чи слабкий мороз діють м'якше.</p>

            <h2 id="ground">Сніг і лід</h2>
            <p>Глибокий сніг робить шлях поза дорогою на {P(ground.SnowMoveCost[^1] - 1)} довшим, на дорогах його протоптують. Тож прокладіть дорогу хоча б до лісу й складу. Міцний лід на озері тримає людей, тонкий вони обходять; річка не замерзає ніколи.</p>

            <h2 id="fire">Пожежа</h2>
            <p>Блискавка підпалює будівлю, вогонь перекидається на сусідні, найохочіше за вітром. Гасити біжать до {_d.Threats.Fire.Firefighters} людей, якщо колодязь не далі як за {N(_d.Threats.Fire.WaterRadius)} м. Дощ допомагає, а згорілий склад забирає з собою все, що в ньому було. Не горять лише {string.Join(", ", _d.Buildings.Where(b => !b.Flammable).Select(b => InText(b.Id)))}.</p>
            """);
    }

    private string Threats()
    {
        string When(EventDef e) => string.Join("; ", new[]
        {
            $"з {e.MinDay}-го дня", e.MinPopulation > 0 ? $"у селі від {e.MinPopulation} людей" : "", e.Seasons.Count > 0 ? Seasons(e.Seasons) : "",
            e.Weather.Count > 0 ? "погода: " + string.Join(", ", e.Weather.Select(x => T(_d.Weather.First(y => y.Id == x).Name.ToLower(Uk)))) : "",
        }.Where(x => x != ""));
        string HowMany(EventDef e) => e.Kind != ThreatKind.Raid ? "" : $"{e.Count}" + (e.CountPerSettlers > 0 ? $" і ще по одному на кожні {e.CountPerSettlers} людей" : "");
        var m = _d.Military;
        return Shell("threats", "Напасті й військо", "Гра попереджає про ворога, щойно його помітять. Далі все залежить від того, що ви збудували раніше.", $"""
            <h2 id="enemies">Хто приходить</h2>
            {string.Concat(_d.Threats.Enemies.Select(e => Entry("threats", e.Id, e.Name, Picture($"people/enemy_{e.Id}", "folk-pic"), $"<p>{Told(AboutEnemies, e.Id)}</p>" + Rows(
                ("Коли", _d.Threats.Events.FirstOrDefault(x => x.Enemy == e.Id) is { } ev ? When(ev) : null),
                ("Скільки", _d.Threats.Events.FirstOrDefault(x => x.Enemy == e.Id) is { } raid ? HowMany(raid) : null),
                ("Здоров'я", N(e.Hp)), ("Удар", N(e.Attack)), ("Захист", N(e.Defense)),
                ("Швидкість", e.Speed == 1 ? "як у людини" : Change(e.Speed)), ("Забирає", e.Loot > 0 ? $"до {e.Loot} одиниць" : null)), "ворог")))}

            <h2 id="events">Інші біди й радощі</h2>
            {Table("Події", ["", "Коли"], _d.Threats.Events.Where(e => e.Kind != ThreatKind.Raid).Select(e => (IReadOnlyList<string>)[T(e.Name), When(e)]))}
            <p>Після кожної події є щонайменше {Days(_d.Threats.MinDaysBetween)} спокою. Напади сусідів і крадіжки йдуть своїм ладом.</p>

            <h2 id="defence">Як не втратити людей</h2>
            {List([
                $"{LinkBuilding("belfry")} посеред села. Поки люди помітять ворога самі, він уже за {N(_d.Threats.AlarmRadius)} м від них.",
                $"{LinkBuilding("watchtower")} біля складу, бо туди йдуть грабіжники. Порожня лише заспокоює хати, стріляють солдати на ній.",
                $"Списи на складі. «До зброї!» перетворює здорових мешканців на ополчення, «Відбій» повертає їх до роботи.",
                "Мур із воротами навколо складу зупиняє злодія. Але незамкнене коло не зупинить нікого.",
                $"Зі зграєю вовків упораються {People(3)} гуртом. Не відправляйте одного збирача на край лісу.",
            ])}

            <h2 id="soldiers">Ваші солдати</h2>
            {string.Concat(m.Units.Select(u => Entry("threats", u.Id, u.Name, Picture($"people/unit_{u.Id}", "folk-pic"), $"<p>{Told(AboutUnits, u.Id)}</p>" + Rows(
                ("Озброєння", u.Equipment.Count > 0 ? Amounts(u.Equipment) : "не треба"),
                ("Звідки", u.Id == m.LevyUnit ? "наказ «До зброї!»" : LinkBuilding("barracks")),
                ("Технологія", u.RequiresTech is { } t ? Tech(t) : null),
                ("Здоров'я", N(u.Hp)), ("Удар", N(u.Attack)), ("Захист", N(u.Defense)),
                ("Дальність", u.Range > m.MeleeRange ? $"{N(u.Range)} м" : null), ("Швидкість", u.Speed == 1 ? null : Change(u.Speed))), "солдат")))}
            <p>Шкода від удару — це удар нападника мінус захист того, кого б'ють. Тому бандитові важко пробити важкого піхотинця, а тролеві ні. Під деревами удар слабший на {P(1 - _d.Terrains.First(t => t.Id == "forest").Cover)}. Звичайний мешканець має {N(m.CivilianHp)} здоров'я й відбивається з силою {N(m.CivilianAttack)}.</p>
            """);
    }

    private string Neighbours()
    {
        var p = _d.Diplomacy;
        var (deals, fame, camp) = (p.Deals, p.Fame, p.Campaign);
        string Deal(string id) => id switch
        {
            "fair" => $"ярмарок: ваш товар купують на {P(deals.FairPrice - 1)} дорожче",
            "loan" => $"позика до {Coins(deals.LoanMax)} на {Days(deals.LoanDays)}, віддати на {P(deals.LoanInterest)} більше",
            "marriage" => $"весілля ({Coins(deals.MarriagePrice)}, ставлення від {N(deals.MarriageFrom)})",
            "protection" => $"захист за {Coins(deals.ProtectionPay)} кожні {Days(deals.ProtectionEveryDays)}",
            "learn" => $"навчать вашу людину на травника за {Coins(deals.LearnPrice)}",
            "order" => "викують на замовлення інструменти, зброю чи обладунки",
            "atone" => $"пожертва {Coins(deals is null ? 0 : fame.AtonePrice)}: лиха слава важить удвічі менше",
            "truce" => $"відкуп {Coins(deals.TrucePrice)}: {Days(deals.TruceDays)} без крадіжок і набігів",
            _ => throw new InvalidDataException($"the wiki does not know the deal '{id}'"),
        };
        string? Trait(FactionDef f) =>
            f.Horde ? $"Беруть {deals.HordeBase} зерна і ще по {N(deals.HordePerSettler)} на кожного вашого, коли у вас від {deals.HordeMinPeople} людей. Можна відкупитися кіньми, зброєю чи монетами."
            : f.Brigands ? "Звідси приходять бандити й злодії. Розбите, братство на якийсь час затихає."
            : f.LovesForest ? "Рахують зрубані дерева. Садіть ліс, і вас полюблять."
            : f.DemandsTribute ? "Коли вас не любить і почувається сильнішим, вимагає данини." : null;
        var relations = p.Factions.ToDictionary(f => f.Id, f => (
            Friends: p.Factions.Where(o => Relation(f, o) >= 25).ToList(), Foes: p.Factions.Where(o => Relation(f, o) <= -30).ToList()));
        return Shell("neighbours", "Сусіди", $"У світі {p.Factions.Count} фракцій. Вони торгують, миряться й воюють між собою, а ще пам'ятають, що ви зробили.", $"""
            {string.Concat(p.Factions.Select(f => $"<article class=\"entry plain\" id=\"{f.Id}\" style=\"--flag: {T(f.Color)}\">\n<div>\n<h3 class=\"flag\">{T(f.Name)}</h3>\n<p>{$"{T(f.Description)} {Trait(f)}".TrimEnd()}</p>\n" + Rows(
                ("Столиця", T(f.Settlement)), ("Міста", T(string.Join(", ", f.Towns))),
                ("Раса", $"<a href=\"people.html#{f.Race}\">{T(_d.Races.First(r => r.Id == f.Race).Name)}</a>"),
                ("Людей", N(f.Population)), ("Ставлення спочатку", Signed(f.BaseAttitude)),
                ("Хоче", string.Join(", ", f.Wants.Select(LinkGoods))),
                ("Привозить", f.Trades && f.Goods.Count > 0 ? string.Join(", ", f.Goods.Keys.Select(LinkGoods)) : "не торгує"),
                ("Дружить", string.Join(", ", relations[f.Id].Friends.Select(LinkFaction))),
                ("Ворогує", string.Join(", ", relations[f.Id].Foes.Select(LinkFaction))),
                ("Угоди", string.Join("; ", f.Deals.Select(Deal))),
                ("Майстер", f.Specialist is { } s ? $"{T(s.Name)}: {T(s.Does)}" : null)) + "\n</div>\n</article>\n").Select((html, i) => Listed(p.Factions[i], html)))}

            <h2 id="attitude">Як здобути прихильність</h2>
            <p>Ставлення буває від −100 до 100. Подарунок додає 1 за кожні {Coins(p.GiftValuePerPoint)} вартості, а бажаний товар рахується вдвічі, та за раз не більше {N(p.MaxGiftAttitude)}. Виконане прохання дає {Signed(p.RequestDoneAttitude)}, забуте {Signed(p.RequestExpiredAttitude)}. Кожен караван, що у вас побував, додає {Signed(p.TradeVisitAttitude)}.</p>
            {Table("Що можна за ставленням", ["", "Ставлення від"], new (string, double)[]
            {
                ("Торговий договір", p.TradeAgreementFrom), ("Запросити майстра", deals.InviteFrom), ("Майстер приходить сам", deals.GuestFrom), ("Весілля", deals.MarriageFrom),
                ("Допомога союзника", p.AidMinAttitude), ("Союз (спершу договір)", p.AllianceFrom),
            }.OrderBy(r => r.Item2).Select(r => (IReadOnlyList<string>)[r.Item1, N(r.Item2)]))}
            <p>Якщо ставлення впаде до {N(p.WarBelow).Replace("-", "−")}, войовничий сусід може оголосити війну. Але спершу зважить, чи подужає вас разом із вашими друзями.</p>

            <h2 id="embassy">Посольства</h2>
            <p>Дарунки, договори й мир возять люди: від одного до {p.Embassy.MaxPeople}. Дорога триває кілька днів, їжу беруть із собою, і вдома цих рук бракуватиме. Дайте їм списи: на озброєних нападають не рідше, але грабують лише в {P(p.Embassy.ArmedRobbery)} випадків. Хто вміє говорити, домовиться краще, і з кожною подорожжю вміє більше.</p>

            <h2 id="fame">Слава</h2>
            <p>Чутки про ваші вчинки доходять до всіх. Зламане слово коштує {Signed(fame.TreatyBroken)} слави, пограбоване місто {Signed(fame.Plundered)}, прийняті біженці дають {Signed(fame.RefugeesTaken)}, пощаджена столиця {Signed(fame.CapitalSpared)}. З доброю славою легше домовлятися, і людей приходить більше. З лихою купці правлять дорожче, зате вас бояться.</p>

            <h2 id="campaign">Похід на чуже місто</h2>
            <p>Спершу треба бути у війні. Солдати йдуть кілька днів, беруть їжу із собою, а бій вирішує сила: ваша проти гарнізону за мурами. Облога послаблює захист на {P(camp.SiegeWeakens)} за день, щонайбільше {Days(camp.MaxSiegeDays)}. Узяте місто можна пограбувати, обкласти даниною або пощадити. Коли падає столиця, фракції більше немає, а її родичі за {Days(camp.RevengeDays)} прийдуть мститися.</p>
            """);

        string Listed(FactionDef f, string html)
        {
            _entries.Add((f.Name, $"neighbours.html#{f.Id}", "сусід"));
            return html;
        }
    }

    private static double Relation(FactionDef a, FactionDef b) =>
        a == b ? 0 : a.Relations.TryGetValue(b.Id, out var r) ? r : b.Relations.GetValueOrDefault(a.Id);
}
