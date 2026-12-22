using System;
using CodeBrix.VideoPlayback.Authoring.Internal;
using CodeBrix.VideoPlayback.Effects;
using ImagingLayer = CodeBrix.Imaging.ViewTransforms.Luts.LutLayer;
using ImagingTable = CodeBrix.Imaging.ViewTransforms.Luts.Lut3D;
using PlaybackTable = CodeBrix.VideoPlayback.Color.Luts.Lut3D;

namespace CodeBrix.VideoPlayback.Authoring.Effects;

/// <summary>
/// Carries colour grades made with CodeBrix.Imaging's lookup-table classes
/// (<c>CodeBrix.Imaging.ViewTransforms.Luts</c>) over to the playback library.
/// </summary>
/// <remarks>None of these needs <see cref="CodeBrixVideoPlaybackAuthoring.RegisterColorGrading" />.</remarks>
public static class AuthoringColorGrading
{
    /// <summary>Makes a playback table holding the same colours, over the same domain.</summary>
    /// <param name="table">The CodeBrix.Imaging table.</param>
    /// <returns>The playback library's table; the numbers are copied, not changed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="table" /> is null.</exception>
    public static PlaybackTable ToPlaybackTable(ImagingTable table)
    {
        if (table == null) throw new ArgumentNullException(nameof(table));

        return new PlaybackTable(
            table.Size,
            table.Values.ToArray(),
            table.DomainMinimum.ToArray(),
            table.DomainMaximum.ToArray());
    }

    /// <summary>
    /// Makes a playback effect from a chain layer - a table, a set of curves, or curves that feed a table -
    /// applied at the layer's own percentage.
    /// </summary>
    /// <param name="layer">The CodeBrix.Imaging layer.</param>
    /// <returns>The effect, named after the layer.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="layer" /> is null.</exception>
    public static LutEffect CreateEffect(ImagingLayer layer)
    {
        if (layer == null) throw new ArgumentNullException(nameof(layer));

        return new LutEffect(new ImagingColorGradingProvider.Grade(layer), layer.ApplyAtPercent);
    }
}
