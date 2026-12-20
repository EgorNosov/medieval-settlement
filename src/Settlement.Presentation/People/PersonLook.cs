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
