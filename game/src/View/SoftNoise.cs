using Godot;

namespace Settlement.Game.View;

/// <summary>The one seamless noise texture the water, the puddles on the ground and those on the roads read.</summary>
public static class SoftNoise
{
    public static readonly NoiseTexture2D Texture = new()
    {
        Width = 256,
        Height = 256,
        Seamless = true,
        GenerateMipmaps = true,
        Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Frequency = 0.03f, Seed = 1805 },
    };
}
