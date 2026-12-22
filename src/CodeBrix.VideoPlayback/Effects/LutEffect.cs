using System;
using System.Globalization;
using CodeBrix.VideoPlayback.Color;
using CodeBrix.VideoPlayback.Color.Luts;

namespace CodeBrix.VideoPlayback.Effects;

/// <summary>
/// An effect that applies a colour lookup table, at a chosen strength: a finished three-dimensional table, or a
/// grade read from a ".cube" file by the registered <see cref="IColorGradingProvider" />.
/// </summary>
/// <remarks>
/// This is the effect the chain was designed around, and for most applications it is the only one they will
/// ever need: a colour grade, a film emulation, a night-vision look, a false-colour scale and a simple
/// brightness curve are all lookup tables. Several of them in one chain compose into one table and cost one
/// texture sample, and each one carries its own <see cref="ApplyAtPercent" /> so a grade can be dialled back
/// without re-exporting it.
/// </remarks>
public sealed class LutEffect : IVideoFrameEffect
{
    /// <summary>Creates an effect applying a three-dimensional table in full.</summary>
    /// <param name="lut">The table.</param>
    /// <exception cref="ArgumentNullException"><paramref name="lut" /> is null.</exception>
    public LutEffect(Lut3D lut)
        : this(lut, "lookup table")
    {
    }

    /// <summary>Creates a named effect applying a three-dimensional table in full.</summary>
    /// <param name="lut">The table.</param>
    /// <param name="name">A short name for diagnostics and for a user interface listing the chain.</param>
    /// <exception cref="ArgumentNullException"><paramref name="lut" /> is null.</exception>
    public LutEffect(Lut3D lut, string name)
        : this(lut, name, 100d)
    {
    }

    /// <summary>Creates a named effect applying part of a three-dimensional table.</summary>
    /// <param name="lut">The table.</param>
    /// <param name="name">A short name for diagnostics and for a user interface listing the chain.</param>
    /// <param name="applyAtPercent">
    /// How much of it to apply, 0 to 100. Values outside are clamped; 0 leaves the picture alone.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="lut" /> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="applyAtPercent" /> is not a number.</exception>
    public LutEffect(Lut3D lut, string name, double applyAtPercent)
    {
        Lut3D = lut ?? throw new ArgumentNullException(nameof(lut));
        Name = string.IsNullOrWhiteSpace(name) ? "lookup table" : name;
        ApplyAtPercent = ClampPercent(applyAtPercent);
    }

    /// <summary>Creates an effect applying a grade read by an <see cref="IColorGradingProvider" />.</summary>
    /// <param name="grade">The grade.</param>
    /// <param name="applyAtPercent">
    /// How much of it to apply, 0 to 100. Values outside are clamped; 0 leaves the picture alone.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="grade" /> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="applyAtPercent" /> is not a number.</exception>
    public LutEffect(IColorGrade grade, double applyAtPercent = 100d)
    {
        Grade = grade ?? throw new ArgumentNullException(nameof(grade));
        Name = string.IsNullOrWhiteSpace(grade.Name) ? "colour grade" : grade.Name;
        ApplyAtPercent = ClampPercent(applyAtPercent);
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <summary>
    /// How much of this effect's table is applied, 0 to 100. 100 by default, which replaces the colour
    /// outright.
    /// </summary>
    /// <remarks>
    /// 50 lands half way between the colour as it reached this effect and what the table makes of it; 0
    /// leaves it alone entirely and costs nothing to compose. The blend happens once, when the chain is
    /// composed - never per pixel.
    /// </remarks>
    public double ApplyAtPercent { get; }

    /// <summary>The finished table this effect applies, or null when it applies a <see cref="Grade" />.</summary>
    public Lut3D Lut3D { get; }

    /// <summary>The provider's grade this effect applies, or null when it applies a finished table.</summary>
    public IColorGrade Grade { get; }

    /// <summary>
    /// Reads a ".cube" file with the registered <see cref="IColorGradingProvider" /> and makes an effect that
    /// applies it in full.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <returns>The effect, named after the file (or after its TITLE).</returns>
    /// <exception cref="ArgumentException"><paramref name="path" /> is null or blank.</exception>
    /// <exception cref="InvalidOperationException">No provider is registered - see <see cref="ColorGrading" />.</exception>
    /// <exception cref="System.IO.FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="System.IO.InvalidDataException">The file is not a readable ".cube" table.</exception>
    public static LutEffect FromCubeFile(string path) => FromCubeFile(path, 100d);

    /// <summary>
    /// Reads a ".cube" file with the registered <see cref="IColorGradingProvider" /> and makes an effect that
    /// applies part of it.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="applyAtPercent">How much of it to apply, 0 to 100. Values outside are clamped.</param>
    /// <returns>The effect, named after the file (or after its TITLE).</returns>
    /// <exception cref="ArgumentException"><paramref name="path" /> is null or blank.</exception>
    /// <exception cref="InvalidOperationException">No provider is registered - see <see cref="ColorGrading" />.</exception>
    /// <exception cref="System.IO.FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="System.IO.InvalidDataException">The file is not a readable ".cube" table.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="applyAtPercent" /> is not a number.</exception>
    public static LutEffect FromCubeFile(string path, double applyAtPercent)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A .cube file needs a path.", nameof(path));

        return new LutEffect(ColorGrading.Require(path).ReadCubeFile(path), applyAtPercent);
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="composer" /> is null.</exception>
    public void Compose(EffectComposer composer)
    {
        if (composer == null) throw new ArgumentNullException(nameof(composer));

        if (Lut3D != null)
        {
            composer.ApplyLut(Lut3D, ApplyAtPercent);
        }
        else
        {
            composer.ApplyGrade(Grade, ApplyAtPercent);
        }
    }

    /// <inheritdoc />
    public override string ToString()
    {
        string strength = ApplyAtPercent >= 100d
            ? string.Empty
            : " at " + ApplyAtPercent.ToString("0.###", CultureInfo.InvariantCulture) + "%";

        return Name + " (" + (Lut3D != null ? Lut3D.ToString() : Grade.ToString()) + ")" + strength;
    }

    private static double ClampPercent(double percent)
    {
        if (double.IsNaN(percent))
        {
            throw new ArgumentOutOfRangeException(
                "applyAtPercent",
                percent,
                "An effect's apply-at percentage is a number between 0 and 100.");
        }

        return Math.Clamp(percent, 0d, 100d);
    }
}
