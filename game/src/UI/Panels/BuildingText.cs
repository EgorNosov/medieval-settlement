using Settlement.Simulation.Population;
using Settlement.Simulation.Engine;
using System.Text;
using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Farming;
using Settlement.Presentation.Interface;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>What the selection panel says about a building or a ruin, all as the simulation has it.</summary>
public static class BuildingText
{
    /// <summary>A building that is not built yet: what it costs and what it is for.</summary>
    public static string OfPlan(GameWorld w, BuildingDef def)
    {
        var defs = w.Defs;
        var text = new StringBuilder();
        text.AppendLine(def.Name);
        if (!w.Research.IsDone(def.RequiresTech)) text.AppendLine($"Потрібна технологія: {defs.Tech(def.RequiresTech!).Name}");
        text.AppendLine(def.Cost.Count == 0 || w.Creative.Enabled ? "Безкоштовно"
            : "Ціна: " + string.Join(", ", def.Cost.Select(kv => $"{defs.Resource(kv.Key).Name} {kv.Value} (є {w.StockTotal(kv.Key)})")));
        var products = w.ProductsOf(def).Select(r => defs.Resource(r).Name).ToList();
        if (products.Count > 0) text.AppendLine("Дає: " + string.Join(", ", products));
        if (def.Beds > 0) text.AppendLine($"Житло для {def.Beds}");
        if (def.StorageCapacity > 0) text.AppendLine($"Місця на складі: {def.StorageCapacity}");
        if (def.Workers > 0) text.AppendLine($"Працівників: до {def.Workers}");
        foreach (var (need, value) in def.Services) text.AppendLine($"Задовольняє: {Names.Need(w, need)} +{value * 100:0}%");
        if (def.CoverageNeed is { } cover) text.AppendLine($"Дає {Names.Need(w, cover)} житлам у радіусі {def.CoverageRadius:0} м");
        return text.Tidy();
    }

    public static PanelInfo OfBuilding(GameWorld w, Building b, BuildingState state)
    {
        var defs = w.Defs;
        var id = b.Id;
        var def = defs.Building(b.DefId);
        var head = new StringBuilder();
        var bars = new List<InfoBar>();
        var sections = new List<InfoSection>();
        void Section(string key, string title, Action<StringBuilder> write, bool folded = false, IReadOnlyList<InfoBar>? withBars = null)
        {
            var text = new StringBuilder();
            write(text);
            if (text.Length > 0 || withBars is { Count: > 0 }) sections.Add(new InfoSection(key, title, text.Tidy(), withBars ?? [], folded));
        }

        if (state.Site is { } site)
        {
            if (state.Unreachable) head.AppendLine("Мешканці не можуть дійти до входу!");
            bars.Add(InfoBar.Progress("Будується", site.Progress));
            Section("site", "Матеріали й робота", t => Works(t, w, site.Required, site.DeliveredAmount, site.WorkDone, site.WorkRequired));
        }
        else
        {
            if (state.Burning) head.AppendLine("ГОРИТЬ!");
            if (state.Paused) head.AppendLine("ПРИЗУПИНЕНО");
            else if (w.WorkersOf(id) > 0) head.AppendLine($"Робота: {Units.Describe(state.Status)}");
            if (def.Levels.Count > 0) head.AppendLine($"Рівень: {state.Level} з {def.Levels.Count + 1}" + (w.WorkSpeedOf(id) > 1 ? $" (швидкість роботи ×{w.WorkSpeedOf(id):0.##})" : ""));

            if (state.Burning) bars.Add(InfoBar.Harm("Вогонь", state.Fire));
            if (def.Hp > 0) bars.Add(InfoBar.Level("Міцність", state.Hp / def.Hp, $"{state.Hp:0}/{def.Hp:0}"));
            if (defs.WearDaysOf(def) > 0) bars.Add(InfoBar.Harm("Знос", state.Wear));
            if (state.Scorch > 0) bars.Add(InfoBar.Harm("Кіптява", state.Scorch));
            if (state.Storage is { } room) bars.Add(InfoBar.Progress("Склад", room.Capacity > 0 ? (double)room.Total / room.Capacity : 0, $"{room.Total}/{room.Capacity}"));
            if (state.Upgrade is { } up) bars.Add(InfoBar.Progress("Покращення", up.Progress));
            if (state.Repair is { } repair) bars.Add(InfoBar.Progress("Ремонт", repair.Progress));

            if (state.Field is { } field)
                Section("field", "Поле", t => Field(t, w, field), withBars: field.Stage == FieldStage.Growing
                    ? [InfoBar.Progress("Ріст", field.Growth), InfoBar.Level("Здоров'я посівів", field.Health), InfoBar.Level("Сила ґрунту", field.Soil)]
                    : [InfoBar.Level("Сила ґрунту", field.Soil)]);
            if (w.WorkersOf(id) > 0) Section("work", "Робота", t => Work(t, w, b, def, state));
            if (def.Graves > 0) Section("graves", "Могили", t => Graves(t, w, def, state));
            Section("defence", "Оборона", t => Defence(t, w, def, id, state));
            if (w.BedsOf(id) > 0)
                Section("people", $"Мешканці: {state.Residents.Count}/{w.BedsOf(id)}", t => t.AppendLine(state.Residents.Count == 0 ? "нікого" : string.Join(", ", state.Residents.Select(r => w.GetSettler(r)?.Name))));
            if (state.Storage is { } storage)
                Section("store", "Запаси", t =>
                {
                    foreach (var r in defs.Resources)
                        if (storage.Amount(r.Id) > 0) t.AppendLine($"{r.Name}: {storage.Amount(r.Id)}");
                    if (storage.Total == 0) t.AppendLine("порожньо");
                    if (storage.FoodOnly) t.AppendLine("Лише для їжі.");
                    if (def.SpoilFactor < 1) t.AppendLine($"Їжа псується повільніше: {def.SpoilFactor * 100:0}% від звичайного.");
                });
            Section("care", $"Стан: {Units.Describe(w.ConditionOf(id))}", t => Condition(t, w, def, id, state), folded: true);
            Section("level", "Покращення", t => Level(t, w, b, state), folded: true);
            Section("combos", "Комбінації", t => Combos(t, w, b, id), folded: true);
        }
        Section("about", "Про будівлю", t => About(t, w, b, def, state), folded: true);
        return new PanelInfo(def.Name, head.Tidy(), bars, sections);
    }

