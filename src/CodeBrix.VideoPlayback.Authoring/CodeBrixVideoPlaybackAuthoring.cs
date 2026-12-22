using CodeBrix.VideoPlayback.Authoring.Internal;
using CodeBrix.VideoPlayback.Color;

namespace CodeBrix.VideoPlayback.Authoring;

/// <summary>Registers what this package can do for the playback library.</summary>
public static class CodeBrixVideoPlaybackAuthoring
{
    /// <summary>
    /// Lets the playback library read ".cube" files, so <c>LutEffect.FromCubeFile</c> works. Call it once, when
    /// the application starts; calling it again does no harm.
    /// </summary>
    /// <remarks>
    /// Only PREVIEWING a ".cube" file during playback needs this. Authoring reads the tables of a request itself
    /// and needs no registration. The grade a player shows and the grade this library bakes into a file are the
    /// same arithmetic, so they are the same colours.
    /// </remarks>
    public static void RegisterColorGrading() => ColorGrading.Register(ImagingColorGradingProvider.Instance);
}
