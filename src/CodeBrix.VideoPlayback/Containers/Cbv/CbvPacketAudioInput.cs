using System;
using System.Collections.Generic;

namespace CodeBrix.VideoPlayback.Containers.Cbv;

/// <summary>
/// An audio track handed to <see cref="CbvAuthoring.Write" /> as ready-made packets rather than as an Ogg
/// file - the shape a FLAC stream arrives in once it has been split into frames.
/// </summary>
/// <remarks>
/// <para>
/// The master (Mode3) flavour's FLAC track is the case this exists for: the authoring library's FLAC encoder
/// hands over its stream header and one packet per FLAC frame, and this carries them to the muxer unchanged.
/// Each packet becomes exactly one chunk, byte for byte.
/// </para>
/// <para>Every packet is written as a key frame: an audio packet needs nothing before it to be decoded.</para>
/// </remarks>
public sealed class CbvPacketAudioInput
{
    /// <summary>Creates an audio input.</summary>
    /// <param name="codecId">The codec identifier - see <see cref="Decoding.VideoCodecIds" />.</param>
    /// <param name="codecPrivate">The codec's initialisation data, such as a FLAC stream header.</param>
    /// <param name="sampleRate">Samples per second.</param>
    /// <param name="channels">How many channels.</param>
    /// <exception cref="ArgumentException"><paramref name="codecId" /> is null or blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The sample rate or channel count is not positive.</exception>
    public CbvPacketAudioInput(string codecId, ReadOnlyMemory<byte> codecPrivate, int sampleRate, int channels)
    {
        if (string.IsNullOrWhiteSpace(codecId)) throw new ArgumentException("A codec identifier is required.", nameof(codecId));
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be positive.");
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");

        CodecId = codecId;
        CodecPrivate = codecPrivate;
        SampleRate = sampleRate;
        Channels = channels;
    }

    /// <summary>The codec identifier.</summary>
    public string CodecId { get; }

    /// <summary>The codec's initialisation data.</summary>
    public ReadOnlyMemory<byte> CodecPrivate { get; }

    /// <summary>Samples per second.</summary>
    public int SampleRate { get; }

    /// <summary>How many channels.</summary>
    public int Channels { get; }

    /// <summary>The packets, in presentation order. Leave empty when <see cref="PacketSource" /> is set.</summary>
    public IList<CbvAudioPacket> Packets { get; } = new List<CbvAudioPacket>();

    /// <summary>
    /// The packets supplied on demand instead of through <see cref="Packets" /> - for a long recording whose
    /// packets live in a file, so they never have to be in memory together. Null (the default) means
    /// <see cref="Packets" /> is used.
    /// </summary>
    /// <remarks>
    /// <see cref="CbvAuthoring.Write" /> enumerates it TWICE - once for the timing of every packet, once for the
    /// data - and each enumeration must yield the same packets in the same order. A packet's
    /// <see cref="CbvAudioPacket.Data" /> is used only until the enumeration moves on. Supplying both a source and
    /// <see cref="Packets" /> is an <see cref="ArgumentException" />.
    /// </remarks>
    public IEnumerable<CbvAudioPacket> PacketSource { get; set; }
}
