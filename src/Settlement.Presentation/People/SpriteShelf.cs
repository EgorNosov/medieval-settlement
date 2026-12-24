namespace Settlement.Presentation.People;

/// <summary>Packs painted sprites on shelves of one texture, tallest first; ties keep their order (deterministic).</summary>
internal static class SpriteShelf
{
    public const int Padding = 2;

    /// <returns>Rows in use, the texture's height (a power of two), its pixels, and where each sprite went.</returns>
    public static (int Used, int Height, byte[] Rgba, (int X, int Y)[] Places) Pack(IReadOnlyList<PaintedSprite> sprites, int width)
    {
        var order = Enumerable.Range(0, sprites.Count).OrderByDescending(i => sprites[i].Height).ThenBy(i => i).ToList();
        var places = new (int X, int Y)[sprites.Count];
        int cx = Padding, cy = Padding, shelf = 0;
        foreach (var i in order)
        {
            if (cx + sprites[i].Width + Padding > width)
            {
                cx = Padding;
                cy += shelf + Padding;
                shelf = 0;
            }
            places[i] = (cx, cy);
            cx += sprites[i].Width + Padding;
            shelf = Math.Max(shelf, sprites[i].Height);
        }
        var used = cy + shelf + Padding;
        var height = 1;
        while (height < used) height *= 2;
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < sprites.Count; i++)
        {
            var sp = sprites[i];
            for (var y = 0; y < sp.Height; y++)
                Array.Copy(sp.Rgba, y * sp.Width * 4, rgba, ((places[i].Y + y) * width + places[i].X) * 4, sp.Width * 4);
        }
        return (used, height, rgba, places);
    }
}
