using Settlement.Core.Defs;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>What a panel says of a person's age and family (С3).</summary>
public static class FamilyText
{
    /// <summary>«Жінка, 34 роки», «Літній чоловік, 68 років», «Хлопчик, 5 років», «Немовля, хлопчик».</summary>
    public static string Who(GameWorld w, Settler s)
    {
        var male = s.Sex == Sex.Male;
        var age = w.AgeOf(s);
        if (age == 0) return "Немовля, " + (male ? "хлопчик" : "дівчинка");
        return $"{(FamilyRules.IsChild(w, s) ? male ? "Хлопчик" : "Дівчинка" : AgeRules.IsOld(w, s) ? male ? "Літній чоловік" : "Літня жінка" : male ? "Чоловік" : "Жінка")}, {AgeWords.Years(age)}";
    }

    /// <summary>Lines about the family, each after a line break; empty for one who has none.</summary>
    public static string Lines(GameWorld w, Settler s)
    {
        Settler? Find(int? id) => id is { } x ? w.GetSettler(new SettlerId(x)) ?? w.GetAway(new SettlerId(x)) : null;
        var lines = new List<string>();
        if (Find(s.Spouse) is { } spouse) lines.Add($"Пара: {spouse.Name}");
        if (Find(s.Betrothed) is { } promised) lines.Add($"Заручини: {promised.Name}, весілля " + Math.Max(0, s.WeddingDay - w.Day) switch { 0 => "ось-ось", 1 => "завтра", var n => $"за {n} дн." });
        if (s.DueAt is { } due) lines.Add($"Чекає на дитину: ще ≈{Math.Max(1, Math.Ceiling(due - w.Day)):0} дн.");
        if (FamilyRules.ChildrenOf(w, s).OrderBy(c => c.Id.Value).Select(c => $"{c.Name} ({w.AgeOf(c)})").ToList() is { Count: > 0 } children) lines.Add("Діти: " + string.Join(", ", children));
        if (new[] { Find(s.Mother), Find(s.Father) }.OfType<Settler>().Select(p => p.Name).ToList() is { Count: > 0 } parents) lines.Add("Батьки: " + string.Join(", ", parents));
        if (Find(s.Guardian) is { } guardian) lines.Add($"Сирота, живе в родині: {guardian.Name}" + (Find(guardian.Spouse) is { } other ? $" і {other.Name}" : ""));
        else if (ChildhoodRules.IsOrphan(w, s)) lines.Add("Сирота: нікому взяти до себе. Потрібна сім'я з вільним ліжком");
        if (ChildhoodRules.WardsOf(w, s).OrderBy(c => c.Id.Value).Select(c => $"{c.Name} ({w.AgeOf(c)})").ToList() is { Count: > 0 } wards) lines.Add("Прийомні діти: " + string.Join(", ", wards));
        if (s.Heirloom is { } left) lines.Add($"Спадок від {left.From}: {w.Defs.Resource(left.Resource).Name.ToLowerInvariant()}");
        if (s.Namesake is not null) lines.Add("Ім'я на честь похованої людини");
        return string.Concat(lines.Select(l => "\n" + l));
    }

    /// <summary>«Дітей 4, старих 2, подружніх пар 3, чекають на дитину 1» for the statistics.</summary>
    public static string Count(GameWorld w) =>
        $"Дітей: {w.Settlers.Count(s => FamilyRules.IsChild(w, s))}, старих: {w.Settlers.Count(s => AgeRules.IsOld(w, s))}, подружніх пар: {w.Settlers.Count(s => s.Sex == Sex.Female && DealRules.Married(w, s))}, "
        + $"чекають на дитину: {w.Settlers.Count(s => s.DueAt is not null)}, ліжок бережуть для дітей: {FamilyRules.BedsKept(w)}";
}
