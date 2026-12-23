using System.Collections.Generic;
using Godot;
using Settlement.Core.Defs;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Interface;

namespace Settlement.Game.UI;

/// <summary>
/// The look of the interface as Godot resources (stage R12b): the theme of parchment and wood and
/// the icons, all painted by Settlement.Presentation.Interface from data/visuals. Icons are made
/// at twice their size on the screen, so they stay sharp at a larger interface scale.
/// </summary>
public sealed class UiArt
{
    private const int Oversample = 2;

    private readonly VisualCatalog _visuals;
    private readonly Dictionary<string, Texture2D> _icons = new();

    public UiArt(VisualCatalog visuals)
    {
        _visuals = visuals;
        Theme = MakeTheme(visuals.Interface.Colours);
    }

    public Theme Theme { get; }
    public InterfaceLook Look => _visuals.Interface;
    public Color Ink => ToColor(Look.Colours.Ink);
    public Color Faint => ToColor(Look.Colours.Faint);
    public Color Good => ToColor(Look.Colours.Good);
    public Color Wood => ToColor(Look.Colours.Wood);
    public Color Bad => ToColor(Look.Colours.Bad);
    public Color Accent => ToColor(Look.Colours.Accent);
    public Color Scarce => ToColor(Look.Colours.Scarce);

    public Texture2D Resource(ResourceDef def)
    {
        if (!_icons.TryGetValue("r:" + def.Id, out var icon))
            _icons["r:" + def.Id] = icon = ToTexture(IconArt.Resource(def, _visuals, Look.ResourceIcon * Oversample));
        return icon;
    }

    public Texture2D Building(BuildingDef def)
    {
        if (!_icons.TryGetValue("b:" + def.Id, out var icon))
            _icons["b:" + def.Id] = icon = ToTexture(IconArt.Building(def, _visuals, Look.BuildingIcon * Oversample));
        return icon;
    }

    /// <summary>A picture of the given size that lets the mouse through to its parent.</summary>
    public static TextureRect Picture(Texture2D? texture, float size) => new()
    {
        Texture = texture, CustomMinimumSize = new Vector2(size, size), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
        MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
    };

    public static Color ToColor(Rgb c) => new((float)c.R, (float)c.G, (float)c.B);

