using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using CodeBrix.VideoPlayback.Containers.Ebml;
using Microsoft.Win32.SafeHandles;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// The live writer's packet journal: an append-only file of coded audio packets (Opus for Mode1, FLAC for the
/// Mode3 master) that survives the process dying. Every record carries its own checksum and is handed to the
/// operating system as soon as it is written, so a journal left behind by a crash reads back as every WHOLE packet
/// - a partly written last record, or garbage after it, ends the read.
/// </summary>
/// <remarks>
/// <para>
/// LAYOUT, little-endian. Header: <c>CBLJ</c>, a version byte (1), the codec identifier as a 16-bit length and
/// ASCII bytes, the sample rate and channel count as 32-bit integers, the codec-private data as a 32-bit length
/// and its bytes, then a CRC-32 of everything before it. Record: the packet's length (32-bit), its timestamp and
/// duration in .NET ticks (64-bit each), the number of sample frames it decodes to (32-bit), a CRC-32 of those 24
/// bytes and the packet, then the packet.
/// </para>
/// <para>
/// The packets are exactly what the file-fed passes hand the muxers in memory; the journal only keeps them on disk
/// in the meantime, so a finished recording and a recovered one are muxed from the same input as a file-fed run.
/// </para>
/// </remarks>
internal sealed class LivePacketJournal : IDisposable
{
    private const byte Version = 1;
    private const int RecordHeaderLength = 28;
    private static readonly byte[] Magic = System.Text.Encoding.ASCII.GetBytes("CBLJ");

    private readonly FileStream file;

    private LivePacketJournal(FileStream file)
    {
        this.file = file;
    }

