using System.Globalization;
using Settlement.Core.Defs;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>One line of why a faction thinks of the player as it does.</summary>
/// <param name="Now">What it still adds to the attitude.</param>
public sealed record AttitudeReason(string Text, double Now);

/// <summary>The words of the diplomacy window (factions stage Ф2): attitude and its reasons, news and rumours, people on the road.</summary>
public static class FactionWords
{
    public static string Attitude(double a) => a switch
    {
        <= -50 => "ворожнеча",
        < -15 => "неприязнь",
        < 15 => "байдужість",
        < 50 => "приязнь",
        _ => "дружба",
    };

    /// <summary>A change with its sign, whole numbers unless it is small.</summary>
    public static string Signed(double v)
    {
        var r = Math.Round(v, Math.Abs(v) < 10 ? 1 : 0);
        return r == 0 ? "0" : (r > 0 ? "+" : "−") + Math.Abs(r).ToString("0.#", CultureInfo.InvariantCulture);
    }

    public static string Number(Estimate e) => e.Exact ? $"{e.Low:0}" : e.Low <= 0 ? $"до {e.High:0}" : $"{e.Low:0}–{e.High:0}";

    public static string Source(FactionReport r) => r.Knowledge switch
    {
        Knowledge.Ally => "Союзники нічого не приховують.",
        Knowledge.News => r.Age == 0 ? "Свіжі новини від купців чи посольства." : $"Новини від купців чи посольства, днів тому: {r.Age}.",
        _ => r.Age < 0 ? "Лише чутки: ви ще не торгували з ними." : $"Лише чутки: востаннє торгували {r.Age} дн. тому.",
    };

    /// <summary>Temper, then the remembered deeds from the newest, then what is long past; the numbers add up to the attitude.</summary>
    public static List<AttitudeReason> Reasons(GameWorld w, Faction f)
    {
        var list = new List<AttitudeReason> { new("Їхня вдача", DiplomacyRules.Def(w, f).BaseAttitude) };
        if (f.Kin is { } kin) list.Add(new($"Ви родичі: у вас живе {(w.GetSettler(new(kin)) ?? w.GetAway(new(kin)))?.Name ?? "їхня людина"}", w.Defs.Diplomacy.Deals.KinAttitude));
        list.AddRange(f.Deeds.AsEnumerable().Reverse().Select(d => new AttitudeReason($"День {d.Day + 1}: {Deed(w, d)}", d.Weight)));
        var past = FactionLore.Forgotten(w, f);
        if (Math.Abs(past) >= 0.05) list.Add(new("Давні справи", past));
        return list;
    }

    public static string Deed(GameWorld w, Deed d)
    {
        string Faction() => d.Subject is null ? "" : DiplomacyRules.Name(w, d.Subject);
        string Goods() => d.Subject is { } r && w.Defs.HasResource(r) ? $"{w.Defs.Resource(r).Name} {d.Amount}" : "";
        var text = d.Kind switch
        {
            DeedKind.Gift => $"ваш подарунок, {Goods()}",
            DeedKind.Trade => "торгівля з їхнім караваном",
            DeedKind.TradeAgreement => "укладено торговий договір",
            DeedKind.Alliance => "укладено союз",
            DeedKind.TreatyBroken => "ви розірвали договір",
            DeedKind.RequestDone => $"ви виконали прохання, {Goods()}",
            DeedKind.RequestRefused => "ви відмовили в проханні",
            DeedKind.RequestIgnored => "ви не відповіли на прохання",
            DeedKind.SupportedUs => $"ви підтримали їх проти «{Faction()}»",
            DeedKind.SupportedEnemy => $"ви підтримали їхнього ворога, «{Faction()}»",
            DeedKind.AskedAid => "ви просили допомоги",
            DeedKind.WarByPlayer => "ви оголосили їм війну",
            DeedKind.WarByFaction => "вони оголосили вам війну",
            DeedKind.WarOnFriend => $"ви напали на їхніх друзів, «{Faction()}»",
            DeedKind.WarOnFoe => $"ви напали на їхніх недругів, «{Faction()}»",
            DeedKind.LoanRepaid => "ви повернули борг",
            DeedKind.LoanOverdue => "прострочений борг",
            DeedKind.Protection => "ви під їхнім захистом",
            DeedKind.ProtectionEnded => "захист припинено",
            DeedKind.ProtectedByFoe => $"вас захищає їхній ворог, «{Faction()}»",
            DeedKind.TributePaid => "ви сплатили данину",
            DeedKind.TributeRefused => "ви відмовили в данині",
            DeedKind.Felling => "ви вирубуєте забагато лісу",
            DeedKind.Planting => "ви садите ліс",
            DeedKind.Marriage => "зіграно весілля",
            DeedKind.KinDied => "померла їхня людина, що жила у вас",
            DeedKind.RefugeesTaken => "ви прийняли біженців",
            DeedKind.RefugeesRefused => "ви не прийняли біженців",
            DeedKind.Truce => "ви відкупилися від злодіїв",
            DeedKind.ThievesCaught => "ви спіймали їхнього злодія",
            DeedKind.GuestHungry => "їхнього гостя не нагодували",
            _ => "укладено мир",
        };
        return d.Count > 1 && d.Kind is not (DeedKind.Gift or DeedKind.RequestDone) ? $"{text} ×{d.Count}" : text;
    }

