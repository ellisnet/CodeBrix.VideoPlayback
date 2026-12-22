using System;
using System.Collections.Generic;
using CodeBrix.VideoPlayback.Authoring.Effects;

namespace CodeBrix.VideoPlayback.Authoring.Encoding;

/// <summary>
/// How the picture is encoded: which AV1 encoder, how hard it works, how big the frame is, how fast it runs,
/// and what colour grade is baked into it.
/// </summary>
/// <remarks>
/// <para>
/// The pixel format is NOT a setting. Every file this library authors is 4:2:0 - 8-bit
/// (<see cref="PixelFormat" />) by default, which is what the streamable profile recommends and what every
/// decoder and every display path handles without a conversion nobody asked for. The chain pins it twice -
/// once as the last filter in the chain and once as the encoder's own <c>-pix_fmt</c> - so neither a source in
/// some other format nor a filter that hands on RGB can change it. A MASTER file may be 10-bit instead
/// (<see cref="BitDepth" />); the WebM-profile and bespoke files are 8-bit by decision.
/// </para>
/// <para>
/// On an engine other than ffmpeg - Android's, or a frame-buffer device's - the same steps run IN PROCESS, in
/// the same order, through the core's managed scaler, rotator, frame-rate resampler and LUT grader
/// (<c>CodeBrix.VideoPlayback.Processing</c>); see <see cref="ScalerFlags" /> for how the flags are read there.
/// </para>
/// <para>THE ORDER OF THE ONE FILTER CHAIN, and why it is that order:</para>
/// <list type="number">
///   <item><description>
///     <c>scale</c> - the resample runs FIRST, so everything after it works on the smaller picture.
///   </description></item>
///   <item><description>
///     <c>fps</c> - only when <see cref="FrameRateMode" /> is
///     <see cref="AuthoringFrameRateMode.Filter" />. Frames are dropped here, before the expensive per-pixel
///     work below, so a grade is never computed for a frame that is about to be discarded.
///   </description></item>
///   <item><description>
///     <c>lut3d</c> - the colour grade. FFmpeg's lookup filter works in RGB and inserts the conversion
///     itself; the playback presenter applies its lookup table to RGB after the same conversion, so the two
///     stages grade the same numbers.
///   </description></item>
///   <item><description>
///     <c>fps</c> - here instead when <see cref="FrameRateMode" /> is
///     <see cref="AuthoringFrameRateMode.Encoder" /> (the default): the same filter, so the same frames, at the
///     output end of the chain.
///   </description></item>
///   <item><description>
///     <c>format</c> - LAST, so whatever the chain did, the encoder is handed 8-bit 4:2:0.
///   </description></item>
/// </list>
/// </remarks>
public sealed class AuthoringVideoSettings
{
    /// <summary>The pixel format this library authors by default: 8-bit 4:2:0.</summary>
    public const string PixelFormat = "yuv420p";

    /// <summary>The pixel format of a 10-bit master's prepared picture: 10-bit 4:2:0, little-endian.</summary>
    internal const string PixelFormat10 = "yuv420p10le";

    /// <summary>The bit depth every flavour authors at unless a master asks for more.</summary>
    public const int DefaultBitDepth = 8;

    private int speedPreset = 6;
    private int constantRateFactor = 30;
    private AuthoringFrameSize frameSize = AuthoringFrameSize.Source;
    private string scalerFlags = "lanczos";
    private int? alphaConstantRateFactor;
    private int bitDepth = DefaultBitDepth;

    /// <summary>
    /// Which AV1 encoder to ask FFmpeg for. SVT-AV1 by default. The master flavour does not use it: it encodes
    /// with its own in-process AV1 encoder.
    /// </summary>
    public AuthoringVideoEncoder Encoder { get; set; } = AuthoringVideoEncoder.LibSvtAv1;

    /// <summary>
    /// How hard the encoder works: SVT-AV1's <c>-preset</c>, 0 (slowest, best) to 13 (fastest, worst), or
    /// libaom's <c>-cpu-used</c>, 0 (slowest) to 8 (fastest). Six by default. The master flavour's in-process
    /// encoder reads it as libaom's cpu-used, capped at 8.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0 to 13.</exception>
    public int SpeedPreset
    {
        get => speedPreset;
        set
        {
            if (value < 0 || value > 13)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "A speed preset runs 0 to 13 for SVT-AV1 and 0 to 8 for libaom.");
            }

