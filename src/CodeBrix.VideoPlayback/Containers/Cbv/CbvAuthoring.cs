using System;
using System.Collections.Generic;
using System.IO;
using CodeBrix.VideoPlayback.Captions;
using CodeBrix.VideoPlayback.Chapters;
using CodeBrix.VideoPlayback.Codecs;
using CodeBrix.VideoPlayback.Containers.Ivf;
using CodeBrix.VideoPlayback.Containers.Ogg;
using CodeBrix.VideoPlayback.Decoding;
using CodeBrix.VideoPlayback.Sources;

namespace CodeBrix.VideoPlayback.Containers.Cbv;

/// <summary>
/// Builds a bespoke <c>.cbv</c> file out of the files an encoder produced: an IVF video stream, an Ogg audio
/// stream, caption files and a chapter file.
/// </summary>
/// <remarks>
/// <para>
/// This is the whole authoring path in one call. It reads the video's sequence header to build the codec
/// configuration record a player needs, reads the audio's setup headers to build its initialisation data,
/// works out every packet's timestamp, interleaves the two streams in presentation order, and writes the
/// index in front of the result.
/// </para>
/// <para>
/// It needs nothing installed. The IVF and Ogg files come from whatever encoder made them; everything after
/// that is this library.
/// </para>
/// <para>
/// A MASTER (Mode3) file adds a second IVF - the picture's alpha channel as a monochrome AV1 stream, declared
/// as an alpha-plane track - and may carry its audio as ready-made packets (a FLAC stream split into frames)
/// instead of an Ogg file. The muxer checks the alpha track against the picture and refuses a pair that is not
/// in lock step.
/// </para>
/// <para>
/// MEMORY. The inputs are read twice: once for every chunk's timing (no packet data is kept), and once more, front
/// to back, while the chunks are handed to the muxer in presentation order - which streams them to its temporary
/// file. Memory therefore holds one chunk at a time plus a few bytes of timing per chunk, whatever the length of
/// the recording. Packet audio supplied through <see cref="CbvPacketAudioInput.PacketSource" /> is read the same
/// way; packets added to <see cref="CbvPacketAudioInput.Packets" /> are, by their nature, already in memory.
/// </para>
/// </remarks>
public static class CbvAuthoring
{
    /// <summary>Writes a bespoke container from the request's inputs.</summary>
    /// <param name="request">What to put in the file and where to write it.</param>
    /// <returns>A summary of what was written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request" /> is null.</exception>
    /// <exception cref="ArgumentException">The request states no output path, or no inputs at all.</exception>
    /// <exception cref="VideoPlaybackException">An input file is malformed or carries something unsupported.</exception>
    public static CbvAuthoringResult Write(CbvAuthoringRequest request)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(request.OutputPath))
        {
            throw new ArgumentException("The request must state where to write the file.", nameof(request));
        }

        if (!string.IsNullOrWhiteSpace(request.AudioOggPath) && request.PacketAudio != null)
        {
            throw new ArgumentException(
                "The request supplies audio both as an Ogg file and as packets; a file carries one audio track.",
                nameof(request));
        }

        if (request.Silent && (!string.IsNullOrWhiteSpace(request.AudioOggPath) || request.PacketAudio != null))
        {
            throw new ArgumentException(
                "The request is flagged Silent and also supplies audio ("
                + (request.PacketAudio != null ? "PacketAudio" : "AudioOggPath '" + request.AudioOggPath + "'")
                + "); a silent file carries no sound. Clear Silent or drop the audio input.",
                nameof(request));
        }

        if (!string.IsNullOrWhiteSpace(request.AlphaIvfPath) && string.IsNullOrWhiteSpace(request.VideoIvfPath))
        {
            throw new ArgumentException(
                "The request supplies an alpha plane and no picture; the alpha plane is the alpha channel OF the "
                + "picture in VideoIvfPath.",
                nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.VideoIvfPath)
            && string.IsNullOrWhiteSpace(request.AudioOggPath)
            && request.PacketAudio == null)
        {
            throw new ArgumentException(
                "The request must supply video, audio, or both; a container with neither is not a media file.",
                nameof(request));
        }

        using CbvMuxer muxer = CbvMuxer.Create(request.OutputPath);
        muxer.Silent = request.Silent;

        int videoTrackId = 0;
        int alphaTrackId = 0;
        int audioTrackId = 0;
        int captionCues = 0;

        // PASS ONE: every track's timing (no packet data is kept) and its declaration, in the order the tracks have
        // always been declared - picture, alpha plane, sound.
        List<TrackTiming> tracks = new List<TrackTiming>();

        if (!string.IsNullOrWhiteSpace(request.VideoIvfPath))
        {
            TrackTiming timing = AddVideoTrack(muxer, request.VideoIvfPath, request.VideoName, CbvTrackFlags.None);
            videoTrackId = timing.TrackId;
            tracks.Add(timing);
        }

        if (!string.IsNullOrWhiteSpace(request.AlphaIvfPath))
        {
            TrackTiming timing = AddVideoTrack(muxer, request.AlphaIvfPath, null, CbvTrackFlags.AlphaPlane);
            alphaTrackId = timing.TrackId;
            tracks.Add(timing);
        }

        if (request.PacketAudio != null)
        {
            TrackTiming timing = AddPacketAudioTrack(muxer, request.PacketAudio, request);
            audioTrackId = timing.TrackId;
            tracks.Add(timing);
        }

        if (!string.IsNullOrWhiteSpace(request.AudioOggPath))
        {
            TrackTiming timing = AddAudioTrack(muxer, request.AudioOggPath, request);
            audioTrackId = timing.TrackId;
            tracks.Add(timing);
        }

        int captionTrackIndex = 0;
        foreach (CbvCaptionInput caption in request.Captions)
        {
            CaptionTrack track = CaptionFiles.ReadFile(
                caption.Path,
                captionTrackIndex++,
                caption.Language,
                caption.Name,
                caption.Flags);

            captionCues += track.CueCount;
            muxer.AddCaptionTrack(track);
        }

        if (!string.IsNullOrWhiteSpace(request.ChaptersPath))
        {
            muxer.AddChapters(FfMetadataChapters.ReadFile(request.ChaptersPath));
        }

        // PASS TWO: the chunks in presentation order (time, then track number), each read back from its input just
        // before the muxer takes it - so memory holds one chunk at a time, not the recording.
        WriteChunks(muxer, tracks);

        ushort version = muxer.FormatVersion;
        muxer.Complete();

        return new CbvAuthoringResult(
            request.OutputPath,
            new FileInfo(request.OutputPath).Length,
            videoTrackId,
            alphaTrackId,
            audioTrackId,
            videoTrackId != 0 ? CountOf(tracks, videoTrackId) : 0,
            alphaTrackId != 0 ? CountOf(tracks, alphaTrackId) : 0,
            audioTrackId != 0 ? CountOf(tracks, audioTrackId) : 0,
            request.Captions.Count,
            captionCues,
            version);
    }

    private static TrackTiming AddVideoTrack(CbvMuxer muxer, string ivfPath, string trackName, CbvTrackFlags flags)
    {
        List<ChunkTiming> frames = new List<ChunkTiming>();
        Av1SequenceHeader sequenceHeader = null;
        byte[] codecPrivate = null;
        int width;
        int height;
        TimeSpan timeBase;

        using (IvfReader video = new IvfReader(new FileMediaSource(ivfPath)))
        {
            if (!string.Equals(video.FourCharacterCode, "AV01", StringComparison.OrdinalIgnoreCase))
            {
                throw new VideoPlaybackException(
                    $"'{ivfPath}' is an IVF file carrying '{video.FourCharacterCode}'. This muxer writes "
                    + "AV1 video, whose four-character code is 'AV01'.");
            }

            while (video.TryReadFrame(out ReadOnlyMemory<byte> data, out TimeSpan timestamp, out _))
            {
                ReadOnlySpan<byte> frame = data.Span;
                if (codecPrivate == null
                    && Av1Bitstream.TryReadSequenceHeader(frame, out Av1SequenceHeader header, out int start, out int length))
                {
                    sequenceHeader = header;
                    codecPrivate = Av1Bitstream.BuildCodecConfigurationRecord(header, frame.Slice(start, length));
                }

                frames.Add(new ChunkTiming(timestamp, video.TimeBase, Av1Bitstream.IsKeyFrame(frame, sequenceHeader)));
            }

            width = video.Width;
            height = video.Height;
            timeBase = video.TimeBase;
        }

        if (codecPrivate == null)
        {
            throw new VideoPlaybackException(
                $"'{ivfPath}' carries no AV1 sequence header, so no codec configuration record can be "
                + "built for it. The first frame of an elementary stream must carry one.");
        }

        int trackId = muxer.AddVideoTrack(
            VideoCodecIds.Av1,
            codecPrivate,
            sequenceHeader.MaxFrameWidth,
            sequenceHeader.MaxFrameHeight,
            width > 0 ? width : sequenceHeader.MaxFrameWidth,
            height > 0 ? height : sequenceHeader.MaxFrameHeight,
            sequenceHeader.BitDepth,
            sequenceHeader.Layout,
            sequenceHeader.Color,
            null,
            timeBase,
            null,
            trackName,
            flags);

        return new TrackTiming(trackId, ivfPath, frames, () => new IvfChunkReader(ivfPath));
    }

    private static TrackTiming AddAudioTrack(CbvMuxer muxer, string oggPath, CbvAuthoringRequest request)
    {
        List<ChunkTiming> packets = new List<ChunkTiming>();
        int trackId;

        using (OggAudioStream audio = OggAudioStream.Open(oggPath))
        {
            while (audio.TryReadPacket(out OggAudioPacket packet))
            {
                packets.Add(new ChunkTiming(packet.Timestamp, packet.Duration, true));
            }

            TimeSpan codecDelay = audio.PreSkipSamples > 0 && audio.SampleRate > 0
                ? TimeSpan.FromTicks((long)audio.PreSkipSamples * TimeSpan.TicksPerSecond / audio.SampleRate)
                : TimeSpan.Zero;

            TimeSpan seekPreRoll = string.Equals(audio.CodecId, VideoCodecIds.Opus, StringComparison.Ordinal)
                ? TimeSpan.FromMilliseconds(80)
                : TimeSpan.Zero;

            trackId = muxer.AddAudioTrack(
                audio.CodecId,
                audio.CodecPrivate,
                audio.SampleRate,
                audio.Channels,
                audio.PreSkipSamples,
                audio.TrailingTrimSamples,
                codecDelay,
                seekPreRoll,
                request.AudioLanguage,
                request.AudioName);
        }

        return new TrackTiming(trackId, oggPath, packets, () => new OggChunkReader(oggPath));
    }

    private static TrackTiming AddPacketAudioTrack(CbvMuxer muxer, CbvPacketAudioInput audio, CbvAuthoringRequest request)
    {
        if (audio.PacketSource != null && audio.Packets.Count > 0)
        {
            throw new ArgumentException(
                "The request's packet audio supplies both Packets and a PacketSource; supply the packets one way.",
                nameof(request));
        }

        int trackId = muxer.AddAudioTrack(
            audio.CodecId,
            audio.CodecPrivate,
            audio.SampleRate,
            audio.Channels,
            language: request.AudioLanguage,
            name: request.AudioName);

        IEnumerable<CbvAudioPacket> source = audio.PacketSource ?? audio.Packets;
        List<ChunkTiming> packets = new List<ChunkTiming>();
        foreach (CbvAudioPacket packet in source)
        {
            packets.Add(new ChunkTiming(packet.Timestamp, packet.Duration, true));
        }

        return new TrackTiming(trackId, "the request's packet audio", packets, () => new PacketChunkReader(source));
    }

    private static int CountOf(List<TrackTiming> tracks, int trackId)
    {
        foreach (TrackTiming track in tracks)
        {
            if (track.TrackId == trackId) return track.Chunks.Count;
        }

        return 0;
    }

    // Writes every track's chunks in (timestamp, track number) order - the order the chunks have always been sorted
    // into. When every track's timestamps rise strictly, that order is a plain merge of the tracks in their own
    // order, so each input is read once more, front to back, a chunk at a time. A track whose timestamps do not
    // rise (which no encoder this library pairs with produces) falls back to reading every chunk into memory and
    // sorting, exactly as before.
    private static void WriteChunks(CbvMuxer muxer, List<TrackTiming> tracks)
    {
        bool rising = true;
        foreach (TrackTiming track in tracks)
        {
            for (int i = 1; i < track.Chunks.Count && rising; i++)
            {
                if (track.Chunks[i].Timestamp <= track.Chunks[i - 1].Timestamp) rising = false;
            }
        }

        List<ChunkReader> readers = new List<ChunkReader>();
        try
        {
            foreach (TrackTiming track in tracks) readers.Add(track.OpenReader());

            if (rising)
            {
                int[] next = new int[tracks.Count];
                while (true)
                {
                    int pick = -1;
                    for (int t = 0; t < tracks.Count; t++)
                    {
                        if (next[t] >= tracks[t].Chunks.Count) continue;
                        if (pick < 0) { pick = t; continue; }

                        TimeSpan candidate = tracks[t].Chunks[next[t]].Timestamp;
                        TimeSpan best = tracks[pick].Chunks[next[pick]].Timestamp;
                        if (candidate < best || (candidate == best && tracks[t].TrackId < tracks[pick].TrackId)) pick = t;
                    }

                    if (pick < 0) break;

                    TrackTiming track = tracks[pick];
                    ChunkTiming timing = track.Chunks[next[pick]++];
                    ReadOnlyMemory<byte> data = ReadMatching(readers[pick], track, timing);
                    muxer.WriteChunk(track.TrackId, data.Span, timing.Timestamp, timing.Duration, timing.IsKeyFrame);
                }

                return;
            }

            List<TimedChunk> chunks = new List<TimedChunk>();
            for (int t = 0; t < tracks.Count; t++)
            {
                foreach (ChunkTiming timing in tracks[t].Chunks)
                {
                    byte[] data = ReadMatching(readers[t], tracks[t], timing).ToArray();
                    chunks.Add(new TimedChunk(tracks[t].TrackId, data, timing.Timestamp, timing.Duration, timing.IsKeyFrame));
                }
            }

            chunks.Sort(CompareChunks);
            foreach (TimedChunk chunk in chunks)
            {
                muxer.WriteChunk(chunk.TrackId, chunk.Data, chunk.Timestamp, chunk.Duration, chunk.IsKeyFrame);
            }
        }
        finally
        {
            foreach (ChunkReader reader in readers) reader.Dispose();
        }
    }

    // Reads the next chunk of a track's input and checks it is the one the first pass saw.
    private static ReadOnlyMemory<byte> ReadMatching(ChunkReader reader, TrackTiming track, ChunkTiming expected)
    {
        if (!reader.TryRead(out ReadOnlyMemory<byte> data, out TimeSpan timestamp) || timestamp != expected.Timestamp)
        {
            throw new VideoPlaybackException(
                $"{Describe(track.Input)} changed while the file was being written: the second read did not return "
                + "the chunks the first read found.");
        }

        return data;
    }

    private static string Describe(string input) => input.StartsWith("the ", StringComparison.Ordinal) ? "The" + input.Substring(3) : "'" + input + "'";

    private static int CompareChunks(TimedChunk left, TimedChunk right)
    {
        int byTime = left.Timestamp.CompareTo(right.Timestamp);
        if (byTime != 0) return byTime;
        return left.TrackId.CompareTo(right.TrackId);
    }

    private readonly struct ChunkTiming
    {
        internal ChunkTiming(TimeSpan timestamp, TimeSpan duration, bool isKeyFrame)
        {
            Timestamp = timestamp;
            Duration = duration;
            IsKeyFrame = isKeyFrame;
        }

        internal TimeSpan Timestamp { get; }

        internal TimeSpan Duration { get; }

        internal bool IsKeyFrame { get; }
    }

    private sealed class TrackTiming
    {
        private readonly Func<ChunkReader> open;

        internal TrackTiming(int trackId, string input, List<ChunkTiming> chunks, Func<ChunkReader> open)
        {
            TrackId = trackId;
            Input = input;
            Chunks = chunks;
            this.open = open;
        }

        internal int TrackId { get; }

        internal string Input { get; }

        internal List<ChunkTiming> Chunks { get; }

        internal ChunkReader OpenReader() => open();
    }

    private abstract class ChunkReader : IDisposable
    {
        internal abstract bool TryRead(out ReadOnlyMemory<byte> data, out TimeSpan timestamp);

        public abstract void Dispose();
    }

    private sealed class IvfChunkReader : ChunkReader
    {
        private readonly IvfReader reader;

        internal IvfChunkReader(string path) => reader = new IvfReader(new FileMediaSource(path));

        internal override bool TryRead(out ReadOnlyMemory<byte> data, out TimeSpan timestamp) =>
            reader.TryReadFrame(out data, out timestamp, out _);

        public override void Dispose() => reader.Dispose();
    }

    private sealed class OggChunkReader : ChunkReader
    {
        private readonly OggAudioStream stream;

        internal OggChunkReader(string path) => stream = OggAudioStream.Open(path);

        internal override bool TryRead(out ReadOnlyMemory<byte> data, out TimeSpan timestamp)
        {
            if (stream.TryReadPacket(out OggAudioPacket packet))
            {
                data = packet.Data;
                timestamp = packet.Timestamp;
                return true;
            }

            data = default;
            timestamp = default;
            return false;
        }

        public override void Dispose() => stream.Dispose();
    }

    private sealed class PacketChunkReader : ChunkReader
    {
        private readonly IEnumerator<CbvAudioPacket> packets;

        internal PacketChunkReader(IEnumerable<CbvAudioPacket> source) => packets = source.GetEnumerator();

        internal override bool TryRead(out ReadOnlyMemory<byte> data, out TimeSpan timestamp)
        {
            if (packets.MoveNext())
            {
                data = packets.Current.Data;
                timestamp = packets.Current.Timestamp;
                return true;
            }

            data = default;
            timestamp = default;
            return false;
        }

        public override void Dispose() => packets.Dispose();
    }

    private readonly struct TimedChunk
    {
        internal TimedChunk(int trackId, byte[] data, TimeSpan timestamp, TimeSpan duration, bool isKeyFrame)
        {
            TrackId = trackId;
            Data = data;
            Timestamp = timestamp;
            Duration = duration;
            IsKeyFrame = isKeyFrame;
        }

        internal int TrackId { get; }

        internal byte[] Data { get; }

        internal TimeSpan Timestamp { get; }

        internal TimeSpan Duration { get; }

        internal bool IsKeyFrame { get; }
    }
}
