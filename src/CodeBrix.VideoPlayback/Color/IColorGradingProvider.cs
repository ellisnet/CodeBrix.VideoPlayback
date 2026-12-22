using System.IO;

namespace CodeBrix.VideoPlayback.Color;

/// <summary>
/// Reads colour-grading files for playback. This library holds none: an application registers one with
/// <see cref="ColorGrading.Register" />.
/// </summary>
/// <remarks>
/// CodeBrix.VideoPlayback.Authoring supplies the usual one -
/// <c>CodeBrixVideoPlaybackAuthoring.RegisterColorGrading()</c>. An application that hands
/// <see cref="Effects.LutEffect" /> finished <see cref="Luts.Lut3D" /> tables needs no provider at all.
/// </remarks>
public interface IColorGradingProvider
{
    /// <summary>A short name for diagnostics.</summary>
    string Name { get; }

    /// <summary>Reads a ".cube" file.</summary>
    /// <param name="path">The file's path.</param>
    /// <returns>The grade it holds, named after the file's title, or after the file when it has none.</returns>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="InvalidDataException">The file is not a readable ".cube" table.</exception>
    IColorGrade ReadCubeFile(string path);

    /// <summary>Reads a ".cube" table from a stream, which is left open.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="fallbackName">What to call the grade when the table states no title, or null.</param>
    /// <returns>The grade it holds.</returns>
    /// <exception cref="InvalidDataException">The stream does not hold a readable ".cube" table.</exception>
    IColorGrade ReadCube(Stream stream, string fallbackName);
}
