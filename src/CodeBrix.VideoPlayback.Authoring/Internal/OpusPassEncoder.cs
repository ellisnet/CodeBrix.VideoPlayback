using System;
using CodeBrix.Audio.Opus;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoPlayback.Containers.Matroska;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// The WebM-profile flavour's sound, push-fed: interleaved float samples in, bare Opus packets on the stream's
/// own timeline out, plus the <c>OpusHead</c> a Matroska <c>A_OPUS</c> track carries, checked against the
/// encoder's own. The file-fed pass (<see cref="InProcessAuthoring.EncodeOpus" />) and the live writer both drive
/// this one class.
/// </summary>
internal sealed class OpusPassEncoder : IDisposable
{
    private readonly Action<MatroskaAudioPacket> sink;
    private OpusPacketEncoder encoder;
    private bool finished;

    /// <summary>Creates the encoder and checks its identification header.</summary>
    /// <param name="settings">The audio settings: the bit rate.</param>
    /// <param name="inputSampleRate">The rate of the samples that will be written (resampled to 48000 Hz on the way in).</param>
    /// <param name="channels">1 or 2.</param>
    /// <param name="sink">Receives every packet, in order.</param>
    /// <exception cref="VideoAuthoringException">The encoder's header is not the one the container needs.</exception>
    internal OpusPassEncoder(
        AuthoringAudioSettings settings,
        int inputSampleRate,
        int channels,
        Action<MatroskaAudioPacket> sink)
    {
        this.sink = sink;
        Channels = channels;
        encoder = new OpusPacketEncoder(channels, inputSampleRate, InProcessAuthoring.OpusOptionsFor(settings));

        byte[] head = InProcessAuthoring.BuildOpusHead(channels, encoder.PreSkip, inputSampleRate);
        string problem = InProcessAuthoring.DescribeOpusHeadProblem(encoder.IdentificationHeader.Span, head);
        if (problem != null)
        {
            encoder.Dispose();
            throw new VideoAuthoringException(
                "The Opus encoder's identification header cannot be stored as the track's codec-private data: "
                + problem + ".");
        }

        Head = head;
    }

    /// <summary>The channel count.</summary>
    internal int Channels { get; }

    /// <summary>The <c>OpusHead</c> - the track's codec-private data.</summary>
    internal byte[] Head { get; }

    /// <summary>How many packets have been handed on.</summary>
    internal long Packets { get; private set; }

    /// <summary>The first packet's timestamp, once there is one.</summary>
    internal TimeSpan FirstTimestamp { get; private set; }

    /// <summary>The padding at the very end, in 48 kHz samples; set by <see cref="Complete" />.</summary>
    internal int TrailingTrimSamples { get; private set; }

    /// <summary>Encodes samples and hands on every packet that completes.</summary>
    /// <param name="interleaved">Interleaved float samples, a whole number of frames.</param>
    internal void Write(ReadOnlySpan<float> interleaved)
    {
        encoder.Encode(interleaved);
        Drain();
    }

    /// <summary>
    /// Ends the stream, hands on the last packets and checks the stream starts at zero, as the container's
    /// timing needs.
    /// </summary>
    /// <exception cref="VideoAuthoringException">The stream holds no packets, or does not start at zero.</exception>
    internal void Complete()
    {
        if (finished) return;
        finished = true;

        encoder.Finish();
        Drain();

        if (Packets == 0 || FirstTimestamp != TimeSpan.Zero)
        {
            throw new VideoAuthoringException(
                "The Opus encoder's stream " + (Packets == 0
                    ? "holds no packets"
                    : "starts at " + FirstTimestamp + " instead of at zero")
                + ", so its timing cannot be stated in the container.");
        }

        TrailingTrimSamples = encoder.TrailingTrimSamples;
        Dispose();
    }

    /// <summary>Releases the encoder, discarding anything not yet handed on.</summary>
    public void Dispose()
    {
        encoder?.Dispose();
        encoder = null;
    }

    // Moves every packet the encoder has completed on, oldest first. An undrained queue holds the whole stream.
    private void Drain()
    {
        while (encoder.TryReadPacket(out OpusPacket packet))
        {
            if (Packets == 0) FirstTimestamp = packet.Timestamp;
            Packets++;
            sink(new MatroskaAudioPacket(packet.Data.ToArray(), packet.Timestamp, packet.Duration));
        }
    }
}
