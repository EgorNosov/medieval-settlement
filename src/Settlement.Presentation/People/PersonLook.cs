using Settlement.Core.Defs;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Noise;

namespace Settlement.Presentation.People;

/// <summary>
/// What one person looks like: body type, the parts worn (in drawing order), a colour per tint and
/// small size differences. A pure function of the world seed and the person's key, so it is the
/// same after loading a save and never touches the simulation's random numbers.
/// </summary>
public sealed record PersonLook(
    RaceLook Race, Appearance Appearance, int Build, IReadOnlyList<PartLook> Parts,
    IReadOnlyList<Rgb> Tints, double HeightScale, double WidthScale, double Phase,
    PropLook? Weapon = null, PropLook? Shield = null)
{
    public Rgb Tint(TintKey key) => Tints[(int)key];

    public PartLook? Worn(PersonSlot slot) => Parts.FirstOrDefault(p => p.Slot == slot);
}

public static class PersonLooks
{
    /// <summary>
    /// Whether a person wears winter clothes at this cold (0..1): a pure function of the seed, the
    /// person's key and the cold, so it changes only when the season does.
    /// </summary>
    public static bool WearsWinter(PeopleLook look, ulong seed, long key, double cold)
    {
        var w = look.Winter;
        if (w.Over is null || w.Chance <= 0) return false;
        if (LatticeHash.Unit(key, 0, seed ^ 0x3A11_C0A7_0000_77E1UL) >= w.Chance) return false;
        var threshold = w.ColdFrom + (w.ColdTo - w.ColdFrom) * LatticeHash.Unit(key, 1, seed ^ 0x3A11_C0A7_0000_77E1UL);
        return cold >= threshold;
    }

    /// <summary>The same person in winter clothes: the winter cloak (with its hood) over the clothes, in place of what was worn over them and on the head.</summary>
    public static PersonLook InWinter(PeopleLook look, PersonLook person)
    {
        if (look.Part(person.Race, look.Winter.Over) is not { } cloak) return person;
        var parts = person.Parts.Where(p => p.Slot is not (PersonSlot.Over or PersonSlot.Headwear or PersonSlot.Ornament)).ToList();
        var at = parts.FindIndex(p => p.Slot > PersonSlot.Over);
        parts.Insert(at < 0 ? parts.Count : at, cloak);
        return person with { Parts = parts };
    }

    /// <summary>How grey the hair of a person is at an age (whole years), 0..1.</summary>
    public static double Greyness(PeopleLook look, ulong seed, long key, int age)
    {
        var g = look.Grey;
        var start = g.From + ((double)g.To - g.From) * LatticeHash.Unit(key, 0, seed ^ 0x62E1_4A12_0000_0001UL);
        return Math.Clamp((age - start) / g.Years, 0, 1);
    }

    /// <summary>The same person at an age: hair and beard go grey, children are smaller.</summary>
    public static PersonLook AtAge(PeopleLook look, PersonLook person, ulong seed, long key, int age)
    {
        if (look.Growth.At(age) is < 1 and var size) person = person with { HeightScale = person.HeightScale * size, WidthScale = person.WidthScale * size };
        var grey = Greyness(look, seed, key, age);
        if (grey <= 0) return person;
        var tints = person.Tints.ToArray();
        tints[(int)TintKey.Hair] = tints[(int)TintKey.Hair].Lerp(look.Grey.Colour, grey);
        return person with { Tints = tints };
    }

    /// <summary>Keys of party members live apart from settler ids.</summary>
    public static long PartyMemberKey(int partyId, int member) => (1L << 40) + partyId * 4096L + member;

    /// <param name="key">Settler id, or <see cref="PartyMemberKey"/> for faction parties.</param>
    /// <param name="soldier">Gear over the clothes (helmet, tabard, weapon, shield), or null for a civilian.</param>
    /// <param name="faction">Colour of the faction's clothes and flags; null = the race's own palette.</param>
    public static PersonLook For(PeopleLook look, string raceId, Appearance appearance, ulong seed, long key,
        SoldierGear? soldier = null, Rgb? faction = null)
    {
        var race = look.Race(raceId);
        var salt = 0;
        double Roll() => LatticeHash.Unit(key, salt++, seed ^ 0x9E0E_A71A_5EED_0001UL);

        var tints = new Rgb[Enum.GetValues<TintKey>().Length];
        tints[(int)TintKey.None] = Rgb.White;
        foreach (var t in Enum.GetValues<TintKey>())
        {
            if (t is TintKey.None or TintKey.Faction) continue;
            var roll = Roll();
            if (race.Palettes.TryGetValue(t, out var palette))
            {
                var c = palette[Math.Min(palette.Count - 1, (int)(roll * palette.Count))];
                // A little spread inside each swatch, so two people with the same colour still differ.
                var shade = 0.94 + 0.12 * Roll();
                tints[(int)t] = (c * shade).Clamped();
            }
            else tints[(int)t] = t switch
            {
                TintKey.Leather => Rgb.Parse("#7b5537"),
                TintKey.Metal => Rgb.Parse("#a9b0b8"),
                TintKey.Cloth2 => tints[(int)TintKey.Cloth] * 0.8,
                _ => Rgb.White,
            };
        }
        tints[(int)TintKey.Faction] = faction ?? tints[(int)TintKey.Cloth];
        if (faction is { } fc)
        {
            // Faction clothes: its colour, toned per person so a troop is not a block of one colour.
            tints[(int)TintKey.Cloth] = (fc * (0.86 + 0.18 * Roll())).Clamped();
            tints[(int)TintKey.Cloth2] = fc.Lerp(Rgb.Parse("#e8dcc0"), 0.55);
        }

        var parts = new List<PartLook>();
        foreach (var slot in Enum.GetValues<PersonSlot>())
        {
            var roll = Roll();
            var pick = Roll();
            var gearId = soldier is null ? null : slot switch
            {
                PersonSlot.Headwear => soldier.Helmet,
                PersonSlot.Over => soldier.Over,
                _ => null,
            };
            if (look.Part(race, gearId) is { } gear) { parts.Add(gear); continue; }
            if (roll >= race.Chance(slot, appearance)) continue;
            var options = race.Parts.Where(p => p.Slot == slot && p.Weight > 0 && p.Appearances.Contains(appearance)).ToList();
            if (options.Count == 0) continue;
            var total = options.Sum(p => p.Weight);
            var at = pick * total;
            var chosen = options[^1];
            foreach (var p in options)
            {
                at -= p.Weight;
                if (at < 0) { chosen = p; break; }
            }
            parts.Add(chosen);
        }
        // A hat hides an ornament under it; a helmet or hood hides long hair's crown but not its length.
        if (parts.Any(p => p.Slot == PersonSlot.Headwear && p.Kind is "helmet" or "hood" or "kerchief"))
            parts.RemoveAll(p => p.Slot == PersonSlot.Ornament);

        var height = 1 + (Roll() * 2 - 1) * race.HeightJitter;
        var width = 1 + (Roll() * 2 - 1) * race.WidthJitter;
        return new PersonLook(race, appearance, PeopleAtlas.BuildIndex(race, appearance), parts, tints, height, width, Roll(),
            look.Prop(soldier?.Weapon), look.Prop(soldier?.Shield));
    }
}