    /// <summary>What the faction deals in, and how these deals stand now.</summary>
    public static List<string> Deals(GameWorld w, Faction f)
    {
        var (def, s) = (DiplomacyRules.Def(w, f), w.Defs.Diplomacy.Deals);
        var list = new List<string>();
        if (f.Loan is { } loan) list.Add($"Ваш борг: {DealRules.Owed(f)} монет, " + (DealRules.Overdue(w, f) > 0 ? $"прострочено на {DealRules.Overdue(w, f)} дн.!" : $"повернути до дня {loan.Due + 1}."));
        if (f.Protects) list.Add($"Захищає вас: {s.ProtectionPay} монет, наступна плата — день {f.NextProtectionPay + 1}.");
        foreach (var deal in def.Deals)
            list.Add(deal switch
            {
                DealKinds.Fair => $"Ярмарок у столиці: купують дорожче за каравани" + (DealRules.NextFair(w, f) > w.Day ? $", наступний — день {DealRules.NextFair(w, f) + 1}." : "."),
                DealKinds.Loan => $"Позичає до {s.LoanMax} монет на {s.LoanDays} дн., віддати на {s.LoanInterest * 100:0}% більше.",
                DealKinds.Protection => $"Бере під захист: {s.ProtectionPay} монет кожні {s.ProtectionEveryDays} дн.",
                DealKinds.Marriage => f.Kin is null ? $"Весілля (від ставлення {s.MarriageFrom:0}): їхня людина переїде до вас, а дружба стане міцнішою." : "Ви родичі: їхня людина живе у вас.",
                DealKinds.Truce => w.Day <= f.TruceUntil ? $"Відкуп сплачено: не крадуть і не нападають до дня {f.TruceUntil + 1}."
                    : $"Відкуп: {s.TrucePrice} монет — і {s.TruceDays} дн. без крадіжок і набігів.",
                DealKinds.Order => "Кує на замовлення: " + string.Join(", ", def.Crafts.Select(r => w.Defs.Resource(r).Name)) + ".",
                _ => $"Вчить травництва одну людину: {s.LearnPrice} монет.",
            });
        if (def.DemandsTribute) list.Add("Вимагає данину зі слабших.");
        if (def.Merciful) list.Add("Шле лікаря, коли у вас хворіють; просить прийняти біженців.");
        if (def.Horde) list.Add(f.Alliance || f.Kin is not null ? "З друзів і родичів відкупу не беруть." : f.TributeUntil >= w.Day ? $"Відкуп сплачено: мир до дня {f.TributeUntil + 1}, а якщо нападуть інші — прийде підмога."
            : $"Щоосені вимагає відкуп: {w.Defs.Resource(s.HordeResource).Name}, зараз це було б {DealRules.HordeDemand(w)}. Не платити — чекати загону.");
        if (def.Brigands) list.Add(DealRules.Beaten(w, f) ? "Розбиті: поки що не крадуть і не нападають."
            : DealRules.Prowls(w, f) ? $"Крадуть зі складів і нападають. Ваша варта спіймає злодія з імовірністю {DealRules.CatchChance(w) * 100:0}%." : "Зараз вас не чіпають.");
        if (def.LovesForest) list.Add("Не любить великої вирубки, радіє посадженому лісу.");
        if (def.Specialist is { } guest) list.Add($"У дружбі (від {s.GuestFrom:0}) шле на поміч: {guest.Name} — {guest.Does}. Можна й запросити посольством (від {s.InviteFrom:0}, {s.InvitePrice} монет).");
        return list;
    }

