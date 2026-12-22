using System;
using System.IO;
using CodeBrix.Imaging.ViewTransforms.Luts;
using CodeBrix.VideoPlayback.Color;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>The playback library's colour grading, served by CodeBrix.Imaging's lookup-table engine.</summary>
internal sealed class ImagingColorGradingProvider : IColorGradingProvider
{
    /// <summary>The one instance; it holds no state.</summary>
    internal static readonly ImagingColorGradingProvider Instance = new ImagingColorGradingProvider();

    private ImagingColorGradingProvider()
    {
    }

    /// <inheritdoc />
    public string Name => "CodeBrix.Imaging";

    /// <inheritdoc />
    public IColorGrade ReadCubeFile(string path) => new Grade(LutLayer.FromCubeFile(path));

    /// <inheritdoc />
    public IColorGrade ReadCube(Stream stream, string fallbackName) =>
        new Grade(LutLayer.FromCube(CubeLutFile.Read(stream, fallbackName)));

    /// <summary>One chain layer; the percentage it is applied at comes from the effect, not from the layer.</summary>
    internal sealed class Grade : IColorGrade
    {
        private readonly LutLayer layer;

        /// <summary>Wraps a layer.</summary>
        /// <param name="layer">The layer; its own percentage is ignored.</param>
        internal Grade(LutLayer layer)
        {
            this.layer = layer;
        }

        /// <inheritdoc />
        public string Name => layer.Name;

        /// <inheritdoc />
        public void Apply(
            Span<float> colors,
            double applyAtPercent,
            CodeBrix.VideoPlayback.Color.Luts.LutInterpolation interpolation)
        {
            LutInterpolation reading = interpolation == CodeBrix.VideoPlayback.Color.Luts.LutInterpolation.Trilinear
                ? LutInterpolation.Trilinear
                : LutInterpolation.Tetrahedral;

            if (layer.IsShaped)
            {
                LutComposer.ApplyShapedLayer(colors, layer.Lut1D, layer.Lut3D, applyAtPercent, reading);
            }
            else if (layer.IsThreeDimensional)
            {
                LutComposer.ApplyLayer(colors, layer.Lut3D, applyAtPercent, reading);
            }
            else
            {
                LutComposer.ApplyLayer(colors, layer.Lut1D, applyAtPercent, reading);
            }
        }

        /// <inheritdoc />
        public override string ToString() => layer.IsShaped
            ? layer.Lut1D + " shaping " + layer.Lut3D
            : layer.IsThreeDimensional ? layer.Lut3D.ToString() : layer.Lut1D.ToString();
    }
}
