using System;
using CodeBrix.VideoPlayback.Color.Luts;

namespace CodeBrix.VideoPlayback.Color;

/// <summary>
/// One colour grade read by an <see cref="IColorGradingProvider" /> - a table, a set of curves, or curves that
/// feed a table - able to apply itself to colours.
/// </summary>
/// <remarks>
/// <para>
/// A grade is applied when an effect chain is composed, never to a frame: the chain hands it the nodes of its
/// grid, and what is left at the end is one finished <see cref="Lut3D" />. A grade therefore need not be a table
/// itself, and nothing about it is rounded into one on the way.
/// </para>
/// <para>Implementations must be immutable and safe to share between threads.</para>
/// </remarks>
public interface IColorGrade
{
    /// <summary>A short name for diagnostics and for a user interface: the file's title, or its name.</summary>
    string Name { get; }

    /// <summary>Applies the grade to colours, in place.</summary>
    /// <param name="colors">Red, green and blue triplets, each channel nominally 0 to 1.</param>
    /// <param name="applyAtPercent">
    /// How much of the grade to mix in, above 0 and up to 100: each colour moves that share of the way from
    /// where it is to what the grade makes of it.
    /// </param>
    /// <param name="interpolation">How to read a table between its own nodes.</param>
    void Apply(Span<float> colors, double applyAtPercent, LutInterpolation interpolation);
}