    private static ImageTexture ToTexture(IconImage icon, bool mipmaps = true)
    {
        var image = Image.CreateFromData(icon.Width, icon.Height, false, Image.Format.Rgba8, icon.Rgba);
        if (mipmaps) image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    private static StyleBoxTexture Box(NinePatch patch, float sides, float ends)
    {
        var box = new StyleBoxTexture
        {
            Texture = ToTexture(patch.Image, mipmaps: false),
            AxisStretchHorizontal = StyleBoxTexture.AxisStretchMode.Tile, AxisStretchVertical = StyleBoxTexture.AxisStretchMode.Tile,
        };
        box.SetTextureMarginAll(patch.Margin);
        box.ContentMarginLeft = box.ContentMarginRight = sides;
        box.ContentMarginTop = box.ContentMarginBottom = ends;
        return box;
    }

    private static Theme MakeTheme(InterfaceColours c)
    {
        var theme = new Theme();
        var (ink, faint, woodText) = (ToColor(c.Ink), ToColor(c.Faint), ToColor(c.WoodText));

        theme.SetStylebox("panel", "PanelContainer", Box(PanelArt.Panel(c), 12, 9));
        theme.SetStylebox("panel", "TooltipPanel", Box(PanelArt.Sheet(c), 9, 6));
        theme.SetColor("font_color", "TooltipLabel", ink);
        theme.SetColor("font_shadow_color", "TooltipLabel", Colors.Transparent);
        theme.SetFontSize("font_size", "TooltipLabel", 14);
        theme.SetColor("font_color", "Label", ink);

        foreach (var (state, look) in new[] { ("normal", ButtonLook.Normal), ("hover", ButtonLook.Hover), ("pressed", ButtonLook.Pressed), ("hover_pressed", ButtonLook.Pressed), ("disabled", ButtonLook.Disabled) })
            theme.SetStylebox(state, "Button", Box(PanelArt.Button(c, look), 8, 3));
        theme.SetStylebox("focus", "Button", new StyleBoxEmpty());
        foreach (var state in new[] { "font_color", "font_hover_color", "font_focus_color" }) theme.SetColor(state, "Button", woodText);
        theme.SetColor("font_pressed_color", "Button", ToColor(c.Accent).Lightened(0.25f));
        theme.SetColor("font_hover_pressed_color", "Button", ToColor(c.Accent).Lightened(0.35f));
        theme.SetColor("font_disabled_color", "Button", new Color(ink, 0.55f));
        theme.SetColor("icon_disabled_color", "Button", new Color(1, 1, 1, 0.35f));
        theme.SetFontSize("font_size", "Button", 15);

        // Header of a folding section: words on a faint strip, not a plank.
        theme.AddType("SectionHeader");
        theme.SetTypeVariation("SectionHeader", "Button");
        foreach (var (state, alpha) in new[] { ("normal", 0.16f), ("hover", 0.32f), ("pressed", 0.4f), ("hover_pressed", 0.4f) })
        {
            var strip = new StyleBoxFlat { BgColor = new Color(faint, alpha) };
            strip.ContentMarginLeft = strip.ContentMarginRight = 6;
            strip.ContentMarginTop = strip.ContentMarginBottom = 1;
            theme.SetStylebox(state, "SectionHeader", strip);
        }
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            theme.SetColor(state, "SectionHeader", ink);

        // A line of the message feed: a slip of paper.
        theme.AddType("FeedLine");
        theme.SetTypeVariation("FeedLine", "Button");
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" }) theme.SetStylebox(state, "FeedLine", Box(PanelArt.Sheet(c), 9, 4));
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            theme.SetColor(state, "FeedLine", ink);

        // The number of a resource in the top bar: no plank, a light strip under the mouse.
        theme.AddType("Chip");
        theme.SetTypeVariation("Chip", "Button");
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" })
        {
            var chip = new StyleBoxFlat { BgColor = new Color(faint, state == "normal" ? 0 : 0.3f) };
            chip.SetCornerRadiusAll(4);
            chip.ContentMarginLeft = chip.ContentMarginRight = 1;
            theme.SetStylebox(state, "Chip", chip);
        }
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            theme.SetColor(state, "Chip", ink);
        theme.SetConstant("h_separation", "Chip", 2);
        theme.SetFontSize("font_size", "Chip", 16);

        foreach (var (name, alpha) in new[] { ("grabber", 0.7f), ("grabber_highlight", 0.9f), ("grabber_pressed", 1f) })
            theme.SetStylebox(name, "VScrollBar", new StyleBoxFlat { BgColor = new Color(ToColor(c.Wood), alpha) });
        var track = new StyleBoxFlat { BgColor = new Color(faint, 0.2f) };
        track.ContentMarginLeft = track.ContentMarginRight = 4;
        theme.SetStylebox("scroll", "VScrollBar", track);

        foreach (var (type, vertical) in new[] { ("HSeparator", false), ("VSeparator", true) })
            theme.SetStylebox("separator", type, new StyleBoxLine { Color = new Color(faint, 0.6f), Thickness = 1, Vertical = vertical });

        var field = new StyleBoxFlat { BgColor = ToColor(c.Paper).Lightened(0.35f), BorderColor = ToColor(c.Wood) };
        field.SetBorderWidthAll(1);
        field.SetContentMarginAll(5);
        theme.SetStylebox("normal", "LineEdit", field);
        theme.SetStylebox("focus", "LineEdit", new StyleBoxEmpty());
        theme.SetColor("font_color", "LineEdit", ink);
        theme.SetColor("font_placeholder_color", "LineEdit", faint);
        theme.SetColor("caret_color", "LineEdit", ink);
        return theme;
    }
}
