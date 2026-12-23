using System;
using Godot;

namespace Settlement.Game.View;

/// <summary>
/// What is drawn over the world but is not lit by it (stage R8): selection rings, bars, names,
/// warnings, placement ghosts, and things that give light themselves (flames). A child item with an
/// unshaded material, so the scene light (Atmosphere's CanvasModulate) leaves it as drawn, while it
/// still sorts with the object it belongs to. Its owner draws into it and asks it to redraw.
/// </summary>
public partial class Marks : Node2D
{
    /// <summary>The one material of everything the scene light must not darken.</summary>
    public static readonly CanvasItemMaterial Unlit = new() { LightMode = CanvasItemMaterial.LightModeEnum.Unshaded };

    private readonly Action<Marks>? _draw;

    public Marks() { }

    public Marks(Action<Marks> draw)
    {
        _draw = draw;
        Material = Unlit;
        Name = "Marks";
        VisibilityLayer = Layer;
    }

    /// <summary>Rendering layer of the marks: the viewport leaves it out while the interface is hidden (stage R12e).</summary>
    public const uint Layer = 2;

    public static void Show(Viewport viewport, bool shown) =>
        viewport.CanvasCullMask = shown ? viewport.CanvasCullMask | Layer : viewport.CanvasCullMask & ~Layer;

    public override void _Draw() => _draw?.Invoke(this);

    /// <summary>Makes a whole item unlit (an overlay that is nothing but marks).</summary>
    public static T Unshaded<T>(T item) where T : CanvasItem
    {
        item.Material = Unlit;
        return item;
    }
}
