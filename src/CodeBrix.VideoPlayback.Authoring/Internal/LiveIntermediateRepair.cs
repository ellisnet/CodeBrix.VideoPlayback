using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using CodeBrix.VideoPlayback.Codecs;
using CodeBrix.VideoPlayback.Containers.Ogg;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// Puts the intermediates a live recording left behind back into a state the muxers accept: every WHOLE frame or
/// page kept, a partly written tail cut off, an IVF's frame count written into its header.
/// </summary>
internal static class LiveIntermediateRepair
{
    private const int IvfHeaderLength = 32;
    private const int IvfFrameCountOffset = 24;
    private const int IvfFrameHeaderLength = 12;
    private const int OggPageHeaderLength = 27;

    /// <summary>
    /// Keeps the whole frames of a live recording's IVF - each one with the timestamp its index gives it (the live
    /// writer numbers them 0, 1, 2 ...), a non-zero length that fits in the file, and AV1 units that parse - and
    /// cuts the file after the last, its frame count written into the header.
    /// </summary>
    /// <param name="path">The IVF.</param>
    /// <param name="maximumFrames">Keep at most this many frames (to pair a picture and its alpha plane).</param>
    /// <param name="droppedBytes">How many bytes were cut off.</param>
    /// <returns>Whether each kept frame is a key frame, in order; empty when the file holds no whole frame.</returns>
    internal static List<bool> RepairIvf(string path, long maximumFrames, out long droppedBytes)
    {
        List<bool> keyFrames = new List<bool>();
        droppedBytes = 0;
        if (!File.Exists(path)) return keyFrames;

        using FileStream file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        long length = file.Length;
        Span<byte> header = stackalloc byte[IvfHeaderLength];
        if (length < IvfHeaderLength || file.Read(header) != IvfHeaderLength
            || header[0] != (byte)'D' || header[1] != (byte)'K' || header[2] != (byte)'I' || header[3] != (byte)'F')
        {
            droppedBytes = length;
            return keyFrames;
        }

        int headerLength = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(6, 2));
        long position = Math.Max(IvfHeaderLength, headerLength);
        Av1SequenceHeader sequenceHeader = null;
        byte[] frameHeader = new byte[IvfFrameHeaderLength];

        while (keyFrames.Count < maximumFrames && length - position >= IvfFrameHeaderLength)
        {
            file.Position = position;
            file.ReadExactly(frameHeader);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(frameHeader.AsSpan(0, 4));
            long timestamp = BinaryPrimitives.ReadInt64LittleEndian(frameHeader.AsSpan(4, 8));
            if (size == 0 || size > length - position - IvfFrameHeaderLength || timestamp != keyFrames.Count) break;

            byte[] data = new byte[size];
            file.ReadExactly(data);
            try
            {
                Av1Bitstream.ReadUnits(data);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                break;
            }

            if (sequenceHeader == null
                && Av1Bitstream.TryReadSequenceHeader(data, out Av1SequenceHeader found, out _, out _))
            {
                sequenceHeader = found;
            }

            // The stream starts with a key frame that carries its sequence header; one that does not is no stream.
            if (sequenceHeader == null) break;

            keyFrames.Add(Av1Bitstream.IsKeyFrame(data, sequenceHeader));
            position += IvfFrameHeaderLength + size;
        }

        if (keyFrames.Count == 0) position = Math.Max(IvfHeaderLength, headerLength);

        droppedBytes = length - position;
        file.SetLength(position);
        Span<byte> count = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(count, (uint)keyFrames.Count);
        file.Position = IvfFrameCountOffset;
        file.Write(count);
        file.Flush();
        return keyFrames;
    }

    /// <summary>
    /// Keeps the whole pages of an Ogg file - each with its capture pattern and a checksum that matches - and cuts
    /// the file after the last.
    /// </summary>
    /// <param name="path">The Ogg file.</param>
    /// <param name="droppedBytes">How many bytes were cut off.</param>
    /// <returns>How many whole pages were kept.</returns>
    internal static int RepairOgg(string path, out long droppedBytes)
    {
        droppedBytes = 0;
        if (!File.Exists(path)) return 0;

        byte[] bytes = File.ReadAllBytes(path);
        int position = 0;
        int pages = 0;

        while (bytes.Length - position >= OggPageHeaderLength)
        {
            if (bytes[position] != (byte)'O' || bytes[position + 1] != (byte)'g' || bytes[position + 2] != (byte)'g'
                || bytes[position + 3] != (byte)'S' || bytes[position + 4] != 0)
            {
                break;
            }

            int segments = bytes[position + 26];
            if (bytes.Length - position < OggPageHeaderLength + segments) break;

            int payload = 0;
            for (int i = 0; i < segments; i++) payload += bytes[position + OggPageHeaderLength + i];

            int pageLength = OggPageHeaderLength + segments + payload;
            if (bytes.Length - position < pageLength) break;

            byte[] page = bytes.AsSpan(position, pageLength).ToArray();
            uint stated = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(22, 4));
            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(22, 4), 0);
            if (OggChecksum.Compute(page) != stated) break;

            position += pageLength;
            pages++;
        }

        droppedBytes = bytes.Length - position;
        if (droppedBytes > 0)
        {
            using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
            file.SetLength(position);
        }

        return pages;
    }
}
