using System;
using System.Threading;

namespace CodeBrix.VideoPlayback.Color;

/// <summary>
/// The process-wide place an application registers its <see cref="IColorGradingProvider" />, once, at start-up.
/// </summary>
/// <remarks>
/// Nothing is registered by default. Only reading a grading FILE needs a provider; a finished
/// <see cref="Luts.Lut3D" /> table and an effect of the application's own do not. All members are thread-safe.
/// </remarks>
public static class ColorGrading
{
    private static IColorGradingProvider provider;

    /// <summary>The registered provider, or null when there is none.</summary>
    public static IColorGradingProvider Provider => Volatile.Read(ref provider);

    /// <summary>Registers the provider, in place of any registered before it.</summary>
    /// <param name="provider">The provider.</param>
    /// <exception cref="ArgumentNullException"><paramref name="provider" /> is null.</exception>
    /// <remarks>Effects already made keep the grades they were made with.</remarks>
    public static void Register(IColorGradingProvider provider)
    {
        if (provider == null) throw new ArgumentNullException(nameof(provider));

        Volatile.Write(ref ColorGrading.provider, provider);
    }

    /// <summary>Removes the registered provider, if there is one.</summary>
    public static void Clear() => Volatile.Write(ref provider, null);

    // The provider, or an error that says how to get one: silently leaving a picture ungraded would be worse.
    internal static IColorGradingProvider Require(string path) =>
        Provider ?? throw new InvalidOperationException(
            "No colour-grading provider is registered, so '" + path + "' cannot be read. Reference "
            + "CodeBrix.VideoPlayback.Authoring.MitLicenseForever and call "
            + "CodeBrixVideoPlaybackAuthoring.RegisterColorGrading() when the application starts, or give LutEffect "
            + "a finished Lut3D table.");
}
