using Settlement.Core.Defs;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Interface;

namespace Settlement.Pictures;

/// <summary>The icon of the game and the pictures of its installer: a village on a hill at sunset, framed in wood.</summary>
public sealed class InstallerArt(DefDatabase defs, VisualCatalog visuals)
{
    private static readonly Rgb SkyTop = Rgb.Parse("#5b7fa3"), SkyLow = Rgb.Parse("#f2c98a"), Sun = Rgb.Parse("#fff0c4");
    private static readonly Rgb[] Hills = [Rgb.Parse("#7f9a78"), Rgb.Parse("#6b8a4e"), Rgb.Parse("#55762f")];
    private readonly InterfaceColours _colours = visuals.Interface.Colours;

    /// <summary>A house on a green shield of its own; the smallest sizes leave out the frame.</summary>
    public IconImage Icon(int size)
    {
        var c = new Canvas(size, size);
        var round = size * 0.18;
        var frame = size >= 32 ? size * 0.055 : 0;
        c.Fill((x, y) =>
        {
            var edge = Canvas.RoundedBox(x, y, size, size, round);
            var wood = Rgb.Parse("#4a3220");
            var ground = Rgb.Parse("#8fb257").Lerp(Rgb.Parse("#45682f"), y / size);
            return (edge > -frame ? wood : ground, Math.Clamp(0.5 - edge, 0, 1));
        });
        c.Draw(Building("house", (int)(size * 0.86)), (int)(size * 0.07), (int)(size * 0.05));
        return c.Image();
    }

    /// <summary>The tall picture of the first and the last page.</summary>
    public IconImage Side(int width, int height)
    {
        var c = new Canvas(width, height);
        Land(c, width * 0.68, height * 0.3, width * 0.12, height * 0.46, height * 0.1);
        Put(c, "watchtower", width * 0.2, height * 0.545, 74);
        Put(c, "mill", width * 0.62, height * 0.6, 112);
        Put(c, "house", width * 0.3, height * 0.745, 78);
        Put(c, "tavern", width * 0.67, height * 0.87, 84);
        Put(c, "well", width * 0.27, height * 0.88, 40);
        Frame(c, 6);
        return c.Image();
    }

    /// <summary>The small picture above the other pages: parchment, so that it runs into the header.</summary>
    public IconImage Header(int width, int height)
    {
        var c = new Canvas(width, height);
        var paper = _colours.Paper;
        c.Fill((_, _) => (paper, 1));
        Put(c, "woodshed", width * 0.2, height * 0.93, 38);
        Put(c, "mill", width * 0.5, height * 0.95, 54);
        Put(c, "house", width * 0.81, height * 0.95, 46);
        return c.Image();
    }

    private void Land(Canvas c, double sunX, double sunY, double sun, double horizon, double step)
    {
        c.Fill((x, y) =>
        {
            var sky = SkyTop.Lerp(SkyLow, Math.Pow(Math.Clamp(y / horizon, 0, 1), 1.4));
            var from = Math.Sqrt((x - sunX) * (x - sunX) + (y - sunY) * (y - sunY));
            sky = sky.Lerp(Sun, Math.Clamp(sun - from + 0.5, 0, 1) + 0.45 * Math.Exp(-from / (sun * 2)));
            for (var i = 0; i < Hills.Length; i++)
            {
                var top = horizon + step * i * 1.1 + step * 0.22 * Math.Sin(x / (c.Width * (0.2 - 0.03 * i)) + i * 2.1);
                sky = sky.Lerp(Hills[i] * (1 - 0.18 * Math.Clamp((y - top) / (c.Height - horizon), 0, 1)), Math.Clamp(y - top + 0.5, 0, 1));
            }
            return (sky.Clamped(), 1);
        });
    }

