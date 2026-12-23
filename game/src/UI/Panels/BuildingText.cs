using System.Text;
using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Farming;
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

    public static string OfBuilding(GameWorld w, Building b, BuildingState state)
    {
        var defs = w.Defs;
        var id = b.Id;
        var def = defs.Building(b.DefId);
        var category = defs.Categories.FirstOrDefault(c => c.Id == def.Category)?.Name ?? def.Category;
        var text = new StringBuilder();
        text.AppendLine($"Категорія: {category}");
        text.AppendLine($"Розмір: {def.Width:0.#} × {def.Depth:0.#} м, поворот {Mathf.RadToDeg(b.Rotation):0}°");

        if (state.Site is { } site)
        {
            text.AppendLine($"Будується: {site.Progress * 100:0}%");
            foreach (var (res, need) in site.Required)
                text.AppendLine($"  {defs.Resource(res).Name}: {site.DeliveredAmount(res)}/{need}");
            text.AppendLine($"  Робота: {site.WorkDone:0}/{site.WorkRequired:0} с");
            if (state.Unreachable) text.AppendLine("Мешканці не можуть дійти до входу!");
        }
        else
        {
            Level(text, w, b, def, state);
            if (state.Field is { } field) Field(text, w, field);
            if (w.WorkersOf(id) > 0) Work(text, w, def, id, state);
            if (def.Farming is { } farming)
            {
                var fields = w.Buildings.Where(o => w.GetState(o.Id)?.Field is not null && o.Position.DistanceTo(b.Position) <= farming.Radius).ToList();
                text.AppendLine($"Полів у радіусі {farming.Radius:0} м: {fields.Count}" + (fields.Count == 0 ? " — поставте поля поруч!" : ""));
            }
            if (def.Research is { } research)
                text.AppendLine($"Дослідження: {(w.Research.Current is { } t ? defs.Tech(t).Name : "не вибрано")} · {research.PointsPerCycle:0.#} оч. за {research.WorkTime:0} с роботи");
            if (def.TradePost) text.AppendLine("Сюди приходять каравани (панель «Торгівля»).");
            Condition(text, w, def, id, state);
            Threats(text, w, def, id, state);
            Combos(text, w, b, id);
            if (w.BedsOf(id) > 0)
            {
                text.AppendLine($"Мешканці: {state.Residents.Count}/{w.BedsOf(id)}");
                foreach (var rid in state.Residents) text.AppendLine($"  {w.GetSettler(rid)?.Name}");
            }
            foreach (var (need, value) in def.Services)
                text.AppendLine($"Задовольняє: {Names.Need(w, need)} +{value * 100:0}% за {def.ServiceTime:0} с");
            if (def.CoverageNeed is { } cov)
                text.AppendLine($"Дає {Names.Need(w, cov)} житлам у радіусі {def.CoverageRadius:0} м");
            if (state.Storage is { } storage)
            {
                text.AppendLine($"Склад: {storage.Total}/{storage.Capacity}");
                foreach (var r in defs.Resources)
                    if (storage.Amount(r.Id) > 0) text.AppendLine($"  {r.Name}: {storage.Amount(r.Id)}");
            }
        }
        return text.Tidy();
    }

    /// <summary>A ruin (stage R9d): what it was, why it fell, clearing and restoring.</summary>
    public static string OfRuin(GameWorld w, Ruin ruin)
    {
        var defs = w.Defs;
        var def = defs.Building(ruin.DefId);
        var text = new StringBuilder();
        if (def.Levels.Count > 0) text.AppendLine($"Рівень: {ruin.Level}");
        text.AppendLine($"Зруйновано на день {ruin.Day + 1}: {Names.Cause(w, ruin.Cause)}");
        text.AppendLine($"Прохідна, але рух через неї в {defs.Condition.RuinMoveCost:0.#} раза повільніший; будувати тут не можна.");
        var (full, work) = Settlement.Simulation.World.GameWorld.CostUpToLevel(def, ruin.Level);
        var salvage = string.Join(", ", full.Select(kv => (defs.Resource(kv.Key).Name, (int)Math.Floor(kv.Value * defs.Condition.ClearSalvageShare + 1e-9)))
            .Where(x => x.Item2 > 0).Select(x => $"{x.Name} {x.Item2}"));
        if (ruin.Clearing is { } clearing)
            text.AppendLine($"Розчищається: {clearing.WorkDone:0}/{clearing.WorkRequired:0} с роботи будівельників");
        else
            text.AppendLine($"Розчистити: {defs.Condition.ClearWorkShare * work:0} с роботи; повернеться {(salvage.Length > 0 ? salvage : "нічого")}");
        var (restore, restoreWork) = w.RestoreCostOf(ruin);
        text.AppendLine($"Відновити: {string.Join(", ", restore.Select(kv => $"{defs.Resource(kv.Key).Name} {kv.Value}"))}, {restoreWork:0} с роботи " +
                        $"(нова коштувала б {string.Join(", ", full.Select(kv => $"{defs.Resource(kv.Key).Name} {kv.Value}"))})");
        return text.Tidy();
    }

    private static void Work(StringBuilder text, GameWorld w, BuildingDef def, BuildingId id, BuildingState state)
    {
        var defs = w.Defs;
        text.AppendLine($"Працівники: {state.Workers.Count}/{state.WorkerLimit} (місць {w.WorkersOf(id)})");
        foreach (var wid in state.Workers) text.AppendLine($"  {w.GetSettler(wid)?.Name}");
        text.AppendLine($"Стан: {Units.Describe(state.Status)}");
        text.AppendLine($"Пріоритет: {state.Priority}/{BuildingState.MaxPriority}");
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
        if (def.ToolsRequired) text.AppendLine("Потрібні інструменти");
        var products = string.Join(", ", w.ProductsOf(def).Select(r => $"{defs.Resource(r).Name} {w.StockTotal(r)}"));
        text.AppendLine($"Ліміт запасу: {(state.StockLimit is { } l ? l.ToString() : "без ліміту")} (на складах: {products})");
        if (state.Paused) text.AppendLine("ПРИЗУПИНЕНО");
    }

    private static string Contents(GameWorld w, Settlement.Simulation.Resources.Stockpile pile)
    {
        var items = pile.Contents.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}").ToList();
        return items.Count == 0 ? "порожньо" : string.Join(", ", items);
    }

    private static void Level(StringBuilder text, GameWorld w, Building b, BuildingDef def, BuildingState state)
    {
        if (def.Levels.Count == 0) return;
        text.AppendLine($"Рівень: {state.Level} з {def.Levels.Count + 1}" + (w.WorkSpeedOf(b.Id) > 1 ? $" (швидкість роботи ×{w.WorkSpeedOf(b.Id):0.##})" : ""));
        if (state.Upgrade is { } up)
        {
            text.AppendLine($"Покращення будується: {up.Progress * 100:0}%");
            foreach (var (res, need) in up.Required)
                text.AppendLine($"  {w.Defs.Resource(res).Name}: {up.DeliveredAmount(res)}/{need}");
        }
        else if (w.NextLevel(b.DefId, state.Level) is { } next)
        {
            var cost = string.Join(", ", next.Cost.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}"));
            var gain = new List<string>();
            if (next.Beds is { } beds) gain.Add($"місць {beds}");
            if (next.Workers is { } workers) gain.Add($"робітників {workers}");
            if (next.StorageCapacity is { } cap) gain.Add($"склад {cap}");
            if (next.WorkSpeed > 1) gain.Add($"швидкість ×{next.WorkSpeed:0.##}");
            text.AppendLine($"Рівень {state.Level + 1}: {string.Join(", ", gain)}; ціна: {cost}");
            if (!w.Research.IsDone(next.RequiresTech)) text.AppendLine($"  Потрібна технологія: {w.Defs.Tech(next.RequiresTech!).Name}");
        }
    }

    private static void Field(StringBuilder text, GameWorld w, FieldState field)
    {
        var defs = w.Defs;
        text.AppendLine($"Культура: {defs.Crop(field.Crop).Name} (сіють: {string.Join(", ", defs.Crop(field.Crop).SowSeasons.Select(s => defs.Seasons.First(x => x.Id == s).Name.ToLowerInvariant()))})");
        text.AppendLine($"Стан: {Units.Describe(field.Stage)}" + (field.Growing is { } g && g != field.Crop ? $" ({defs.Crop(g).Name})" : ""));
        text.AppendLine($"Родючість ґрунту: {field.Fertility * 100:0}%");
        if (field.Stage == FieldStage.Growing)
        {
            var crop = defs.Crop(field.Growing!);
            text.AppendLine($"Ріст: {field.Growth * 100:0}%   Здоров'я посівів: {field.Health * 100:0}%");
            text.AppendLine($"Очікуваний урожай: {field.ExpectedYield(crop.YieldPer100M2)} {defs.Resource(crop.Resource).Name}");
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
        var line = $"Стан: {Units.Describe(condition)}";
        if (wears) line += $", знос {state.Wear * 100:0}%";
        if (state.Scorch > 0) line += $", кіптява {state.Scorch * 100:0}%";
        text.AppendLine(line);
        if (condition == BuildingCondition.Damaged)
            text.AppendLine($"  Працює на {settings.DamagedWorkPenalty * 100:0}% повільніше й не бере участі в комбінаціях");
        if (wears && state.Wear >= 1 - 1e-9)
            text.AppendLine($"  Цілком зношена: занепадає ({settings.DecayPerDay * 100:0.#}% міцності на добу)");
        if (state.Repair is { } repair)
        {
            var started = repair.WorkDone > 0 || repair.Delivered.Values.Any(v => v > 0);
            text.AppendLine($"Ремонт ({Units.Describe(state.RepairPriority)}): {repair.Progress * 100:0}%" + (started ? "" : " — чекає будівельників"));
            foreach (var (res, need) in repair.Required)
                text.AppendLine($"  {w.Defs.Resource(res).Name}: {repair.DeliveredAmount(res)}/{need}");
            text.AppendLine($"  Робота: {repair.WorkDone:0}/{repair.WorkRequired:0} с");
        }
        else if (state.RepairPriority == RepairPriority.Off)
            text.AppendLine("Ремонт вимкнено: будівля старітиме й зрештою стане руїною");
        else if (wears || def.Hp > 0)
            text.AppendLine($"Ремонт ({Units.Describe(state.RepairPriority)}) почнеться при зносі {settings.RepairAtWear * 100:0}%"
                + (def.Hp > 0 ? $" або міцності нижче {settings.RepairBelowHp * 100:0}%" : ""));
    }

    private static void Threats(StringBuilder text, GameWorld w, BuildingDef def, BuildingId id, BuildingState state)
    {
        if (state.Hp < def.Hp) text.AppendLine($"Міцність: {state.Hp:0}/{def.Hp:0}");
        if (state.Burning) text.AppendLine($"ГОРИТЬ! Сила вогню {state.Fire * 100:0}%");
        if (def.Defense is { } defense)
        {
            text.AppendLine($"Гарнізон: {state.Garrison.Count}/{defense.Garrison}, дальність {defense.Range:0} м, " +
                            $"шкода {defense.Damage:0} за постріл на кожного солдата");
            foreach (var sid in state.Garrison) text.AppendLine($"  {w.GetSettler(sid)?.Name}");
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
            var sick = w.Settlers.Count(s => s.Disease is not null);
            text.AppendLine(state.Workers.Count > 0 ? $"Лікує хворих (хворих зараз: {sick})" : "Немає травниці — ніхто не лікує");
        }
        if (def.Wall) text.AppendLine("Вороги не пройдуть, доки не зруйнують.");
        if (def.Gate) text.AppendLine("Мешканці проходять, вороги — ні.");
    }

    /// <summary>The combinations block of the building panel: active, paused and possible ones.</summary>
    private static void Combos(StringBuilder text, GameWorld w, Building b, BuildingId id)
    {
        var defs = w.Defs;
        var rules = defs.Combos.Where(r => r.A == b.DefId || r.B == b.DefId).ToList();
        if (rules.Count == 0) return;
        text.AppendLine("Комбінації:");
        var active = w.Combos.Of(id).ToList();
        foreach (var c in active)
        {
            var partner = w.GetBuilding(c.A == id ? c.B : c.A);
            text.AppendLine($"  ● {defs.Combo(c.Combo).Name}: з «{(partner is null ? "?" : defs.Building(partner.DefId).Name)}» ({c.Gap:0.#} м)");
        }
        var paused = ComboRules.Paused(w, id);
        foreach (var (rule, _, reason) in paused)
            text.AppendLine($"  ◐ {rule.Name} не діє: {reason}");
        foreach (var rule in rules.Where(r => active.All(c => c.Combo != r.Id) && paused.All(p => p.Rule.Id != r.Id)))
        {
            var other = rule.A == b.DefId ? rule.B : rule.A;
            text.AppendLine($"  ○ {rule.Name}: поставте «{defs.Building(other).Name}» не далі {rule.Within:0.#} м");
        }
        var bonus = w.Combos.BonusOf(id);
        if (!bonus.IsNone)
        {
            var parts = new List<string>();
            if (bonus.WorkSpeed > 0) parts.Add(ComboRules.DescribeBonus(ComboBonusKind.WorkSpeed, bonus.WorkSpeed));
            if (bonus.Carry > 0) parts.Add(ComboRules.DescribeBonus(ComboBonusKind.Carry, bonus.Carry));
            if (bonus.Mood > 0) parts.Add(ComboRules.DescribeBonus(ComboBonusKind.Mood, bonus.Mood));
            text.AppendLine("  Разом: " + string.Join(", ", parts));
        }
    }
}
