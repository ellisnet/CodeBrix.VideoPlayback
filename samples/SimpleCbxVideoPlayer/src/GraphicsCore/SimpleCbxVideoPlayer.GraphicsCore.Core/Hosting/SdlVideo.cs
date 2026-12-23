using System;
using CodeBrix.Sdl3;
using static CodeBrix.Sdl3.SDL3;

namespace SimpleCbxVideoPlayer.GraphicsCore.Hosting;

/// <summary>
/// Starts SDL's video on the driver the head's platform calls for, and says clearly why when it cannot. The Linux head
/// never relies on SDL's own driver order (SDL3 may pick x11 even in a Wayland session): in a Wayland session it asks
/// for "wayland", so the program runs as a native Wayland client and never through XWayland, and otherwise for "x11".
/// A driver set by the user in <c>SDL_VIDEO_DRIVER</c> is respected. There is no fallback from one driver to another.
/// </summary>
internal static class SdlVideo
{
    /// <summary>Chooses the video driver, gives it to SDL as its video-driver hint and initialises SDL's video.</summary>
    /// <param name="platform">The head's platform.</param>
    /// <returns>True when SDL runs on the chosen driver; false, after printing why, when it does not.</returns>
    public static bool Init(HeadPlatform platform)
    {
        string fromEnvironment = Environment.GetEnvironmentVariable("SDL_VIDEO_DRIVER");
        string driver;
        string reason;
        if (!string.IsNullOrEmpty(fromEnvironment))
        {
            // SDL reads the variable itself (it may name several drivers, tried in order).
            driver = fromEnvironment;
            reason = "SDL_VIDEO_DRIVER=" + fromEnvironment + " is set in the environment";
        }
        else
        {
            driver = DefaultDriver(platform, out reason);
            SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, driver, SDL_HintPriority.SDL_HINT_OVERRIDE);
        }

        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO))
        {
            Console.Error.WriteLine("SDL could not start the '" + driver + "' video driver: " + SDL_GetError());
            Console.Error.WriteLine("It was chosen because " + reason + "." + Advice(platform, driver, fromEnvironment));
            return false;
        }

        string current = SDL_GetCurrentVideoDriver() ?? string.Empty;
        if (string.IsNullOrEmpty(fromEnvironment) && current != driver)
        {
            Console.Error.WriteLine("SDL started the '" + current + "' video driver instead of '" + driver + "' (chosen because " + reason + "); this sample does not fall back.");
            SDL_Quit();
            return false;
        }

        return true;
    }

    /// <summary>The window flags the platform needs on top of the sample's own: a Metal-ready window on macOS.</summary>
    /// <param name="platform">The head's platform.</param>
    /// <returns>The flags.</returns>
    public static SDL_WindowFlags WindowFlags(HeadPlatform platform)
        => platform == HeadPlatform.MacOS ? SDL_WindowFlags.SDL_WINDOW_METAL : 0;

    /// <summary>The driver for the platform when the user named none, and why.</summary>
    private static string DefaultDriver(HeadPlatform platform, out string reason)
    {
        switch (platform)
        {
            case HeadPlatform.Windows:
                reason = "this is the Windows head";
                return "windows";
            case HeadPlatform.MacOS:
                reason = "this is the macOS head";
                return "cocoa";
        }

        string waylandDisplay = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        string sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        if (!string.IsNullOrEmpty(waylandDisplay))
        {
            reason = "WAYLAND_DISPLAY=" + waylandDisplay + " is set (a Wayland session)";
            return "wayland";
        }

        if (string.Equals(sessionType, "wayland", StringComparison.OrdinalIgnoreCase))
        {
            reason = "XDG_SESSION_TYPE=wayland (a Wayland session)";
            return "wayland";
        }

        reason = "this is not a Wayland session (WAYLAND_DISPLAY is not set, XDG_SESSION_TYPE is "
            + (string.IsNullOrEmpty(sessionType) ? "not set" : sessionType) + ")";
        return "x11";
    }

    /// <summary>What to try next, for the failure message.</summary>
    private static string Advice(HeadPlatform platform, string driver, string fromEnvironment)
    {
        if (!string.IsNullOrEmpty(fromEnvironment)) return " Unset SDL_VIDEO_DRIVER to let the head choose.";
        if (platform != HeadPlatform.Linux) return string.Empty;
        if (driver == "wayland")
        {
            return " This head runs as a native Wayland client and does not fall back to X11: check that the Wayland"
                + " compositor is running and WAYLAND_DISPLAY names its socket, or set SDL_VIDEO_DRIVER=x11 to run"
                + " through XWayland on purpose.";
        }

        return " No X11 display could be opened: check that DISPLAY names a running X server (DISPLAY is "
            + (Environment.GetEnvironmentVariable("DISPLAY") ?? "not set") + ").";
    }
}
