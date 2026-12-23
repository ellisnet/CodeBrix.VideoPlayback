namespace SimpleCbxVideoPlayer.GraphicsCore.Hosting;

/// <summary>The operating system a head runs on: each head (SimpleCbxVideoPlayer.GraphicsCore.Linux, .Windows, .MacOS) passes its own.</summary>
public enum HeadPlatform
{
    /// <summary>Linux: a native Wayland client in a Wayland session, an X11 client in an X11 session.</summary>
    Linux,

    /// <summary>Windows: SDL's "windows" video driver; the WebGPU surface is made on the window's HWND.</summary>
    Windows,

    /// <summary>macOS: SDL's "cocoa" video driver; the WebGPU surface is made on a CAMetalLayer in the window.</summary>
    MacOS,
}
