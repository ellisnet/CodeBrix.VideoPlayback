using SimpleCbxVideoPlayer.GraphicsCore.Hosting;

namespace SimpleCbxVideoPlayer.GraphicsCore.Windows;

/// <summary>The Windows head: the program is in SimpleCbxVideoPlayer.GraphicsCore.Core.</summary>
internal static class Program
{
    private static int Main(string[] args) => PlayerApp.Run(HeadPlatform.Windows);
}
