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
/// The in-process COLOUR pass, push-fed: 4:2:0 AV1 into an IVF whose time base is one frame, one frame at a time.
/// The file-fed passes (<see cref="InProcessAuthoring.EncodeVideo" />) and the live writer both drive this one
/// class, so the picture's rules - the even-size crop, the 10-bit widening, the transparent-pixel fill, the rate
/// control, the key-frame interval, the colour tags and one packet per frame in order - exist once.
/// </summary>
internal sealed class ColourPassEncoder : IDisposable
{
    private readonly string input;
    private readonly int depth;
    private readonly int bytes;
    private readonly bool cropped;
    private readonly bool flushEachFrame;
    private TransparentPixelFill filler;
    private byte[] y;
    private byte[] u;
    private byte[] v;
    private bool fill;
    private readonly List<bool> keyFrames = new List<bool>();
    private readonly Av1PacketSink sink;
    private readonly FileStream file;
    private Av1Encoder encoder;
    private IvfWriter writer;
    private bool completed;

    /// <summary>Starts the encoder and creates the IVF.</summary>
    /// <param name="video">The picture settings: the rate factor, the key-frame interval and the bit depth.</param>
    /// <param name="decodedWidth">The width of the frames that will be written, before the even crop.</param>
    /// <param name="decodedHeight">The height of the frames that will be written, before the even crop.</param>
    /// <param name="frameRate">The constant frame rate; the IVF's time base is one frame of it.</param>
    /// <param name="colorRange">The frames' range (anything but full is written as limited).</param>
    /// <param name="colorMatrix">The frames' matrix.</param>
    /// <param name="colorPrimaries">The frames' primaries.</param>
    /// <param name="colorTransfer">The frames' transfer characteristic.</param>
    /// <param name="fill">True to give fully transparent pixels the colour of the nearest visible one.</param>
    /// <param name="usage">The AV1 usage profile.</param>
    /// <param name="cpuUsed">The AV1 speed, 0..9.</param>
    /// <param name="threads">The encoder threads, 0 for the encoder's own choice.</param>
    /// <param name="ivfPath">Where the IVF goes.</param>
    /// <param name="flushEachFrame">
    /// True to hand every frame to the operating system as soon as it is written, so a process that dies leaves
    /// every whole frame on disk (the live writer); false to let the file buffer (the file-fed passes).
    /// </param>
    /// <param name="input">What the frames are read from, for messages.</param>
    /// <exception cref="VideoAuthoringException">The encoder could not be started.</exception>
    internal ColourPassEncoder(
        AuthoringVideoSettings video,
        int decodedWidth,
        int decodedHeight,
        FrameRate frameRate,
        VideoColorRange colorRange,
        VideoColorMatrix colorMatrix,
        VideoColorPrimaries colorPrimaries,
        VideoColorTransfer colorTransfer,
        bool fill,
        Av1EncoderUsage usage,
        int cpuUsed,
        int threads,
        string ivfPath,
        bool flushEachFrame,
        string input)
    {
        this.input = input;
        this.flushEachFrame = flushEachFrame;
        depth = video.BitDepth;
        bytes = depth > 8 ? 2 : 1;
        DecodedWidth = decodedWidth;
        DecodedHeight = decodedHeight;

        // 4:2:0 AV1 needs even dimensions: an odd last row or column is cropped away - never resampled - here
        // and identically in the alpha pass, so the two planes stay the same size. The prepare pass is not asked
        // to scale to even instead: one rule, in one place, on every engine, with no resample of the whole picture.
        Width = InProcessAuthoring.EvenFloor(decodedWidth);
        Height = InProcessAuthoring.EvenFloor(decodedHeight);
        cropped = Width != decodedWidth || Height != decodedHeight;

        VideoEncoderRequest encoderRequest = new VideoEncoderRequest
        {
            Width = Width,
            Height = Height,
            PixelLayout = VideoPixelLayout.I420,
            BitDepth = depth,
            FrameRate = frameRate,
            Quality = InProcessAuthoring.QualityFor(video.ConstantRateFactor),
            MaxKeyFrameInterval = Math.Max(0, video.KeyframeIntervalFrames),
            ColorRange = colorRange == VideoColorRange.Full ? VideoColorRange.Full : VideoColorRange.Limited,
            ColorMatrix = colorMatrix,
            ColorPrimaries = colorPrimaries,
            ColorTransfer = colorTransfer,
            Threads = threads,
        };
        encoderRequest.CodecOptions["cq-level"] = video.ConstantRateFactor.ToString(CultureInfo.InvariantCulture);

        Av1EncoderOptions options = new Av1EncoderOptions
        {
            Usage = usage,
            CpuUsed = cpuUsed,
        };

        this.fill = fill;
        sink = new Av1PacketSink(keyFrames);

        encoder = InProcessAuthoring.StartEncoder(encoderRequest, options, InProcessAuthoring.VideoPassLabel);
        try
        {
            file = new FileStream(ivfPath, FileMode.Create, FileAccess.ReadWrite, flushEachFrame ? FileShare.Read : FileShare.None);
            writer = new IvfWriter(
                file,
                IvfWriter.Av1FourCharacterCode,
                Width,
                Height,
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

    /// <summary>The width the frames arrive at.</summary>
    internal int DecodedWidth { get; }

    /// <summary>The height the frames arrive at.</summary>
    internal int DecodedHeight { get; }

    /// <summary>The width encoded - the arriving width, cropped to even.</summary>
    internal int Width { get; }

    /// <summary>The height encoded - the arriving height, cropped to even.</summary>
    internal int Height { get; }

    /// <summary>
    /// True when the transparent-pixel fill is on for this pass. It may be changed until the first frame is written
    /// - the live writer decides it from the first frame.
    /// </summary>
    /// <exception cref="InvalidOperationException">A frame has already been written.</exception>
    internal bool Fill
    {
        get => fill;
        set
        {
            if (Frames > 0) throw new InvalidOperationException("The fill is decided before the first frame.");
            fill = value;
        }
    }

    /// <summary>How many frames have been written.</summary>
    internal long Frames { get; private set; }

    /// <summary>Whether each frame whose packet has come out of the encoder is a key frame, in frame order.</summary>
    internal IReadOnlyList<bool> KeyFrames => keyFrames;

    /// <summary>How many frames the fill changed.</summary>
    internal int FilledFrames { get; private set; }

    /// <summary>True when 8-bit frames were widened for a 10-bit pass.</summary>
    internal bool Widened { get; private set; }

    /// <summary>Encodes one frame and moves whatever the encoder completes into the IVF.</summary>
    /// <param name="frame">An I420 frame at the arriving size, 8-bit or at the pass's depth.</param>
    /// <exception cref="VideoAuthoringException">The frame cannot be encoded, or the encoder failed.</exception>
    internal void Write(VideoFrameData frame)
    {
        if (frame.BitDepth != depth)
        {
            frame = InProcessAuthoring.WidenTo(frame, depth, input);
            Widened = true;
        }

        if (fill && frame.HasAlpha)
        {
            int chromaWidth = Width / 2;
            int chromaHeight = Height / 2;
            filler ??= new TransparentPixelFill();
            y ??= new byte[Width * Height * bytes];
            u ??= new byte[chromaWidth * chromaHeight * bytes];
            v ??= new byte[chromaWidth * chromaHeight * bytes];
            CopyRows(frame.Y, y, Width * bytes, Height);
            CopyRows(frame.U, u, chromaWidth * bytes, chromaHeight);
            CopyRows(frame.V, v, chromaWidth * bytes, chromaHeight);

            if (filler.Apply(
                Width, Height, y, Width * bytes, u, v, chromaWidth * bytes, frame.A.Data.Span, frame.A.Stride, bytes))
            {
                FilledFrames++;
            }

            VideoFrameData filled = VideoFrameData.CreateI420(
                Width,
                Height,
                VideoPlane.FromArray(y, Width * bytes, Height),
                VideoPlane.FromArray(u, chromaWidth * bytes, chromaHeight),
                VideoPlane.FromArray(v, chromaWidth * bytes, chromaHeight),
                frame.Timestamp,
                frame.FrameIndex,
                default,
                depth);
            InProcessAuthoring.Encode(encoder, filled, false, InProcessAuthoring.VideoPassLabel);
        }
        else
        {
            InProcessAuthoring.Encode(
                encoder,
                cropped ? InProcessAuthoring.CropI420(frame, Width, Height) : frame,
                false,
                InProcessAuthoring.VideoPassLabel);
        }

        sink.Drain(encoder, writer, InProcessAuthoring.VideoPassLabel);
        Frames++;
        if (flushEachFrame) file.Flush();
    }

    /// <summary>
    /// Flushes the encoder, completes the IVF (its frame count back-patched) and checks the pass: at least one
    /// frame, exactly one packet per frame.
    /// </summary>
    /// <exception cref="VideoAuthoringException">No frame was written, or the packets do not match the frames.</exception>
    internal void Complete()
    {
        if (!completed)
        {
            completed = true;
            InProcessAuthoring.Flush(encoder, InProcessAuthoring.VideoPassLabel);
            sink.Drain(encoder, writer, InProcessAuthoring.VideoPassLabel);
            writer.Complete();
            Dispose();
        }

        if (Frames == 0)
        {
            throw new VideoAuthoringException(
                "The video pass decoded no frames from '" + input + "', so there is no picture to write.");
        }

        if (keyFrames.Count != Frames)
        {
            throw new VideoAuthoringException(
                "The video pass encoded " + Frames.ToString(CultureInfo.InvariantCulture)
                + " frame(s) and the AV1 encoder returned " + keyFrames.Count.ToString(CultureInfo.InvariantCulture)
                + " packet(s); a master file needs exactly one packet per frame.");
        }
    }

    /// <summary>Releases the encoder and closes the IVF - without completing it when <see cref="Complete" /> did not run.</summary>
    public void Dispose()
    {
        encoder?.Dispose();
        encoder = null;
        writer?.Dispose();
        writer = null;
    }

    private static void CopyRows(VideoPlane plane, byte[] target, int rowLength, int rows)
    {
        for (int row = 0; row < rows; row++)
        {
            plane.GetRow(row).Slice(0, rowLength).CopyTo(target.AsSpan(row * rowLength, rowLength));
        }
    }
}
