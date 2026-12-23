using SimpleCbxVideoPlayer.GraphicsCore.Hosting;

namespace SimpleCbxVideoPlayer.GraphicsCore.Linux;

/// <summary>The Linux head: the program is in SimpleCbxVideoPlayer.GraphicsCore.Core.</summary>
internal static class Program
{
    private static int Main(string[] args) => PlayerApp.Run(HeadPlatform.Linux);
}
