using System.Text;

namespace Settlement.Game.UI;

public enum BarTone { Good, Middling, Bad, Plain }

/// <summary>A value from 0 to 1 shown as a bar with its words beside it.</summary>
public sealed record InfoBar(string Label, double Share, string Value, BarTone Tone)
{
    /// <summary>Something that should be full: red when low.</summary>
    public static InfoBar Level(string label, double share, string? value = null) =>
        new(label, share, value ?? $"{share * 100:0}%", share < 0.25 ? BarTone.Bad : share < 0.5 ? BarTone.Middling : BarTone.Good);

    /// <summary>Something that should be empty: red when high.</summary>
    public static InfoBar Harm(string label, double share) =>
        new(label, share, $"{share * 100:0}%", share >= 0.75 ? BarTone.Bad : share >= 0.5 ? BarTone.Middling : BarTone.Good);

    /// <summary>Work under way or room taken: neither good nor bad.</summary>
    public static InfoBar Progress(string label, double share, string? value = null) => new(label, share, value ?? $"{share * 100:0}%", BarTone.Plain);
}

/// <summary>A part of a panel that folds. <paramref name="Key"/> remembers whether the player folded it.</summary>
public sealed record InfoSection(string Key, string Title, string Text, IReadOnlyList<InfoBar> Bars, bool Folded = false);

/// <summary>What a panel says about something: the main things first, the rest in sections.</summary>
public sealed record PanelInfo(string Title, string Head, IReadOnlyList<InfoBar> Bars, IReadOnlyList<InfoSection> Sections)
{
    /// <summary>All words, folded or not (for the automated test).</summary>
    public string AllText
    {
        get
        {
            var text = new StringBuilder(Head).AppendLine();
            foreach (var b in Bars) text.AppendLine($"{b.Label}: {b.Value}");
            foreach (var s in Sections)
            {
                text.AppendLine($"{s.Title}:");
                foreach (var b in s.Bars) text.AppendLine($"  {b.Label}: {b.Value}");
                if (s.Text.Length > 0) text.AppendLine(s.Text);
            }
            return text.Tidy();
        }
    }
}