            speedPreset = value;
        }
    }

    /// <summary>
    /// The constant rate factor - lower is better and bigger. Thirty by default. AV1's rate factor is
    /// resolution-relative: the same number looks better the more pixels are hiding the error, so a rung
    /// table normally lowers it as the frame gets smaller. The master flavour's in-process encoder uses it as
    /// libaom's cq-level - the same 0 to 63 number FFmpeg's <c>-crf</c> hands libaom.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0 to 63.</exception>
    public int ConstantRateFactor
    {
        get => constantRateFactor;
        set
        {
            if (value < 0 || value > 63)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A constant rate factor runs 0 to 63.");
            }

            constantRateFactor = value;
        }
    }

    /// <summary>The frame size to scale to. The source's own size by default, which emits no scale filter.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public AuthoringFrameSize FrameSize
    {
        get => frameSize;
        set => frameSize = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// The resampler the scale filter is asked for. Lanczos by default, because the plain scale filter's own
    /// default is bicubic and a downscale of real video is exactly where the difference shows.
    /// </summary>
    /// <remarks>
    /// IN PROCESS - on an engine other than ffmpeg - the first <c>lanczos</c> or <c>bilinear</c> token picks the
    /// managed scaler's Lanczos-3 or bilinear kernel; any other token (<c>accurate_rnd</c>, <c>bicubic</c>, ...)
    /// steers FFmpeg's scaler only, and the result says it was ignored. Flags that name neither resampler get the
    /// managed default: Lanczos when either side shrinks, bilinear otherwise.
    /// </remarks>
    /// <exception cref="ArgumentException">The value is null or blank.</exception>
    public string ScalerFlags
    {
        get => scalerFlags;
        set
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("A scaler flag is required; 'lanczos' is the default.", nameof(value));
            }

            scalerFlags = value;
        }
    }

    /// <summary>The frame rate to conform the output to, or 0 to leave the source's own rate alone.</summary>
    public double FrameRate { get; set; }

    /// <summary>
    /// Where in the filter chain <see cref="FrameRate" /> is applied: at the output end
    /// (<see cref="AuthoringFrameRateMode.Encoder" />) by default, or straight after the scale
    /// (<see cref="AuthoringFrameRateMode.Filter" />). Both are FFmpeg's <c>fps</c> filter and keep the same
    /// frames; the in-process shaping on an engine without FFmpeg keeps those same frames in either mode.
    /// </summary>
    public AuthoringFrameRateMode FrameRateMode { get; set; } = AuthoringFrameRateMode.Encoder;

    /// <summary>
    /// The keyframe interval in FRAMES, or 0 to leave the encoder's own default alone. Set it: every AV1
    /// encoder's default interval is far longer than a scrub wants, and a cue can only exist where a
    /// keyframe does.
    /// </summary>
    public int KeyframeIntervalFrames { get; set; }

    /// <summary>
    /// True to apply the source's rotation and mirror metadata while decoding, so the frames that reach the
    /// filter chain are already the right way up and the finished file needs no rotation at all. True by
    /// default, which is what makes a portrait phone recording come out as TRUE portrait pixels.
    /// </summary>
    public bool AutoRotate { get; set; } = true;

    /// <summary>
    /// The colour-grade chain to bake into the picture, in order. Empty by default.
    /// </summary>
    /// <remarks>
    /// One entry applied at 100 percent is handed to FFmpeg as it stands. Anything else - two entries, or one
    /// at some other percentage - is folded into ONE effective table by CodeBrix.Imaging's LutComposer and written to
    /// a temporary ".cube" file, so FFmpeg still runs exactly one lookup. That is the same arithmetic the
    /// playback presenter uses to compose its own chain, so the graded video and the graded playback agree.
    /// </remarks>
    public IList<AuthoringLutInput> Luts { get; } = new List<AuthoringLutInput>();

    /// <summary>
    /// Where to KEEP the one effective ".cube" table this video is graded with, or null - the default - to
    /// keep nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Set it and the run leaves that table behind for you to inspect, to diff against a previous grade, or
    /// to commit beside the video it produced. <see cref="VideoAuthoringResult.ComposedLutPath" /> records
    /// where it went. Any missing folder in the path is created.
    /// </para>
    /// <para>
    /// IT IS POPULATED WHENEVER THERE IS A GRADE AT ALL, and it means the same thing both times - "the table
    /// this file was graded with" - but it gets there by two different routes, and the difference is
    /// visible:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>
    ///     WHEN THE CHAIN COMPOSES - two or more tables, or one at any percentage other than 100 - the folded
    ///     table is written to exactly this path and FFmpeg's lookup reads it FROM there. What is left on the
    ///     disk is byte for byte the file the encode consumed, not a copy of it, and the rendered command line
    ///     names this path.
    ///   </description></item>
    ///   <item><description>
    ///     WHEN ONE TABLE IS USED AT FULL STRENGTH there is nothing to fold: FFmpeg reads the caller's own
    ///     file and the command line goes on naming THAT file. A byte-for-byte COPY of it is placed here, so
    ///     the property still holds the table the picture was graded with.
    ///   </description></item>
    /// </list>
    /// <para>
    /// AN EMPTY CHAIN KEEPS NOTHING. With no lookup table in <see cref="Luts" /> there is no grade to record,
    /// nothing is written here whatever this is set to, and the result's path is null.
    /// </para>
    /// <para>
    /// <see cref="CbvAuthor.RenderCommands" /> honours the path in the command line it renders where the
    /// command names it at all - the composing case - but writes nothing in either case, because a dry run
    /// touches no disk. The table appears only when <see cref="CbvAuthor.Write" /> runs.
    /// </para>
    /// </remarks>
    public string ComposedLutPath { get; set; }

    /// <summary>
    /// A name for the video track, or null. Carried by every flavour: the bespoke and master muxer, the in-process
    /// Matroska muxer, and the WebM-profile FFmpeg pass (<c>-metadata:s:v:0 title=</c>, only when set).
    /// </summary>
    public string TrackName { get; set; }

    /// <summary>
    /// Whether a master (Mode3) file carries the source's alpha channel. <see cref="AuthoringAlphaMode.Auto" />
    /// - the default - carries it when the source has one. Ignored by the other flavours.
    /// </summary>
    public AuthoringAlphaMode Alpha { get; set; } = AuthoringAlphaMode.Auto;

    /// <summary>
    /// Whether a master (Mode3) file that carries alpha gives every FULLY transparent pixel the colour of the
    /// nearest pixel that is not fully transparent. True by default. Ignored by the other flavours, and by a
    /// master file without alpha.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Alpha is stored straight, not premultiplied, so the colour under a transparent pixel is still in the
    /// picture - and a player that scales or filters mixes it into the visible pixels beside it before it
    /// applies the alpha. Left as most tools leave it, usually black, it shows as a dark fringe around a soft
    /// edge. Filled, the edge colour carries outward and the fringe has nothing to come from.
    /// </para>
    /// <para>
    /// Only pixels whose alpha is 0 change; a partly transparent pixel keeps its colour exactly, and the alpha
    /// plane itself is never touched. "Nearest" is the chessboard distance, found by one breadth-first flood
    /// from every pixel whose alpha is above 0, so the result is the same on every run. A frame with no pixel
    /// above 0 is left as it is. Set this false to keep the source's colour under transparent pixels.
    /// </para>
    /// </remarks>
    public bool FillTransparentPixels { get; set; } = true;

    /// <summary>
    /// The constant rate factor of the alpha plane, or null - the default - for six below
    /// <see cref="ConstantRateFactor" /> (clamped to 0..63). An edge in the alpha channel shows far more than the
    /// same error in the picture, so the plane is encoded at a higher quality than the picture it belongs to.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A value outside 0 to 63 was assigned.</exception>
    public int? AlphaConstantRateFactor
    {
        get => alphaConstantRateFactor;
        set
        {
            if (value.HasValue && (value.Value < 0 || value.Value > 63))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A constant rate factor runs 0 to 63.");
            }

            alphaConstantRateFactor = value;
        }
    }

    /// <summary>
    /// The bit depth of the picture - and of the alpha plane - in a MASTER (Mode3) file: 8, the default, or 10.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 10 bits is a master-file setting only: the WebM-profile (Mode1) and bespoke (Mode2) files are 8-bit by
    /// decision, and a request for 10 there is refused with a message saying so. Twelve bits is refused here.
    /// </para>
    /// <para>
    /// A 10-bit master needs an engine that can hand over 10-bit frames
    /// (<c>VideoProcessorCapabilities.HighBitDepthFrameSource</c> - the desktop ffmpeg engine can); on one that
    /// cannot, the run is refused naming the engine. The picture is encoded as 10-bit 4:2:0 AV1 and the alpha
    /// plane as 10-bit monochrome AV1 (fully opaque is 1023); the depth travels in the AV1 sequence header, the
    /// container is unchanged, and the playback session hands the frames on as 10-bit. The ffmpeg prepare pass
    /// writes <c>yuv420p10le</c> (<c>yuva420p10le</c> with alpha) when it runs. The sound is unchanged.
    /// </para>
    /// <para>
    /// An 8-bit source authored at 10 bits is widened, not improved; the result says so.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is neither 8 nor 10.</exception>
    public int BitDepth
    {
        get => bitDepth;
        set
        {
            if (value != 8 && value != 10)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    value == 12
                        ? "Twelve-bit files are not authored: a master is 8 or 10 bits."
                        : "A master is authored at 8 or 10 bits.");
            }

            bitDepth = value;
        }
    }

    /// <summary>The alpha plane's constant rate factor, with the default resolved.</summary>
    internal int ResolvedAlphaConstantRateFactor =>
        alphaConstantRateFactor ?? Math.Max(0, Math.Min(63, constantRateFactor - 6));
}
