using System;
using CodeBrix.Audio.FlacWriter;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoPlayback.Containers.Cbv;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// The master flavour's lossless sound, push-fed: interleaved float samples in, one FLAC frame per packet out, and
/// the stream header checked before it is stored. The file-fed pass (<see cref="InProcessAuthoring.EncodeAudio" />)
/// and the live writer both drive this one class.
/// </summary>
internal sealed class FlacPassEncoder : IDisposable
{
    private readonly AuthoringAudioSettings settings;
    private readonly Action<CbvAudioPacket, int> sink;
    private FlacPacketEncoder encoder;
    private byte[] header;

    /// <summary>Creates the encoder.</summary>
    /// <param name="settings">The audio settings: the FLAC bit depth.</param>
    /// <param name="sampleRate">The rate of the samples that will be written.</param>
    /// <param name="channels">Their channel count.</param>
    /// <param name="sink">Receives every packet, in order, with the number of sample frames it decodes to.</param>
    internal FlacPassEncoder(
        AuthoringAudioSettings settings,
        int sampleRate,
        int channels,
        Action<CbvAudioPacket, int> sink)
    {
        this.settings = settings;
        this.sink = sink;
        SampleRate = sampleRate;
        Channels = channels;

        FlacEncoderOptions options = new FlacEncoderOptions
        {
            BitsPerSample = settings.FlacBitDepth,
            CompressionLevel = InProcessAuthoring.FlacCompressionLevel,
        };

        encoder = new FlacPacketEncoder(channels, sampleRate, options);
    }

    /// <summary>The sample rate.</summary>
    internal int SampleRate { get; }

    /// <summary>The channel count.</summary>
    internal int Channels { get; }

    /// <summary>
    /// The stream header as it stands: placeholder totals until <see cref="Complete" />, the final one after.
    /// Its length never changes.
    /// </summary>
    internal byte[] StreamHeader => header ?? encoder.StreamHeader.ToArray();

    /// <summary>Encodes samples and hands on every packet that completes.</summary>
    /// <param name="interleaved">Interleaved float samples, a whole number of frames.</param>
    internal void Write(ReadOnlySpan<float> interleaved)
    {
        encoder.Encode(interleaved);
        Drain();
    }

    /// <summary>Ends the stream, hands on the last packets and checks the final stream header.</summary>
    /// <returns>The final stream header - the track's codec-private data.</returns>
    /// <exception cref="VideoAuthoringException">The header is not what the container needs.</exception>
    internal byte[] Complete()
    {
        if (header != null) return header;

        encoder.Finish();
        Drain();
        byte[] final = encoder.StreamHeader.ToArray();

        string problem = InProcessAuthoring.DescribeFlacCodecPrivateProblem(
            final, SampleRate, Channels, settings.FlacBitDepth, encoder.FramesWritten);
        if (problem != null)
        {
            throw new VideoAuthoringException(
                "The FLAC encoder's stream header cannot be stored as the track's codec-private data: " + problem
                + ".");
        }

        header = final;
        Dispose();
        return header;
    }

    /// <summary>Releases the native encoder, discarding anything not yet handed on.</summary>
    public void Dispose()
    {
        encoder?.Dispose();
        encoder = null;
    }

    private void Drain()
    {
        while (encoder.TryReadPacket(out FlacPacket packet))
        {
            sink(new CbvAudioPacket(
                packet.Data.ToArray(),
                TimeSpan.FromTicks(packet.FirstSample * TimeSpan.TicksPerSecond / SampleRate),
                TimeSpan.FromTicks((long)packet.SampleCount * TimeSpan.TicksPerSecond / SampleRate)),
                packet.SampleCount);
        }
    }
}