    /// <summary>What a speaker is like, by its tact 0..1.</summary>
    public static string Speaker(double tact) => tact switch { >= 0.75 => "чудово", >= 0.55 => "добре", >= 0.35 => "так собі", _ => "кепсько" };

    public static string Purpose(EmbassyPurpose p) => p switch
    {
        EmbassyPurpose.TradeAgreement => "торговий договір",
        EmbassyPurpose.Alliance => "союз",
        EmbassyPurpose.Peace => "мир",
        EmbassyPurpose.Fair => "ярмарок",
        EmbassyPurpose.Loan => "позика",
        EmbassyPurpose.Protection => "захист",
        EmbassyPurpose.Order => "замовлення",
        EmbassyPurpose.Learn => "наука про трави",
        EmbassyPurpose.Marriage => "весілля",
        EmbassyPurpose.Invite => "запросити майстра",
        EmbassyPurpose.Truce => "відкуп",
        _ => "подарунок",
    };

    /// <summary>Where the player's embassy is and what it is about.</summary>
    public static string Embassy(GameWorld w, Embassy e, double days)
    {
        var left = $"{Math.Max(1, (int)Math.Ceiling(e.End - days - 1e-9))} дн.";
        var where = e.Phase switch
        {
            EmbassyPhase.Gathering => "збирається в дорогу",
            EmbassyPhase.Going => $"у дорозі, буде там через {left}",
            EmbassyPhase.Staying => "у столиці",
            EmbassyPhase.Held => $"у полоні, викуп {EmbassyRules.Ransom(w, e)} монет",
            EmbassyPhase.TurningBack => "повертає додому",
            _ => $"повертається, буде вдома через {left}",
        };
        return $"Ваше посольство ({Purpose(e.Purpose)}) · {DiplomacyRules.Name(w, e.Faction)} · {where}";
    }

    /// <summary>Who is on the road, where to and for how long; how many warriors only as far as the player may know.</summary>
    public static string March(GameWorld w, Journey j, double days)
    {
        var left = $"{WorldMapSketch.DaysLeft(j, days)} дн.";
        var who = DiplomacyRules.Name(w, j.Faction);
        if (j.Kind == PartyKind.Envoy) return $"Посланець до вас · {who} · {left}";
        if (j.Kind == PartyKind.Guest) return $"{w.Defs.Factions.FirstOrDefault(f => f.Id == j.Faction)?.Specialist?.Name ?? "Гість"} іде до вас на поміч · {who} · {left}";
        if (j.Kind == PartyKind.Caravan) return $"Торговий караван до вас · {who} · {left}";
        var known = w.Diplomacy.Get(j.Faction) is { } f && FactionLore.Report(w, f).Knowledge != Knowledge.Rumour;
        var men = Number(known ? new Estimate(j.Count, j.Count) : FactionLore.Rough(j.Count));
        return j.Kind == PartyKind.Band ? $"Загін по відкуп, якого ви не дали · {who} · воїнів {men} · {left}"
            : j.AgainstPlayer ? $"Військо проти вас · {who} · воїнів {men} · {left}"
            : $"Військо · {who} іде на «{DiplomacyRules.Name(w, j.Target!)}» · воїнів {men} · {left}";
    }
}
