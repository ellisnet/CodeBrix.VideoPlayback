namespace CodeBrix.VideoPlayback.Rendering;

/// <summary>How a presenter stored one plane sample in the texture the colour shader reads.</summary>
/// <remarks>
/// A plane's memory is the same either way; only the texture format laid over it differs. Both storages hand
/// the shader the same normalised number, so the uniforms - <see cref="YuvShaderUniforms" /> - do not change
/// with the storage.
/// </remarks>
public enum YuvSampleStorage
{
    /// <summary>
    /// One channel a sample: an 8-bit plane in an 8-bit single-channel texture, or a 10- or 12-bit plane in a
    /// 16-bit single-channel texture.
    /// </summary>
    SingleChannel = 0,

    /// <summary>
    /// Two 8-bit channels a sample: a plane of 16-bit little-endian samples in a two-channel 8-bit texture,
    /// the low byte first. For graphics libraries that offer no 16-bit single-channel texture. The samples are
    /// uploaded exactly as the decoder wrote them, and the shader joins the two bytes again.
    /// </summary>
    /// <remarks>
    /// The shader blends chroma itself, after joining, so it fetches texel centres only and the planes may be bound
    /// with any filter. The sampler's own filter would blend the bytes one at a time, which is the same number only
    /// where it is precise.
    /// </remarks>
    TwoByteChannels = 1,
}
