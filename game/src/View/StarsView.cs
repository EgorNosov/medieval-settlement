using Godot;

namespace Settlement.Game.View;

/// <summary>
/// Stars (stage R8): a few hundred small quads at fixed places on the screen (the sky is infinitely
/// far, so they do not move with the camera), one triangle array, twinkling in stars.gdshader. Placed from a
/// fixed hash, so the sky is the same every night. On a canvas layer behind the world.
/// </summary>
public partial class StarsView : Node2D
{
    private const int Count = 420;
    private Vector2 _size;
    private readonly QuadBatch _batch = new();

    public StarsView()
    {
        Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/stars.gdshader") };
    }

    public override void _Process(double delta)
    {
        var size = GetViewportRect().Size;
        if (size == _size) return;
        _size = size;
        QueueRedraw();
    }

    private static float Hash(uint i, uint salt)
    {
        var x = i * 0x9E3779B1u ^ salt * 0x85EBCA77u;
        x ^= x >> 15;
        x *= 0x2C1B3C6Du;
        x ^= x >> 12;
        return (x & 0xFFFFFF) / (float)0x1000000;
    }

    public override void _Draw()
    {
        _batch.Clear();
        for (var i = 0u; i < Count; i++)
        {
            var at = new Vector2(Hash(i, 1) * _size.X, Hash(i, 2) * _size.Y);
            var bright = Hash(i, 3);
            var r = 1.2f + 2.2f * bright * bright;
            _batch.Add(at + new Vector2(-r, -r), at + new Vector2(r, -r), at + new Vector2(r, r), at + new Vector2(-r, r),
                new Color(0.35f + 0.65f * bright, 0, 0, Hash(i, 4)), new(-1, -1), new(1, -1), new(1, 1), new(-1, 1));
        }
        _batch.Draw(this);
    }
}
