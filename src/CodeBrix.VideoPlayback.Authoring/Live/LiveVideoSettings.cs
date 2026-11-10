using System;
using CodeBrix.VideoEncoding.Av1;
using CodeBrix.VideoPlayback.Authoring.Encoding;

namespace CodeBrix.VideoPlayback.Authoring.Live;

/// <summary>
/// The picture settings of a live recording (<see cref="LiveAuthoringRequest.Video" />): the AV1 encoder's
/// real-time profile and speed, the rate factor, the key-frame interval, the track name, and the master flavour's
/// alpha and bit-depth choices.
/// </summary>
/// <remarks>
/// <para>
/// REAL TIME BY DEFAULT. <see cref="Usage" /> is <see cref="Av1EncoderUsage.Realtime" /> - no look-ahead, every
/// frame's packet out of the call that encodes it - and <see cref="CpuUsed" /> is
/// <see cref="DefaultCpuUsed" />, the encoder's own real-time speed. Both can be overridden, for example
/// <see cref="Av1EncoderUsage.GoodQuality" /> at a lower speed on a machine with time to spare; the writer reports
/// when encoding falls behind (<see cref="LiveAuthoringWriter.Status" />).
/// </para>
/// <para>
/// The rate factor, the key-frame interval, the track name, the alpha mode, the transparent-pixel fill, the
/// alpha plane's rate factor and the bit depth mean exactly what they mean in
/// <see cref="AuthoringVideoSettings" /> and are checked by the same rules. There is no frame size, frame rate,
/// colour grade or rotation here: a live writer encodes the frames it is handed, at the rate the request states.
/// </para>
/// </remarks>
public sealed class LiveVideoSettings
{
    /// <summary>The default <see cref="CpuUsed" />: 8, the AV1 encoder's own real-time speed.</summary>
    public const int DefaultCpuUsed = 8;

    // The settings shared with the file-fed request live in one of its own objects, so they are validated by the
    // same setters and mapped onto a file-fed request without translation.
    private readonly AuthoringVideoSettings shared = new AuthoringVideoSettings();
    private int cpuUsed = DefaultCpuUsed;
    private int threads;

    /// <summary>
    /// The AV1 usage profile of the picture. <see cref="Av1EncoderUsage.Realtime" /> by default. The alpha plane of
    /// a master file is always encoded in real-time usage, whatever this says, because only there are its forced
    /// key frames exact.
    /// </summary>
    public Av1EncoderUsage Usage { get; set; } = Av1EncoderUsage.Realtime;

    /// <summary>
    /// The AV1 speed (libaom's cpu-used): 0, slowest and best, to 9, fastest. <see cref="DefaultCpuUsed" /> by
    /// default. The alpha plane uses the same speed.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A value outside 0 to 9 was assigned.</exception>
    public int CpuUsed
    {
        get => cpuUsed;
        set
        {
            if (value < 0 || value > Av1EncoderOptions.MaxCpuUsed)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The AV1 speed (cpu-used) runs 0 to 9.");
            }

            cpuUsed = value;
        }
    }

    /// <summary>
    /// The encoder threads for the picture (and the alpha plane): 0, the default, lets the encoder use the
    /// processor count, capped at 16.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A value outside 0 to 64 was assigned.</exception>
    public int Threads
    {
        get => threads;
        set
        {
            if (value < 0 || value > 64)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The encoder threads run 0 to 64.");
            }

            threads = value;
        }
    }

    /// <summary>The constant rate factor (the encoder's cq-level): 0 to 63, 30 by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value outside 0 to 63 was assigned.</exception>
    public int ConstantRateFactor
    {
        get => shared.ConstantRateFactor;
        set => shared.ConstantRateFactor = value;
    }

    /// <summary>
    /// At most this many frames between key frames; 0, the default, leaves it to the encoder. Key frames are where
    /// a player can start and seek to, so a recording that will be scrubbed wants one every second or two.
    /// </summary>
    public int KeyframeIntervalFrames
    {
        get => shared.KeyframeIntervalFrames;
        set => shared.KeyframeIntervalFrames = value;
    }

    /// <summary>A name for the video track, or null.</summary>
    public string TrackName
    {
        get => shared.TrackName;
        set => shared.TrackName = value;
    }

    /// <summary>
    /// Whether a master (Mode3) file carries an alpha plane: <see cref="AuthoringAlphaMode.Auto" />, the default,
    /// when the frames carry one (judged from the first frame), <see cref="AuthoringAlphaMode.Include" /> always (a
    /// fully opaque plane when they carry none), <see cref="AuthoringAlphaMode.Exclude" /> never. Ignored by the
    /// other flavours.
    /// </summary>
    public AuthoringAlphaMode Alpha
    {
        get => shared.Alpha;
        set => shared.Alpha = value;
    }

    /// <summary>
    /// Whether a master file with alpha gives every fully transparent pixel the colour of the nearest visible one.
    /// True by default; see <see cref="AuthoringVideoSettings.FillTransparentPixels" />.
    /// </summary>
    public bool FillTransparentPixels
    {
        get => shared.FillTransparentPixels;
        set => shared.FillTransparentPixels = value;
    }

    /// <summary>The alpha plane's rate factor, or null - the default - for six below <see cref="ConstantRateFactor" />.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value outside 0 to 63 was assigned.</exception>
    public int? AlphaConstantRateFactor
    {
        get => shared.AlphaConstantRateFactor;
        set => shared.AlphaConstantRateFactor = value;
    }

    /// <summary>
    /// The bit depth of the file: 8, the default, or 10 for a master only. Frames are handed over at 8 bits, or at
    /// 10 bits for a 10-bit master; 8-bit frames for a 10-bit master are widened, and the result says so.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is neither 8 nor 10.</exception>
    public int BitDepth
    {
        get => shared.BitDepth;
        set => shared.BitDepth = value;
    }

    /// <summary>Copies the settings the file-fed flavours share onto a file-fed request's picture settings.</summary>
    /// <param name="video">The settings to write.</param>
    internal void CopySharedTo(AuthoringVideoSettings video)
    {
        video.Encoder = AuthoringVideoEncoder.Av1Package;
        video.ConstantRateFactor = ConstantRateFactor;
        video.KeyframeIntervalFrames = KeyframeIntervalFrames;
        video.TrackName = TrackName;
        video.Alpha = Alpha;
        video.FillTransparentPixels = FillTransparentPixels;
        video.AlphaConstantRateFactor = AlphaConstantRateFactor;
        video.BitDepth = BitDepth;
    }
}