    private void Frame(Canvas c, int width)
    {
        var wood = _colours.Wood;
        for (var y = 0; y < c.Height; y++)
            for (var x = 0; x < c.Width; x++)
            {
                var d = Math.Min(Math.Min(x, y), Math.Min(c.Width - 1 - x, c.Height - 1 - y));
                if (d >= width) continue;
                var light = d == 0 || d == width - 1 ? 0.5 : d == 1 ? 1.25 : 1 - 0.06 * ((x + y) % 5 == 0 ? 1 : 0);
                c.Blend(x, y, (wood * light).Clamped(), 1);
            }
    }

    private IconImage Building(string id, int size) => IconArt.Building(defs.Building(id), visuals, size);

    /// <summary>Stands with the middle of its foot there, on a soft shadow.</summary>
    private void Put(Canvas c, string id, double x, double y, int size)
    {
        var picture = Building(id, size);
        int bottom = 0, left = size, right = 0;
        for (var py = 0; py < size; py++)
            for (var px = 0; px < size; px++)
                if (picture.At(px, py).A > 128) (bottom, left, right) = (py, Math.Min(left, px), Math.Max(right, px));
        var half = (right - left) * 0.52;
        for (var py = (int)(y - half); py < y + half; py++)
            for (var px = (int)(x - half); px < x + half; px++)
            {
                var d = Math.Sqrt(Math.Pow((px - x) / half, 2) + Math.Pow((py - y + half * 0.4) / (half * 0.45), 2));
                c.Blend(px, py, Rgb.Black, 0.3 * Math.Clamp((1 - d) * 3, 0, 1));
            }
        c.Draw(picture, (int)Math.Round(x - (left + right) / 2.0), (int)Math.Round(y - bottom));
    }
}

/// <summary>A picture being painted; what lies outside is left out.</summary>
public sealed class Canvas(int width, int height)
{
    private readonly (Rgb Colour, double Alpha)[] _pixels = new (Rgb, double)[width * height];
    public int Width => width;
    public int Height => height;

    /// <summary>How far a point is outside a box with round corners; negative inside.</summary>
    public static double RoundedBox(double x, double y, double w, double h, double round)
    {
        var dx = Math.Abs(x - w / 2) - w / 2 + round;
        var dy = Math.Abs(y - h / 2) - h / 2 + round;
        return Math.Sqrt(Math.Pow(Math.Max(dx, 0), 2) + Math.Pow(Math.Max(dy, 0), 2)) + Math.Min(Math.Max(dx, dy), 0) - round;
    }

    public void Fill(Func<double, double, (Rgb, double)> colour)
    {
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++) _pixels[y * width + x] = colour(x + 0.5, y + 0.5);
    }

    public void Blend(int x, int y, Rgb colour, double alpha)
    {
        if (x < 0 || y < 0 || x >= width || y >= height || alpha <= 0) return;
        ref var p = ref _pixels[y * width + x];
        var total = alpha + p.Alpha * (1 - alpha);
        p = ((colour * alpha + p.Colour * (p.Alpha * (1 - alpha))) * (1 / total), total);
    }

    public void Draw(IconImage picture, int left, int top)
    {
        for (var y = 0; y < picture.Height; y++)
            for (var x = 0; x < picture.Width; x++)
            {
                var (r, g, b, a) = picture.At(x, y);
                Blend(left + x, top + y, new Rgb(r / 255.0, g / 255.0, b / 255.0), a / 255.0);
            }
    }

    public IconImage Image()
    {
        var bytes = new byte[width * height * 4];
        for (var i = 0; i < _pixels.Length; i++)
        {
            var (c, a) = _pixels[i];
            c = c.Clamped();
            (bytes[i * 4], bytes[i * 4 + 1], bytes[i * 4 + 2], bytes[i * 4 + 3]) =
                ((byte)Math.Round(c.R * 255), (byte)Math.Round(c.G * 255), (byte)Math.Round(c.B * 255), (byte)Math.Round(a * 255));
        }
        return new IconImage(width, height, bytes);
    }
}