    /// <summary>A ruin (stage R9d): what it was, why it fell, clearing and restoring.</summary>
    public static PanelInfo OfRuin(GameWorld w, Ruin ruin)
    {
        var defs = w.Defs;
        var def = defs.Building(ruin.DefId);
        var head = new StringBuilder();
        head.AppendLine($"Зруйновано на день {ruin.Day + 1}: {Names.Cause(w, ruin.Cause)}");
        if (def.Levels.Count > 0) head.AppendLine($"Рівень: {ruin.Level}");
        var (full, work) = GameWorld.CostUpToLevel(def, ruin.Level);
        var salvage = string.Join(", ", full.Select(kv => (defs.Resource(kv.Key).Name, (int)Math.Floor(kv.Value * defs.Condition.ClearSalvageShare + 1e-9)))
            .Where(x => x.Item2 > 0).Select(x => $"{x.Name} {x.Item2}"));
        var bars = new List<InfoBar>();
        if (ruin.Clearing is { } clearing)
            bars.Add(InfoBar.Progress("Розчищення", clearing.WorkRequired > 0 ? clearing.WorkDone / clearing.WorkRequired : 0));
        var (restore, restoreWork) = w.RestoreCostOf(ruin);
        return new PanelInfo($"Руїна: {def.Name}", head.Tidy(), bars,
        [
            new("ruin_do", "Що можна зробити", $"Розчистити: {defs.Condition.ClearWorkShare * work:0} с роботи; повернеться {(salvage.Length > 0 ? salvage : "нічого")}\n" +
                $"Відновити: {Price(w, restore)}, {restoreWork:0} с роботи (нова коштувала б {Price(w, full)})", []),
            new("ruin_about", "Про руїну", $"Прохідна, але рух через неї в {defs.Condition.RuinMoveCost:0.#} раза повільніший; будувати тут не можна.", [], Folded: true),
        ]);
    }

    private static string Price(GameWorld w, IEnumerable<KeyValuePair<string, int>> cost) =>
        string.Join(", ", cost.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}"));

    /// <summary>Materials brought and work done on a site, an upgrade or a repair.</summary>
    private static void Works(StringBuilder text, GameWorld w, IEnumerable<KeyValuePair<string, int>> required, Func<string, int> delivered, double done, double work)
    {
        foreach (var (res, need) in required) text.AppendLine($"{w.Defs.Resource(res).Name}: {delivered(res)}/{need}");
        text.AppendLine($"Робота: {done:0}/{work:0} с");
    }