    /// <summary>Creates a journal and writes its header.</summary>
    /// <param name="path">The file to create, overwriting anything there.</param>
    /// <param name="codecId">The codec identifier, such as <c>opus</c> or <c>flac</c>.</param>
    /// <param name="sampleRate">The track's sample rate.</param>
    /// <param name="channels">The track's channel count.</param>
    /// <param name="codecPrivate">The codec-private data as it stands now.</param>
    /// <returns>The journal, ready for packets.</returns>
    internal static LivePacketJournal Create(
        string path,
        string codecId,
        int sampleRate,
        int channels,
        ReadOnlySpan<byte> codecPrivate)
    {
        byte[] id = System.Text.Encoding.ASCII.GetBytes(codecId);
        byte[] header = new byte[4 + 1 + 2 + id.Length + 4 + 4 + 4 + codecPrivate.Length + 4];
        int offset = 0;
        Magic.CopyTo(header, offset);
        offset += 4;
        header[offset++] = Version;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(offset, 2), (ushort)id.Length);
        offset += 2;
        id.CopyTo(header, offset);
        offset += id.Length;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(offset, 4), sampleRate);
        offset += 4;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(offset, 4), channels);
        offset += 4;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(offset, 4), codecPrivate.Length);
        offset += 4;
        codecPrivate.CopyTo(header.AsSpan(offset));
        offset += codecPrivate.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(offset, 4), EbmlCrc32.Compute(header.AsSpan(0, offset)));

        FileStream file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        try
        {
            file.Write(header);
            file.Flush();
            return new LivePacketJournal(file);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>How many packets have been appended.</summary>
    internal long Packets { get; private set; }

    /// <summary>Appends one packet and hands it to the operating system.</summary>
    /// <param name="data">The packet.</param>
    /// <param name="timestamp">Its timestamp.</param>
    /// <param name="duration">Its duration.</param>
    /// <param name="sampleCount">The sample frames it decodes to.</param>
    internal void Append(ReadOnlySpan<byte> data, TimeSpan timestamp, TimeSpan duration, int sampleCount)
    {
        Span<byte> head = stackalloc byte[RecordHeaderLength];
        BinaryPrimitives.WriteInt32LittleEndian(head.Slice(0, 4), data.Length);
        BinaryPrimitives.WriteInt64LittleEndian(head.Slice(4, 8), timestamp.Ticks);
        BinaryPrimitives.WriteInt64LittleEndian(head.Slice(12, 8), duration.Ticks);
        BinaryPrimitives.WriteInt32LittleEndian(head.Slice(20, 4), sampleCount);
        uint crc = EbmlCrc32.Finish(EbmlCrc32.Continue(EbmlCrc32.Continue(EbmlCrc32.InitialValue, head.Slice(0, 24)), data));
        BinaryPrimitives.WriteUInt32LittleEndian(head.Slice(24, 4), crc);
        file.Write(head);
        file.Write(data);
        file.Flush();
        Packets++;
    }

    /// <summary>Closes the file.</summary>
    public void Dispose() => file.Dispose();

    /// <summary>Reads a journal back: its header, and every whole packet up to the first that is not.</summary>
    /// <param name="path">The journal.</param>
    /// <param name="contents">What it holds, or null when not even its header is whole.</param>
    /// <returns>True when the header was whole.</returns>
    /// <remarks>
    /// The journal is streamed, not loaded: every record's checksum is verified as it goes by, and only each
    /// packet's position, length and timing are kept - <see cref="Packet.Data" /> reads the bytes back on demand.
    /// </remarks>
    internal static bool TryRead(string path, out Contents contents)
    {
        contents = null;
        if (!File.Exists(path)) return false;

        using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        long fileLength = file.Length;

        byte[] start = new byte[4 + 1 + 2];
        if (!ReadExactly(file, start) || !start.AsSpan(0, 4).SequenceEqual(Magic) || start[4] != Version) return false;
        int idLength = BinaryPrimitives.ReadUInt16LittleEndian(start.AsSpan(5, 2));
        if (fileLength < start.Length + idLength + 12) return false;

        byte[] fixedPart = new byte[idLength + 12];
        if (!ReadExactly(file, fixedPart)) return false;
        string codecId = System.Text.Encoding.ASCII.GetString(fixedPart, 0, idLength);
        int sampleRate = BinaryPrimitives.ReadInt32LittleEndian(fixedPart.AsSpan(idLength, 4));
        int channels = BinaryPrimitives.ReadInt32LittleEndian(fixedPart.AsSpan(idLength + 4, 4));
        int privateLength = BinaryPrimitives.ReadInt32LittleEndian(fixedPart.AsSpan(idLength + 8, 4));
        long offset = start.Length + fixedPart.Length;
        if (privateLength < 0 || fileLength < offset + privateLength + 4) return false;

        byte[] codecPrivate = new byte[privateLength];
        byte[] crcBytes = new byte[4];
        if (!ReadExactly(file, codecPrivate) || !ReadExactly(file, crcBytes)) return false;
        uint headerCrc = EbmlCrc32.Continue(EbmlCrc32.InitialValue, start);
        headerCrc = EbmlCrc32.Continue(headerCrc, fixedPart);
        headerCrc = EbmlCrc32.Finish(EbmlCrc32.Continue(headerCrc, codecPrivate));
        if (BinaryPrimitives.ReadUInt32LittleEndian(crcBytes) != headerCrc) return false;
        offset += privateLength + 4;

        Contents read = new Contents(codecId, sampleRate, channels, codecPrivate);
        byte[] head = new byte[RecordHeaderLength];
        byte[] buffer = new byte[4096];

        while (fileLength - offset >= RecordHeaderLength)
        {
            if (!ReadExactly(file, head)) break;
            int length = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(0, 4));
            if (length <= 0 || length > fileLength - offset - RecordHeaderLength) break;

            if (buffer.Length < length) buffer = new byte[Math.Max(length, buffer.Length * 2)];
            Span<byte> data = buffer.AsSpan(0, length);
            if (!ReadExactly(file, data)) break;
            uint crc = EbmlCrc32.Finish(EbmlCrc32.Continue(EbmlCrc32.Continue(EbmlCrc32.InitialValue, head.AsSpan(0, 24)), data));
            if (crc != BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(24, 4))) break;

            read.Packets.Add(new Packet(
                path,
                offset + RecordHeaderLength,
                length,
                TimeSpan.FromTicks(BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(4, 8))),
                TimeSpan.FromTicks(BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(12, 8))),
                BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(20, 4))));
            offset += RecordHeaderLength + length;
        }

        read.WholeLength = offset;
        read.DroppedBytes = fileLength - offset;
        contents = read;
        return true;
    }

    /// <summary>Opens a journal for reading packets back with <see cref="Packet.ReadData(SafeFileHandle)" />.</summary>
    /// <param name="path">The journal.</param>
    /// <returns>A read-only handle; the caller disposes it.</returns>
    internal static SafeFileHandle OpenForReading(string path) =>
        File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static bool ReadExactly(Stream stream, Span<byte> destination)
    {
        int total = 0;
        while (total < destination.Length)
        {
            int read = stream.Read(destination.Slice(total));
            if (read == 0) return false;
            total += read;
        }

        return true;
    }

    /// <summary>One packet read back from a journal: where it is, and its timing. The bytes stay in the file.</summary>
    internal sealed class Packet
    {
        private readonly string path;
        private readonly long dataOffset;

        internal Packet(string path, long dataOffset, int length, TimeSpan timestamp, TimeSpan duration, int sampleCount)
        {
            this.path = path;
            this.dataOffset = dataOffset;
            Length = length;
            Timestamp = timestamp;
            Duration = duration;
            SampleCount = sampleCount;
        }

        /// <summary>The packet, read back from the journal on each access.</summary>
        internal byte[] Data
        {
            get
            {
                using SafeFileHandle handle = OpenForReading(path);
                return ReadData(handle);
            }
        }

        /// <summary>The packet's length in bytes.</summary>
        internal int Length { get; }

        /// <summary>Its timestamp.</summary>
        internal TimeSpan Timestamp { get; }

        /// <summary>Its duration.</summary>
        internal TimeSpan Duration { get; }

        /// <summary>The sample frames it decodes to.</summary>
        internal int SampleCount { get; }

        /// <summary>Reads the packet through an open journal handle.</summary>
        /// <param name="handle">A handle from <see cref="OpenForReading" /> on this packet's journal.</param>
        /// <returns>A fresh copy of the packet.</returns>
        /// <exception cref="IOException">The journal is shorter than when it was read.</exception>
        internal byte[] ReadData(SafeFileHandle handle)
        {
            byte[] data = new byte[Length];
            int total = 0;
            while (total < data.Length)
            {
                int read = RandomAccess.Read(handle, data.AsSpan(total), dataOffset + total);
                if (read == 0) throw new IOException("The packet journal '" + path + "' is shorter than when it was read.");
                total += read;
            }

            return data;
        }
    }

    /// <summary>What a journal holds.</summary>
    internal sealed class Contents
    {
        internal Contents(string codecId, int sampleRate, int channels, byte[] codecPrivate)
        {
            CodecId = codecId;
            SampleRate = sampleRate;
            Channels = channels;
            CodecPrivate = codecPrivate;
        }

        /// <summary>The codec identifier.</summary>
        internal string CodecId { get; }

        /// <summary>The sample rate.</summary>
        internal int SampleRate { get; }

        /// <summary>The channel count.</summary>
        internal int Channels { get; }

        /// <summary>The codec-private data the journal was created with.</summary>
        internal byte[] CodecPrivate { get; }

        /// <summary>Every whole packet, in order.</summary>
        internal List<Packet> Packets { get; } = new List<Packet>();

        /// <summary>The length of the journal's whole part.</summary>
        internal long WholeLength { get; set; }

        /// <summary>The bytes after the whole part - a partly written record, or garbage.</summary>
        internal long DroppedBytes { get; set; }

        /// <summary>The sample frames every whole packet decodes to, together.</summary>
        internal long TotalSamples
        {
            get
            {
                long total = 0;
                foreach (Packet packet in Packets) total += packet.SampleCount;
                return total;
            }
        }
    }
}
