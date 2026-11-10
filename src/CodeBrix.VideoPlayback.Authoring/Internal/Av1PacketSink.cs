using System;
using System.Collections.Generic;
using System.Globalization;
using CodeBrix.VideoEncoding.Av1;
using CodeBrix.VideoPlayback.Codecs;
using CodeBrix.VideoPlayback.Containers.Ivf;
using CodeBrix.VideoProcessing.Core.Encoding;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// Writes an AV1 encoder's packets to an IVF in frame-index order, recording each one's key-frame flag the way
/// the muxer will read it - from the AV1 bitstream, not from anything the encoder claims.
/// </summary>
/// <remarks>
/// One sink serves every in-process AV1 pass - the colour pass and the alpha pass, file-fed or live - so the
/// rule that a master needs its frames in order, one packet per frame, is stated once.
/// </remarks>
internal sealed class Av1PacketSink
{
    private readonly List<bool> keyFrames;
    private Av1SequenceHeader sequenceHeader;

    /// <summary>Creates a sink that records key frames into a list.</summary>
    /// <param name="keyFrames">Receives one flag per packet, in frame order.</param>
    internal Av1PacketSink(List<bool> keyFrames)
    {
        this.keyFrames = keyFrames;
    }

    /// <summary>Moves every packet the encoder has completed into the IVF.</summary>
    /// <param name="encoder">The encoder.</param>
    /// <param name="writer">The IVF it goes to; one time-base unit is one frame.</param>
    /// <param name="label">The pass, for messages.</param>
    /// <exception cref="VideoAuthoringException">The encoder failed, or returned a frame out of order.</exception>
    internal void Drain(Av1Encoder encoder, IvfWriter writer, string label)
    {
        while (true)
        {
            EncodedVideoPacket packet;
            try
            {
                if (!encoder.TryReadPacket(out packet)) return;
            }
            catch (VideoEncodingException ex)
            {
                throw new VideoAuthoringException("The " + label + " failed in the AV1 encoder: " + ex.Message, ex);
            }

            ReadOnlySpan<byte> data = packet.Data.Span;
            if (sequenceHeader == null
                && Av1Bitstream.TryReadSequenceHeader(data, out Av1SequenceHeader header, out _, out _))
            {
                sequenceHeader = header;
            }

            if (packet.FrameIndex != keyFrames.Count)
            {
                throw new VideoAuthoringException(
                    "The " + label + "'s AV1 encoder returned frame "
                    + packet.FrameIndex.ToString(CultureInfo.InvariantCulture) + " where frame "
                    + keyFrames.Count.ToString(CultureInfo.InvariantCulture)
                    + " was due; a master file needs its frames in order.");
            }

            writer.WriteFrame(data, packet.FrameIndex);
            keyFrames.Add(Av1Bitstream.IsKeyFrame(data, sequenceHeader));
        }
    }
}