    private static void About(StringBuilder text, GameWorld w, Building b, BuildingDef def, BuildingState state)
    {
        text.AppendLine($"Категорія: {w.Defs.Categories.FirstOrDefault(c => c.Id == def.Category)?.Name ?? def.Category}");
        text.AppendLine($"Розмір: {def.Width:0.#} × {def.Depth:0.#} м, поворот {Mathf.RadToDeg(b.Rotation):0}°");
        if (state.Site is not null) return;
        foreach (var (need, value) in def.Services)
            text.AppendLine($"Задовольняє: {Names.Need(w, need)} +{value * 100:0}% за {def.ServiceTime:0} с");
        if (def.CoverageNeed is { } cover)
            text.AppendLine($"Дає {Names.Need(w, cover)} житлам у радіусі {def.CoverageRadius:0} м");
        if (def.TradePost) text.AppendLine("Сюди приходять каравани (панель «Торгівля»).");
        if (def.Wall) text.AppendLine("Вороги не пройдуть, доки не зруйнують.");
        if (def.Gate) text.AppendLine("Мешканці проходять, вороги — ні.");
    }

    private static void Work(StringBuilder text, GameWorld w, Building b, BuildingDef def, BuildingState state)
    {
        var defs = w.Defs;
        text.AppendLine("Працюють: " + (state.Workers.Count == 0 ? "нікого" : string.Join(", ", state.Workers.Select(x => w.GetSettler(x) is { } p ? SkillText.Worker(w, p, b.Id) : ""))));
        if (def.Harvest is { } h)
            text.AppendLine($"Видобуток: {defs.Resource(h.Resource).Name}, радіус {h.Radius:0} м");
        if (defs.RecipeFor(def.Id) is { } recipe)
        {
            var inputs = recipe.Inputs.Count == 0 ? "—" : string.Join(" + ", recipe.Inputs.Select(kv => $"{kv.Value} {defs.Resource(kv.Key).Name}"));
            var outputs = string.Join(" + ", recipe.Outputs.Select(kv => $"{kv.Value} {defs.Resource(kv.Key).Name}"));
            text.AppendLine($"Рецепт: {inputs} → {outputs} ({recipe.WorkTime:0} с)");
            if (state.Input is { } input) text.AppendLine($"  Сировина: {Contents(w, input)}");
            if (state.Output is { } output) text.AppendLine($"  Вироби: {Contents(w, output)}");
        }
        foreach (var made in w.ProductsOf(def))
            if (w.AutoLimitOf(b.Id, made) is { } auto) text.AppendLine($"Тримає запас на кілька днів, щоб не псувався: {defs.Resource(made).Name.ToLowerInvariant()} {auto}");
        if (def.ToolsRequired) text.AppendLine("Потрібні інструменти");
        var products = string.Join(", ", w.ProductsOf(def).Select(r => $"{defs.Resource(r).Name} {w.StockTotal(r)}"));
        if (products.Length > 0) text.AppendLine($"На складах: {products}");
        if (def.Farming is { } farming)
        {
            var fields = w.Buildings.Count(o => w.GetState(o.Id)?.Field is not null && o.Position.DistanceTo(b.Position) <= farming.Radius);
            text.AppendLine($"Полів у радіусі {farming.Radius:0} м: {fields}" + (fields == 0 ? " — поставте поля поруч!" : ""));
            if (w.GetState(b.Id) is { AutoLimit: true, IsComplete: true } && FoodOutlookRules.HasEnoughSown(w))
                text.AppendLine("Їжі до нового врожаю досить: нових полів під неї не сіють");
        }
        if (def.Research is { } research)
            text.AppendLine($"Дослідження: {(w.Research.Current is { } tech ? defs.Tech(tech).Name : "не вибрано")} · {research.PointsPerCycle:0.#} оч. за {research.WorkTime:0} с роботи");
    }

