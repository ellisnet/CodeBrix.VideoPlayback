using System.Runtime.CompilerServices;
using CodeBrix.VideoPlayback.Authoring;

namespace SimpleCbxVideoPlayer.Skia.Video.Tests;

//The application registers this in SkiaVideoRuntime.Initialize(); the tests read ".cube" files without it.
internal static class ColorGradingSetup
{
    [ModuleInitializer]
    internal static void Register() => CodeBrixVideoPlaybackAuthoring.RegisterColorGrading();
}
