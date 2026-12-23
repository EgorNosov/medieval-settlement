using Settlement.Presentation.Colour;
using Settlement.Presentation.Noise;

namespace Settlement.Presentation.Interface;

/// <summary>A picture stretched to any size: its margins keep their size, its middle repeats.</summary>
public sealed record NinePatch(IconImage Image, int Margin);

public enum ButtonLook { Normal, Hover, Pressed, Disabled }

/// <summary>
/// Paints the parchment and the wood of the interface (stage R12b) from the colours of
/// interface.json. The middles tile without a seam. Pure functions.
/// </summary>
public static class PanelArt
{
    private const int Frame = 5;
    private const int Period = 256;

    /// <summary>A sheet of parchment in a wooden frame.</summary>
    public static NinePatch Panel(InterfaceColours c)
    {
        const int margin = Frame + 5;
        return new NinePatch(Paint(Period + 2 * margin, Period + 2 * margin, (x, y, w, h) =>
        {
            var edge = Math.Min(Math.Min(x, y), Math.Min(w - 1 - x, h - 1 - y));
            if (edge >= Frame)
            {
                var paper = Paper(c, x - margin, y - margin);
                // The sheet darkens towards the frame that holds it.
                return (paper.Lerp(c.PaperStain * 0.8, Math.Max(0, (margin - edge) / 5.0 - 0.1) * 0.55), 1);
            }
            var upright = Math.Min(x, w - 1 - x) < Math.Min(y, h - 1 - y);
            var (along, across) = upright ? (y - margin, x) : (x - margin, y);
            var wood = Wood(c.Wood, along, across);
            var light = edge switch { 0 => 0.42, 1 => 1.28, Frame - 1 => 0.62, _ => 1 };
            // Rounded corners of the frame.
            var corner = Math.Min(x, w - 1 - x) + Math.Min(y, h - 1 - y);
            return ((wood * light).Clamped(), corner < 2 ? 0 : 1);
        }), margin);
    }

    /// <summary>A bare sheet without a frame (hints under the mouse).</summary>
    public static NinePatch Sheet(InterfaceColours c)
    {
        const int margin = 6;
        return new NinePatch(Paint(Period + 2 * margin, Period + 2 * margin, (x, y, w, h) =>
        {
            var edge = Math.Min(Math.Min(x, y), Math.Min(w - 1 - x, h - 1 - y));
            return edge == 0 ? (c.Wood * 0.6, 1) : (Paper(c, x - margin, y - margin).Lerp(c.PaperStain, edge < 3 ? 0.5 : 0), 1);
        }), margin);
    }

    /// <summary>A wooden plank to press.</summary>
    public static NinePatch Button(InterfaceColours c, ButtonLook look)
    {
        const int margin = 5;
        var tone = look switch { ButtonLook.Hover => 1.22, ButtonLook.Pressed => 0.72, _ => 1.0 };
        return new NinePatch(Paint(Period + 2 * margin, 32, (x, y, w, h) =>
        {
            var edge = Math.Min(Math.Min(x, y), Math.Min(w - 1 - x, h - 1 - y));
            var corner = Math.Min(x, w - 1 - x) + Math.Min(y, h - 1 - y);
            var alpha = corner < 2 ? 0 : look == ButtonLook.Disabled ? 0.45 : 1;
            var wood = Wood(c.Wood * tone, x - margin, y);
            if (edge == 0) return (look == ButtonLook.Pressed ? c.Accent * 0.85 : c.Wood * 0.42, alpha);
            // Light falls from above; a pressed plank is sunk, so its upper edge lies in shadow.
            var upper = look == ButtonLook.Pressed ? 0.7 : 1.3;
            var light = y == 1 ? upper : y == h - 2 ? 2 - upper : 1.04 - 0.1 * y / h;
            return ((wood * light).Clamped(), alpha);
        }), margin);
    }

    private static Rgb Paper(InterfaceColours c, int x, int y)
    {
        var blotch = Tiling(x, y, 32, 32, 11) * 0.6 + Tiling(x, y, 16, 16, 12) * 0.4;
        var fibre = LatticeHash.Unit(Mod(x, Period), Mod(y, Period), 13) - 0.5;
        return (c.Paper.Lerp(c.PaperStain, Math.Max(0, blotch - 0.45) * 0.55) * (1 + fibre * 0.035)).Clamped();
    }

    /// <summary>Wood with its grain along the plank.</summary>
    private static Rgb Wood(Rgb colour, int along, int across) =>
        (colour * (0.86 + 0.2 * Tiling(along, across, 32, 2, 21) + 0.1 * Tiling(along, across, 8, 1, 22))).Clamped();

    /// <summary>Smooth noise 0..1 with cells of the given size, repeating every <see cref="Period"/> pixels.</summary>
    private static double Tiling(int x, int y, int cellX, int cellY, ulong seed)
    {
        var (fx, fy) = ((double)Mod(x, Period) / cellX, (double)Mod(y, Period) / cellY);
        var (ix, iy) = ((int)fx, (int)fy);
        double At(int i, int j) => LatticeHash.Unit(i % (Period / cellX), j % (Period / cellY), seed);
        var (tx, ty) = (Smooth(fx - ix), Smooth(fy - iy));
        var top = At(ix, iy) + (At(ix + 1, iy) - At(ix, iy)) * tx;
        var bottom = At(ix, iy + 1) + (At(ix + 1, iy + 1) - At(ix, iy + 1)) * tx;
        return top + (bottom - top) * ty;

        static double Smooth(double t) => t * t * (3 - 2 * t);
    }

    private static int Mod(int v, int n) => (v % n + n) % n;

    private static IconImage Paint(int width, int height, Func<int, int, int, int, (Rgb Colour, double Alpha)> at)
    {
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var (c, a) = at(x, y, width, height);
                var i = (y * width + x) * 4;
                rgba[i] = Byte(c.R);
                rgba[i + 1] = Byte(c.G);
                rgba[i + 2] = Byte(c.B);
                rgba[i + 3] = Byte(a);
            }
        return new IconImage(width, height, rgba);

        static byte Byte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
    }
}