    private static string Contents(GameWorld w, Settlement.Simulation.Resources.Stockpile pile)
    {
        var items = pile.Contents.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}").ToList();
        return items.Count == 0 ? "порожньо" : string.Join(", ", items);
    }

    private static void Level(StringBuilder text, GameWorld w, Building b, BuildingState state)
    {
        if (state.Upgrade is { } up) Works(text, w, up.Required, up.DeliveredAmount, up.WorkDone, up.WorkRequired);
        else if (w.NextLevel(b.DefId, state.Level) is { } next)
        {
            var gain = new List<string>();
            if (next.Beds is { } beds) gain.Add($"місць {beds}");
            if (next.Workers is { } workers) gain.Add($"робітників {workers}");
            if (next.StorageCapacity is { } cap) gain.Add($"склад {cap}");
            if (next.WorkSpeed > 1) gain.Add($"швидкість ×{next.WorkSpeed:0.##}");
            text.AppendLine($"Рівень {state.Level + 1}: {string.Join(", ", gain)}; ціна: {Price(w, next.Cost)}");
            if (!w.Research.IsDone(next.RequiresTech)) text.AppendLine($"Потрібна технологія: {w.Defs.Tech(next.RequiresTech!).Name}");
        }
    }

    private static void Field(StringBuilder text, GameWorld w, FieldState field)
    {
        var defs = w.Defs;
        text.AppendLine($"Культура: {defs.Crop(field.Crop).Name} (сіють: {string.Join(", ", defs.Crop(field.Crop).SowSeasons.Select(s => defs.Seasons.First(x => x.Id == s).Name.ToLowerInvariant()))})");
        text.AppendLine($"Стан: {Units.Describe(field.Stage)}" + (field.Growing is { } g && g != field.Crop ? $" ({defs.Crop(g).Name})" : ""));
        text.AppendLine($"Родючість ґрунту: {field.Fertility * 100:0}%");
        if (field.Soil < defs.Soil.TiredBelow)
            text.AppendLine("Земля виснажена. Дайте полю відпочити або змініть культуру.");
        if (field.Resting) text.AppendLine(field.Stage == FieldStage.Fallow ? "Під паром: відпочиває, не сіється." : "Після жнив піде під пар.");
        else if (field.Stage == FieldStage.Fallow && SoilRules.SeedFor(defs, defs.Crop(field.Crop), field.AreaM2) is > 0 and var seed)
        {
            var goods = defs.Crop(field.Crop).Resource;
            text.AppendLine($"Насіння треба: {seed} (на складах {defs.Resource(goods).Name.ToLowerInvariant()} {w.StockTotal(goods)})");
        }
        if (field.Stage == FieldStage.Growing && field.Sown < 1) text.AppendLine($"Насіння бракувало: урожай {field.Sown * 100:0}% від повного");
        if (field.Stage == FieldStage.Growing)
        {
            var crop = defs.Crop(field.Growing!);
            text.AppendLine($"Очікуваний урожай: {field.ExpectedYield(w.YieldPer100M2(crop))} {defs.Resource(crop.Resource).Name}");
        }
        if (field.Stage == FieldStage.Ripe) text.AppendLine($"Залишилось зібрати: {field.Remaining} (здоров'я {field.Health * 100:0}%)");
        if (w.CropDamagePerDay > 0 && field.Stage != FieldStage.Fallow)
            text.AppendLine($"Погода шкодить посівам: −{w.CropDamagePerDay * 100:0}% за день");
    }

    /// <summary>Condition, wear, soot and repair (stage R9e), all as the simulation has them.</summary>
    private static void Condition(StringBuilder text, GameWorld w, BuildingDef def, BuildingId id, BuildingState state)
    {
        var settings = w.Defs.Condition;
        var condition = w.ConditionOf(id);
        var wears = w.Defs.WearDaysOf(def) > 0;
        if (condition == BuildingCondition.Damaged)
            text.AppendLine($"Працює на {settings.DamagedWorkPenalty * 100:0}% повільніше й не бере участі в комбінаціях");
        if (wears && state.Wear >= 1 - 1e-9)
            text.AppendLine($"Цілком зношена: занепадає ({settings.DecayPerDay * 100:0.#}% міцності на добу)");
        if (state.Repair is { } repair)
        {
            var started = repair.WorkDone > 0 || repair.Delivered.Values.Any(v => v > 0);
            text.AppendLine($"Ремонт ({Units.Describe(state.RepairPriority)}): {repair.Progress * 100:0}%" + (started ? "" : " — чекає будівельників"));
            Works(text, w, repair.Required, repair.DeliveredAmount, repair.WorkDone, repair.WorkRequired);
        }
        else if (state.RepairPriority == RepairPriority.Off)
            text.AppendLine("Ремонт вимкнено: будівля старітиме й зрештою стане руїною");
        else if (wears || def.Hp > 0)
            text.AppendLine($"Ремонт ({Units.Describe(state.RepairPriority)}) почнеться при зносі {settings.RepairAtWear * 100:0}%"
                + (def.Hp > 0 ? $" або міцності нижче {settings.RepairBelowHp * 100:0}%" : ""));
    }

    private static void Graves(StringBuilder text, GameWorld w, BuildingDef def, BuildingState state)
    {
        text.AppendLine($"Могил: {state.Graves.Count} з {def.Graves}");
        foreach (var g in state.Graves.TakeLast(5).Reverse()) text.AppendLine($"  {g.Name}{(g.Age is { } age ? $", {AgeWords.Years(age)}" : "")}: {Chronicle.CauseName(w, g.Cause)}, день {g.Day}");
        if (state.Graves.Count >= def.Graves) text.AppendLine("Місця більше немає: потрібен ще один цвинтар");
    }

    private static void Defence(StringBuilder text, GameWorld w, BuildingDef def, BuildingId id, BuildingState state)
    {
        if (def.Defense is { } defense)
        {
            text.AppendLine($"Гарнізон: {state.Garrison.Count}/{defense.Garrison}, дальність {defense.Range:0} м, " +
                            $"шкода {defense.Damage:0} за постріл на кожного солдата");
            foreach (var sid in state.Garrison) text.AppendLine($"  {w.GetSettler(sid)?.Name}");
        }
        if (def.Alarm is { } bell)
        {
            var hear = w.Settlers.Count(s => AlarmRules.Hears(w, [w.GetBuilding(id)!], s.Position));
            text.AppendLine(AlarmRules.Tolls(w, id) ? "Б'є на сполох: люди біжать у схованки" : "Мовчить: ворогів не видно")
                .AppendLine($"Помічає ворога за {bell.Notice:0} м (у тумані ближче), чути на {bell.Hearing:0} м")
                .AppendLine($"Зараз почули б: {hear} з {w.SettlerCount}");
        }
        if (def.Barracks is not null)
        {
            var squads = w.Squads.Values.Where(q => q.Home == id).ToList();
            text.AppendLine(squads.Count == 0 ? "Солдатів ще немає. Навчити:" : "Загони: " + string.Join(", ", squads.Select(q => $"{q.Name} ({q.Members.Count})")) + ". Навчити:");
            foreach (var unit in w.Defs.Units.Where(u => def.Barracks.Units.Contains(u.Id)))
            {
                var equipment = unit.Equipment.Count == 0 ? "без спорядження"
                    : string.Join(", ", unit.Equipment.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value} (є {w.StockTotal(kv.Key)})"));
                text.AppendLine($"  {unit.Name}: {equipment}");
            }
        }
        if (def.Healing is not null)
        {
            var (sick, wounded) = (w.Settlers.Count(s => s.Disease is not null), w.Settlers.Count(s => s.Wound is { Treated: false }));
            text.AppendLine(state.Workers.Count > 0 ? $"Лікує хворих і перев'язує рани (хворих зараз: {sick}, ран без перев'язки: {wounded})" : "Немає травниці — ніхто не лікує й не перев'язує");
        }
    }

    /// <summary>The combinations block of the building panel: active, paused and possible ones.</summary>
    private static void Combos(StringBuilder text, GameWorld w, Building b, BuildingId id)
    {
        var defs = w.Defs;
        var rules = defs.Combos.Where(r => r.A == b.DefId || r.B == b.DefId).ToList();
        if (rules.Count == 0) return;
        var active = w.Combos.Of(id).ToList();
        foreach (var c in active)
        {
            var partner = w.GetBuilding(c.A == id ? c.B : c.A);
            text.AppendLine($"● {defs.Combo(c.Combo).Name}: з «{(partner is null ? "?" : defs.Building(partner.DefId).Name)}» ({c.Gap:0.#} м)");
        }
        var paused = ComboRules.Paused(w, id);
        foreach (var (rule, _, reason) in paused)
            text.AppendLine($"◐ {rule.Name} не діє: {reason}");
        foreach (var rule in rules.Where(r => active.All(c => c.Combo != r.Id) && paused.All(p => p.Rule.Id != r.Id)))
        {
            var other = rule.A == b.DefId ? rule.B : rule.A;
            text.AppendLine($"○ {rule.Name}: поставте «{defs.Building(other).Name}» не далі {rule.Within:0.#} м");
        }
        var bonus = w.Combos.BonusOf(id);
        if (!bonus.IsNone)
        {
            var parts = new List<string>();
            if (bonus.WorkSpeed > 0) parts.Add(ComboRules.DescribeBonus(ComboBonusKind.WorkSpeed, bonus.WorkSpeed));
            if (bonus.Carry > 0) parts.Add(ComboRules.DescribeBonus(ComboBonusKind.Carry, bonus.Carry));
            if (bonus.Mood > 0) parts.Add(ComboRules.DescribeBonus(ComboBonusKind.Mood, bonus.Mood));
            text.AppendLine("Разом: " + string.Join(", ", parts));
        }
    }
}
