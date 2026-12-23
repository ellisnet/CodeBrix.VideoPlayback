using SimpleCbxVideoPlayer.GraphicsCore.Hosting;

namespace SimpleCbxVideoPlayer.GraphicsCore.MacOS;

/// <summary>The MacOS head: the program is in SimpleCbxVideoPlayer.GraphicsCore.Core.</summary>
internal static class Program
{
    private static int Main(string[] args) => PlayerApp.Run(HeadPlatform.MacOS);
}
