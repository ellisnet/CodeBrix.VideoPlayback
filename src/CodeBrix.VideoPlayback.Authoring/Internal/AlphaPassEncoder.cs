using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CodeBrix.VideoEncoding.Av1;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoPlayback.Containers.Ivf;
using CodeBrix.VideoProcessing.Core.Encoding;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// The in-process ALPHA pass, push-fed: the alpha plane as a monochrome, full-range AV1 stream whose key frames
/// are FORCED onto exactly the colour pass's. The file-fed pass (<see cref="InProcessAuthoring.EncodeAlpha" />),
/// the fully opaque plane (<see cref="InProcessAuthoring.EncodeOpaqueAlpha" />) and the live writer all drive
/// this one class.
/// </summary>
internal sealed class AlphaPassEncoder : IDisposable
{
    private readonly int width;
    private readonly int height;
    private readonly int depth;
    private readonly bool flushEachFrame;
    private readonly List<bool> keyFrames = new List<bool>();
    private readonly Av1PacketSink sink;
    private readonly FileStream file;
    private Av1Encoder encoder;
    private IvfWriter writer;
    private bool completed;

    /// <summary>Starts the encoder and creates the IVF.</summary>
    /// <param name="video">The picture settings: the alpha plane's rate factor and the bit depth.</param>
    /// <param name="width">The encoded (even) width - the colour pass's.</param>
    /// <param name="height">The encoded (even) height - the colour pass's.</param>
    /// <param name="frameRate">The colour pass's constant frame rate.</param>
    /// <param name="cpuUsed">The AV1 speed, 0..9.</param>
    /// <param name="threads">The encoder threads, 0 for the encoder's own choice.</param>
    /// <param name="ivfPath">Where the IVF goes.</param>
    /// <param name="flushEachFrame">True to hand every frame to the operating system as soon as it is written.</param>
    /// <exception cref="VideoAuthoringException">The encoder could not be started.</exception>
    internal AlphaPassEncoder(
        AuthoringVideoSettings video,
        int width,
        int height,
        FrameRate frameRate,
        int cpuUsed,
        int threads,
        string ivfPath,
        bool flushEachFrame)
    {
        this.width = width;
        this.height = height;
        this.flushEachFrame = flushEachFrame;
        depth = video.BitDepth;

        VideoEncoderRequest encoderRequest = new VideoEncoderRequest
        {
            Width = width,
            Height = height,
            PixelLayout = VideoPixelLayout.Gray,
            BitDepth = depth,
            FrameRate = frameRate,
            Quality = InProcessAuthoring.QualityFor(video.ResolvedAlphaConstantRateFactor),
            ColorRange = VideoColorRange.Full,
            ColorMatrix = VideoColorMatrix.Unspecified,
            ColorPrimaries = VideoColorPrimaries.Unspecified,
            ColorTransfer = VideoColorTransfer.Unspecified,
            Threads = threads,
        };
        encoderRequest.CodecOptions["cq-level"] =
            video.ResolvedAlphaConstantRateFactor.ToString(CultureInfo.InvariantCulture);

        // REALTIME, because there forced key frames are EXACT: the good-quality usage also makes the frame after
        // each forced key frame a key frame. The picture's own key frames already include that second one when
        // it happens, and forcing exactly those here reproduces them one for one. No key frame of the encoder's
        // own, so the forced ones are the only ones.
        Av1EncoderOptions options = new Av1EncoderOptions
        {
            Usage = Av1EncoderUsage.Realtime,
            CpuUsed = cpuUsed,
            AutomaticKeyFrames = false,
        };

        sink = new Av1PacketSink(keyFrames);
        encoder = InProcessAuthoring.StartEncoder(encoderRequest, options, InProcessAuthoring.AlphaPassLabel);
        try
        {
            file = new FileStream(ivfPath, FileMode.Create, FileAccess.ReadWrite, flushEachFrame ? FileShare.Read : FileShare.None);
            writer = new IvfWriter(
                file,
                IvfWriter.Av1FourCharacterCode,
                width,
                height,
                (uint)frameRate.Denominator,
                (uint)frameRate.Numerator);
        }
        catch
        {
            file?.Dispose();
            encoder.Dispose();
            throw;
        }
    }

    /// <summary>How many planes have been written.</summary>
    internal long Frames { get; private set; }

    /// <summary>Whether each plane whose packet has come out is a key frame, in frame order.</summary>
    internal IReadOnlyList<bool> KeyFrames => keyFrames;

    /// <summary>Encodes one plane as the next frame.</summary>
    /// <param name="plane">The plane, <c>width</c> by <c>height</c> samples at the pass's depth.</param>
    /// <param name="timestamp">The frame's time (the encoder numbers frames itself; this is informational).</param>
    /// <param name="frameIndex">The frame's index.</param>
    /// <param name="forceKeyFrame">True exactly when the colour pass made this frame a key frame.</param>
    /// <exception cref="VideoAuthoringException">The encoder failed.</exception>
    internal void Write(VideoPlane plane, TimeSpan timestamp, long frameIndex, bool forceKeyFrame)
    {
        VideoFrameData gray = VideoFrameData.CreateGray(width, height, plane, timestamp, frameIndex, default, depth);
        InProcessAuthoring.Encode(encoder, gray, forceKeyFrame, InProcessAuthoring.AlphaPassLabel);
        sink.Drain(encoder, writer, InProcessAuthoring.AlphaPassLabel);
        Frames++;
        if (flushEachFrame) file.Flush();
    }

    /// <summary>Flushes the encoder and completes the IVF. The lock-step check is the caller's.</summary>
    /// <exception cref="VideoAuthoringException">The encoder failed.</exception>
    internal void Complete()
    {
        if (completed) return;
        completed = true;
        InProcessAuthoring.Flush(encoder, InProcessAuthoring.AlphaPassLabel);
        sink.Drain(encoder, writer, InProcessAuthoring.AlphaPassLabel);
        writer.Complete();
        Dispose();
    }

    /// <summary>Releases the encoder and closes the IVF - without completing it when <see cref="Complete" /> did not run.</summary>
    public void Dispose()
    {
        encoder?.Dispose();
        encoder = null;
        writer?.Dispose();
        writer = null;
    }
}
