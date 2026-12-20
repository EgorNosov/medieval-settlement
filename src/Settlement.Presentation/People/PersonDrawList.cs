using Settlement.Core.Geometry;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Flora;

namespace Settlement.Presentation.People;

/// <summary>One layer to draw: an atlas rectangle, where its anchor goes (atlas pixels from the person's foot) and its colour.</summary>
public readonly record struct PersonLayer(AtlasRect Rect, Vec2 Offset, Rgb Tint);

/// <summary>
/// The layers of one person in one pose, in drawing order: body, clothes, head items (moved with
/// the head), tool or weapon, shield, load. The renderer draws them over each other at the
/// person's foot, scaled by <see cref="PersonLook.HeightScale"/> / <see cref="PersonLook.WidthScale"/>.
/// </summary>
public static class PersonDrawList
{
    public static int Build(PeopleAtlas atlas, PeopleLook look, PersonLook person, PersonAction action, int frame, Facing facing,
        Span<PersonLayer> into, bool simplified = false)
    {
        var n = 0;
        var b = person.Build;
        var a = action.Anim;
        void Add(AtlasRect r, Vec2 offset, Rgb tint, Span<PersonLayer> dst)
        {
            if (r.IsEmpty || n >= dst.Length) return;
            dst[n++] = new PersonLayer(r, offset, tint);
        }
        Add(atlas.Body(b, a, frame, facing), default, person.Tint(TintKey.Skin), into);
        var head = atlas.HeadShift(b, a, frame, facing);
        foreach (var p in person.Parts)
        {
            // Far away only the body and the main garment are worth drawing.
            if (simplified && p.Slot != PersonSlot.Body && p.Slot != PersonSlot.Over) continue;
            Add(atlas.Part(b, p, a, frame, facing), p.OnHead ? head : default, person.Tint(p.Tint), into);
        }
        if (simplified) return n;
        // The task's tool; otherwise a soldier's weapon in the poses that show it.
        var tool = action.Tool ?? (action.Cargo is null ? person.Weapon : null);
        var props = action.Cargo is null && action.Tool is null && person.Shield is { } s ? new[] { tool, s, null } : new[] { tool, null, action.Cargo };
        foreach (var prop in props)
        {
            if (prop is null) continue;
            Add(atlas.Prop(b, prop, false, a, frame, facing), default, Rgb.White, into);
            if (prop.Tint != TintKey.None) Add(atlas.Prop(b, prop, true, a, frame, facing), default, person.Tint(prop.Tint), into);
        }
        return n;
    }

    /// <summary>Enough room for every layer of a person.</summary>
    public const int MaxLayers = 16;
}
