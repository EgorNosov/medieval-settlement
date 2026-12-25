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

    // ----- Fame (factions stage Ф8) -----

    public static string Fame(double fame) => fame switch
    {
        <= -50 => "розбійницька",
        <= -10 => "лиха",
        < 10 => "непевна",
        < 50 => "добра",
        _ => "люди слова",
    };

    /// <summary>What the faction has heard, what it makes of it, and what is said on the roads.</summary>
    public static string FameText(GameWorld w, Faction f)
    {
        var s = w.Defs.Diplomacy.Fame;
        var (heard, roads) = (FameRules.Of(w, f), FameRules.OnTheRoads(w));
        var lines = new List<string>
        {
            $"Ваша слава тут: {Fame(heard)} ({Signed(Math.Round(heard))}). На дорогах загалом: {Fame(roads)} ({Signed(Math.Round(roads))}).",
        };
        if (FameRules.Nickname(w) is { } nickname) lines.Add($"Сусіди звуть вас «{nickname}».");
        var bonus = FameRules.TreatyBonus(w, f);
        if (Math.Abs(bonus) >= 0.5) lines.Add(bonus > 0 ? $"Договори й угоди з ними легші: треба на {bonus:0.#} менше ставлення." : $"Договори й угоди з ними важчі: треба на {-bonus:0.#} більше ставлення.");
        if (FameRules.PriceFactor(w, f) is > 1.005 and var price) lines.Add($"Їхні купці беруть на {(price - 1) * 100:0}% дорожче.");
        if (FameRules.Fear(w, f) is > 1.005 and var fear) lines.Add($"Вас бояться: здаєтеся сильнішими на {(fear - 1) * 100:0}%.");
        if (heard <= -s.SurrenderFrom) lines.Add($"Мале місто сплатить данину без бою, якщо військо сильніше за захист у {s.SurrenderRatio.ToString("0.#", CultureInfo.InvariantCulture)} раза.");
        if (FameRules.Newcomers(w) is not 0 and var more) lines.Add(more > 0 ? $"Переселенців приходить більше: +{more} за раз." : $"Переселенців приходить менше: −{-more} за раз.");
        lines.Add(w.Diplomacy.Tales.Count > 0 ? "Що розповідають (і що з того важить тут):"
            : "Про вас іще нічого не розповідають. Добру славу дають прийняті біженці, вчасно повернутий борг і пощаджене місто, лиху — розірваний договір, прострочений борг і грабунок.");
        return string.Join("\n", lines);
    }

    /// <summary>The tales, the newest first, with what each weighs for this faction; one still on the road weighs nothing.</summary>
    public static List<AttitudeReason> Tales(GameWorld w, Faction f)
    {
        var heard = FameRules.Heard(w, f);
        return [.. w.Diplomacy.Tales.AsEnumerable().Reverse().Select(t => new AttitudeReason($"День {t.Day + 1}: {Tale(w, t)}" + (t.Sung is not null ? " (співають пісню)" : "") + (t.Atoned ? " (ченці заступилися)" : "")
            + (FameRules.Reaches(w, t, f) is var day && day > w.Day ? $" — дійде сюди в день {day + 1}" : ""), heard.Contains(t) ? FameRules.Now(w, t) : 0))];
    }

    public static string Tale(GameWorld w, Tale t)
    {
        var who = DiplomacyRules.Name(w, t.Faction);
        return t.Kind switch
        {
            TaleKind.TreatyBroken => $"розірвали договір, «{who}»",
            TaleKind.LoanOverdue => $"не повернули борг вчасно, «{who}»",
            TaleKind.LoanRepaid => $"чесно повернули борг, «{who}»",
            TaleKind.RefugeesTaken => $"прийняли біженців, «{who}»",
            TaleKind.Plundered => $"пограбували {t.Town}, «{who}»",
            TaleKind.CapitalRazed => $"знищили столицю {t.Town}, «{who}»",
            TaleKind.TownSpared => $"пощадили {t.Town}, «{who}»",
            _ => $"пощадили столицю {t.Town}, «{who}»",
        };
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
            DeedKind.FriendFell => $"ви знищили їхніх друзів, «{Faction()}»",
            DeedKind.FoeFell => $"ви знищили їхніх недругів, «{Faction()}»",
            DeedKind.FoughtTogether => $"спільна перемога, «{Faction()}»",
            DeedKind.LostTogether => $"спільна поразка, «{Faction()}»",
            DeedKind.Spared => "ви пощадили їхнє місто",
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
                DealKinds.Atone => $"Приймає пожертву, {w.Defs.Diplomacy.Fame.AtonePrice} монет: ченці заступаться, і найгірша чутка важитиме менше.",
                DealKinds.Truce => w.Day <= f.TruceUntil ? $"Відкуп сплачено: не крадуть і не нападають до дня {f.TruceUntil + 1}."
                    : $"Відкуп: {s.TrucePrice} монет — і {s.TruceDays} дн. без крадіжок і набігів.",
                DealKinds.Order => "Кує на замовлення: " + string.Join(", ", def.Crafts.Select(r => w.Defs.Resource(r).Name)) + ".",
                _ => $"Вчить травництва одну людину: {s.LearnPrice} монет.",
            });
        if (def.DemandsTribute) list.Add("Вимагає данину зі слабших.");
        if (def.Merciful) list.Add("Шле лікаря, коли у вас хворіють; просить прийняти біженців.");
        if (def.Horde) list.Add(f.Alliance || f.Kin is not null ? "З друзів і родичів відкупу не беруть." : f.TributeUntil >= w.Day ? $"Відкуп сплачено: мир до дня {f.TributeUntil + 1}, а якщо нападуть інші — прийде підмога."
            : $"Щоосені вимагає відкуп: {w.Defs.Resource(s.HordeResource).Name}, зараз це було б {DealRules.HordeDemand(w)}; візьме й інше ({string.Join(", ", s.HordeAccepts.Select(r => w.Defs.Resource(r).Name))}). Не платити — чекати загону.");
        if (def.Brigands) list.Add(DealRules.Beaten(w, f) ? "Розбиті: поки що не крадуть і не нападають."
            : DealRules.Prowls(w, f) ? $"Крадуть зі складів і нападають. Злодій приходить уночі сам, повільний і без охоти битися: один солдат упорається, а мури не пустять його до складу." : "Зараз вас не чіпають.");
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
        EmbassyPurpose.Atone => "пожертва",
        EmbassyPurpose.Assault => "похід",
        _ => "подарунок",
    };

    /// <summary>Where the player's embassy is and what it is about.</summary>
    public static string Embassy(GameWorld w, Embassy e, double days)
    {
        var left = $"{Math.Max(1, (int)Math.Ceiling(e.End - days - 1e-9))} дн.";
        if (e.Campaign) return March(w, e, left);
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

    private static string March(GameWorld w, Embassy e, string left) => $"Ваш похід на місто {e.Town} · {DiplomacyRules.Name(w, e.Faction)} · " + e.Phase switch
    {
        EmbassyPhase.Gathering => "військо збирається",
        EmbassyPhase.Going => $"у дорозі, буде там через {left}",
        EmbassyPhase.Staying => $"облога, штурм через {left}",
        EmbassyPhase.TurningBack => "повертає додому",
        _ => $"повертається, буде вдома через {left}",
    } + string.Concat(e.Allies.Select(a => $" · {DiplomacyRules.Name(w, a.Faction)}: воїнів {a.Men - a.Lost}"));

    /// <summary>How a storm would end, by the strength of the attackers and what is known of the defence.</summary>
    public static string Odds(double ours, Estimate theirs, double luck)
    {
        if (ours <= 0) return "—";
        return ours * (1 - luck) >= theirs.High ? "перемога майже певна" : ours * (1 + luck) < theirs.Low ? "поразка майже певна"
            : ours >= (theirs.Low + theirs.High) / 2 ? "шанси радше за вас" : "шанси радше проти вас";
    }

    public static string Refusal(AllyRefusal why) => why switch
    {
        AllyRefusal.GoodTerms => "не свариться з ними",
        AllyRefusal.OtherWar => "воює з іншими",
        AllyRefusal.NoWarriors => "не має вільних воїнів",
        AllyRefusal.Afraid => "боїться: замало сил",
        AllyRefusal.NoAlliance => "немає союзу",
        _ => "піде з вами",
    };

    /// <summary>The report of a battle for a town, line by line.</summary>
    public static string Report(GameWorld w, BattleReport r)
    {
        var lines = new List<string>
        {
            $"День {r.Day + 1}, {r.Town} ({DiplomacyRules.Name(w, r.Faction)}): " + (r.Fell ? "столицю взято, фракції більше немає" : r.Surrendered ? "місто здалося без бою" : r.Won ? "місто взято" : "штурм відбито"),
            $"  Сили: ваші {r.Ours:0}" + (r.Allied > 0 ? $" + союзників {r.Allied:0}" : "") + $" проти {r.Theirs:0}. Солдатів пішло: {r.Sent}.",
        };
        lines.Add("  Полягли: " + (r.Dead.Count == 0 ? "ніхто" : string.Join(", ", r.Dead)) + (r.Wounded.Count == 0 ? "." : $". Поранені: {string.Join(", ", r.Wounded)}."));
        foreach (var a in r.Allies) lines.Add($"  {DiplomacyRules.Name(w, a.Faction)}: воїнів {a.Men}, полягло {a.Lost}.");
        if (r.Loot.Count > 0) lines.Add("  Здобич: " + string.Join(", ", r.Loot.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}")) + ".");
        if (r.Spared) lines.Add("  Місто пощаджено.");
        if (r.Tribute) lines.Add("  Місто платить данину щосезону.");
        return string.Join("\n", lines);
    }

    /// <summary>Who is on the road, where to and for how long; how many warriors only as far as the player may know.</summary>
    public static string March(GameWorld w, Journey j, double days)
    {
        var left = $"{WorldMapSketch.DaysLeft(j, days)} дн.";
        var who = DiplomacyRules.Name(w, j.Faction);
        if (j.Request?.Kind == RequestKind.Song) return $"Кобзар іде до вас · {who} · {left}";
        if (j.Kind == PartyKind.Envoy) return $"Посланець до вас · {who} · {left}";
        if (j.Kind == PartyKind.Guest) return $"{w.Defs.Factions.FirstOrDefault(f => f.Id == j.Faction)?.Specialist?.Name ?? "Гість"} іде до вас на поміч · {who} · {left}";
        if (j.Kind == PartyKind.Caravan) return $"Торговий караван до вас · {who} · {left}";
        var known = w.Diplomacy.Get(j.Faction) is { } f && FactionLore.Report(w, f).Knowledge != Knowledge.Rumour;
        var men = Number(known ? new Estimate(j.Count, j.Count) : FactionLore.Rough(j.Count));
        return w.Diplomacy.Get(j.Faction) is null ? $"Месники · {who} · людей {j.Count} · {left}"
            : j.Kind == PartyKind.Band ? $"Загін по відкуп, якого ви не дали · {who} · воїнів {men} · {left}"
            : j.AgainstPlayer ? $"Військо проти вас · {who} · воїнів {men} · {left}"
            : $"Військо · {who} іде на «{DiplomacyRules.Name(w, j.Target!)}» · воїнів {men} · {left}";
    }
}
