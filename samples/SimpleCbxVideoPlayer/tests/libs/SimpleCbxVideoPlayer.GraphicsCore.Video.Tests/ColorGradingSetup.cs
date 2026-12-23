using System.Runtime.CompilerServices;
using CodeBrix.VideoPlayback.Authoring;

namespace SimpleCbxVideoPlayer.GraphicsCore.Video.Tests;

//The application registers this in GraphicsCoreVideoRuntime.Initialize(); the tests read ".cube" files without it.
internal static class ColorGradingSetup
{
    [ModuleInitializer]
    internal static void Register() => CodeBrixVideoPlaybackAuthoring.RegisterColorGrading();
}
