using System;
using CodeBrix.Imaging.ViewTransforms.Luts;

namespace CodeBrix.VideoPlayback.Authoring.Tests.Luts;

/// <summary>The hand-built CodeBrix.Imaging tables the lookup-table tests bake, play and compare.</summary>
internal static class TestTables
{
    /// <summary>A per-channel power curve as a cube - smooth, and nothing like linear.</summary>
    /// <param name="size">The nodes a side.</param>
    /// <param name="exponent">The power each channel is raised to.</param>
    /// <returns>The table.</returns>
    internal static Lut3D Curve(int size, float exponent)
    {
        float[] values = new float[size * size * size * 3];
        float last = size - 1;
        int index = 0;

        for (int blue = 0; blue < size; blue++)
        {
            for (int green = 0; green < size; green++)
            {
                for (int red = 0; red < size; red++)
                {
                    values[index++] = MathF.Pow(red / last, exponent);
                    values[index++] = MathF.Pow(green / last, exponent);
                    values[index++] = MathF.Pow(blue / last, exponent);
                }
            }
        }

        return new Lut3D(size, values);
    }

    /// <summary>A cube whose channels depend on each other, so no curve set could be it.</summary>
    /// <param name="size">The nodes a side.</param>
    /// <returns>The table.</returns>
    internal static Lut3D Twist(int size)
    {
        float[] values = new float[size * size * size * 3];
        float last = size - 1;
        int index = 0;

        for (int blue = 0; blue < size; blue++)
        {
            for (int green = 0; green < size; green++)
            {
                for (int red = 0; red < size; red++)
                {
                    float r = red / last;
                    float g = green / last;
                    float b = blue / last;
                    float luma = (0.2126f * r) + (0.7152f * g) + (0.0722f * b);
                    float shift = (luma - 0.5f) * 0.6f;

                    values[index++] = Clamp(r + shift);
                    values[index++] = Clamp(g + (shift * 0.2f));
                    values[index++] = Clamp(b - shift);
                }
            }
        }

        return new Lut3D(size, values);
    }

    /// <summary>A per-channel power curve as a curve set.</summary>
    /// <param name="size">The points in each curve.</param>
    /// <param name="exponent">The power each channel is raised to.</param>
    /// <returns>The curves.</returns>
    internal static Lut1D Gamma(int size, float exponent)
    {
        float[] curve = new float[size];
        for (int point = 0; point < size; point++)
        {
            curve[point] = MathF.Pow(point / (float)(size - 1), exponent);
        }

        return new Lut1D(curve);
    }

    private static float Clamp(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);
}
