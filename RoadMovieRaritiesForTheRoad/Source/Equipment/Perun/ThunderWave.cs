using UnityEngine;
using Verse;

namespace RimTankSprites;

[StaticConstructorOnStartup]
internal static class ThunderWave
{
    internal const int Duration = 36;
    private enum Shape { Ring, Dome, Column }
    internal static readonly Material Ring = Create(Shape.Ring);
    internal static readonly Material Dome = Create(Shape.Dome);
    internal static readonly Material Column = Create(Shape.Column);

    internal static float Radius(int age)
    {
        float t = Mathf.Clamp01(age / 22f);
        return StormImpact.Radius * t * (2f - t);
    }

    // Bake the gradients once. Animation only transforms the planes.
    private static Material Create(Shape shape)
    {
        const int size = 512;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = "PerunThunder" + shape,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear
        };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (2f * x + 1) / size - 1f;
                float v = (2f * y + 1) / size - 1f;
                if (shape == Shape.Column)
                {
                    float ends = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - Mathf.Abs(v)) * 24f));
                    float core = Band(u, .047f);
                    var beam = Color.Lerp(new Color(.31f, .74f, 1f), new Color(.96f, 1f, 1f), core);
                    beam.a = ends * Mathf.Clamp01(core + .63f * Band(u, .19f) + .25f * Band(u, .45f))
                        * Mathf.Clamp01((1f - Mathf.Abs(u)) * 4f);
                    pixels[y * size + x] = beam;
                    continue;
                }
                float r = Mathf.Sqrt(u * u + v * v);
                if (r >= 1f) continue;
                float edge = Mathf.Clamp01((1f - r) * 180f);
                Color color;
                if (shape == Shape.Dome)
                {
                    float rim = Mathf.Pow(r, 18f);
                    float highlight = Mathf.Pow(r, 155f);
                    color = Color.Lerp(new Color(.15f, .62f, 1f), new Color(.77f, .95f, 1f), highlight);
                    color.a = (.09f + rim * .21f + highlight * .61f) * (.68f + .32f * v);
                }
                else
                {
                    float a = Mathf.Atan2(v, u);
                    float noise = .43f * Mathf.Sin(17f * a + 4f * r) + .27f * Mathf.Sin(47f * a - 8f * r)
                        + .18f * Mathf.Sin(97f * a + 11f * r) + .12f * Mathf.Sin(189f * a);
                    float fire = Band(r - .84f - .06f * noise, .067f + .04f * noise);
                    float crest = Band(r - .89f - .026f * noise, .021f);
                    float inner = Band(r - .35f, .016f);
                    float glint = Band(r - .982f, .006f);
                    float glow = Band(r - .83f, .18f) + Band(r - .35f, .076f);
                    color = Color.Lerp(new Color(.23f, .69f, 1f), new Color(.91f, .99f, 1f),
                        .58f * fire + crest + inner + .6f * glint);
                    color.a = Mathf.Clamp01(.29f * glow + .68f * fire + crest + inner + .76f * glint);
                }
                color.a *= edge;
                pixels[y * size + x] = color;
            }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return MaterialPool.MatFrom(new MaterialRequest(texture, ShaderDatabase.TransparentPostLight, Color.white));
    }

    private static float Band(float distance, float width)
    {
        float t = distance / width;
        return 1f / (1f + t * t);
    }
}
