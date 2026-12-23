using System;
using System.Collections.Generic;
using CodeBrix.GraphicsCore.Skia;

namespace CodeBrix.VideoPlayback.GraphicsCore.Internal;

/// <summary>
/// Uploads the host-memory images an overlay draws, and keeps the most recent few on the graphics device.
/// </summary>
/// <remarks>
/// Graphite drops a host-memory image drawn on a device surface unless its recorder has an image provider, and
/// this is the provider of the presenter's recorder. A logo drawn on every frame is uploaded once. An overlay
/// that draws a NEW image on every frame - a camera, say - would fill the graphics library's own cache with
/// hundreds of pictures nobody will draw again, so the whole cache is emptied each time
/// <see cref="Capacity" /> different images have gone through it.
/// </remarks>
internal sealed class OverlayImageCache : IDisposable
{
    /// <summary>How many different images are kept before the cache starts again.</summary>
    internal const int Capacity = 16;

    private readonly SKGraphiteImageCache uploads = new SKGraphiteImageCache();
    private readonly HashSet<(uint Id, bool Mipmapped)> known = new HashSet<(uint Id, bool Mipmapped)>();

    /// <summary>How many different images are held now.</summary>
    internal int Count => known.Count;

    /// <summary>Hands back the device copy of an image, uploading it when it is not there yet.</summary>
    /// <param name="recorder">The recorder the image is being drawn on.</param>
    /// <param name="image">The host-memory image.</param>
    /// <param name="mipmapped">Whether the drawing needs mipmaps.</param>
    /// <returns>The device copy, or null when it could not be uploaded.</returns>
    internal SKImage FindOrCreate(SKGraphiteRecorder recorder, SKImage image, bool mipmapped)
    {
        (uint Id, bool Mipmapped) key = (image.UniqueId, mipmapped);

        if (!known.Contains(key))
        {
            // Work already recorded holds its own references, so emptying the cache takes nothing away from it.
            if (known.Count >= Capacity) Dispose();
            known.Add(key);
        }

        return uploads.FindOrCreate(recorder, image, mipmapped);
    }

    /// <summary>Lets every held image go. The cache can be used again afterwards.</summary>
    public void Dispose()
    {
        uploads.Dispose();
        known.Clear();
    }
}
