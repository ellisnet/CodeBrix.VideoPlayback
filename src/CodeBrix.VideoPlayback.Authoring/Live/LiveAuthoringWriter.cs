using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using CodeBrix.VideoPlayback.Authoring.Captions;
using CodeBrix.VideoPlayback.Authoring.Commands;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoPlayback.Authoring.Internal;
using CodeBrix.VideoPlayback.Containers;
using CodeBrix.VideoPlayback.Containers.Cbv;
using CodeBrix.VideoPlayback.Containers.Matroska;
using CodeBrix.VideoPlayback.Containers.Ogg;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;
using Microsoft.Win32.SafeHandles;
using ContainerCodecIds = CodeBrix.VideoPlayback.Decoding.VideoCodecIds; // the container's codec ids (the encoder contract has its own VideoCodecIds)

namespace CodeBrix.VideoPlayback.Authoring.Live;

/// <summary>
/// Writes a CodeBrix Video file - Mode1 (WebM profile, AV1 + Opus), Mode2 (bespoke <c>.cbv</c>, AV1 + Vorbis) or
/// Mode3 (master <c>.cbvmaster</c>, AV1 + FLAC, or silent) - from frames and samples pushed into it LIVE, for
/// example from a webcam and its microphone.
/// </summary>
/// <remarks>
/// <para>
/// THE SHAPE is a video-processing engine's standard writer's: create it from a request,
/// <see cref="WriteFrame" /> one I420 frame at a time in presentation order, <see cref="WriteAudio" /> interleaved
/// float samples in as many calls as you like, then <see cref="Finish" />, which completes the file and returns the
/// result, and dispose it. Frame N is at <c>FrameRate.TimestampOf(N)</c> - a CONSTANT frame rate; the frames' own
/// timestamps are not used. The sound starts with the first frame and its samples are laid end to end. Feed
/// pictures and sound roughly in step; the containers interleave them when the file is finished.
/// </para>
/// <para>
/// NO ENGINE. The live writer needs no registered video-processing engine and no ffmpeg: nothing is decoded, and
/// everything is encoded in process by the same encoder packages, under the same flavour rules, as the file-fed
/// in-process passes of <see cref="CbvAuthor" /> - the same AV1 colour and alpha passes, the same Opus, Vorbis and
/// FLAC passes, the same muxers and the same streamable-profile check.
/// </para>
/// <para>
/// REAL TIME. The picture is encoded with the AV1 encoder's real-time usage at a fast speed by default
/// (<see cref="LiveVideoSettings" />). <see cref="Status" /> says how long the writing takes against the frames'
/// own duration, and <see cref="LiveAuthoringRequest.RealTimeStatusChanged" /> is called when encoding falls
/// behind real time and when it catches up. The writer never drops a frame; that decision is the caller's.
/// </para>
/// <para>
/// CRASH RECOVERY. While the recording runs, its picture, alpha plane and sound go to intermediate files - an AV1
/// IVF per video stream, an Ogg Vorbis file or an append-only packet journal (Opus, FLAC) for the sound - beside a
/// small recording file (<see cref="RecordingPath" />). Every frame and every packet is handed to the operating
/// system as it is written. If the process dies, they stay behind, and <see cref="Recover" /> completes the file
/// from every whole frame and packet they hold. <see cref="Dispose" /> WITHOUT <see cref="Finish" /> abandons the
/// recording and deletes its files, exactly as a standard writer abandons its output. After a failure - a write
/// or <see cref="Finish" /> that threw - the files are KEPT, so the recording can still be recovered.
/// </para>
/// <para>
/// THREADS. Calls are serialized: a camera thread may call <see cref="WriteFrame" /> while a microphone thread
/// calls <see cref="WriteAudio" />, and each waits for the other.
/// </para>
/// </remarks>
public sealed class LiveAuthoringWriter : IDisposable
{
    /// <summary>What the passes' settings lines name the frames they read.</summary>
    internal const string LiveFramesInput = "live frames";

    /// <summary>What the audio pass's settings line names the samples it reads.</summary>
    internal const string LiveAudioInput = "live audio";

    /// <summary>What the crop note advises for a live recording.</summary>
    internal const string LiveCropAdvice = "Hand the writer frames of even size to keep every pixel.";

    /// <summary>
    /// Lets a test supply the clock the writer measures its processing time with, for the flow it runs in only;
    /// read when a writer is created. Null - the default - is a stopwatch.
    /// </summary>
    internal static readonly AsyncLocal<Func<TimeSpan>> ClockOverride = new AsyncLocal<Func<TimeSpan>>();

    private const string OpusSound = "opus";
    private const string VorbisSound = "vorbis";
    private const string FlacSound = "flac";

    private readonly object gate = new object();
    private readonly LiveRecording recording;
    private readonly LiveAuthoringRequest request;
    private readonly VideoAuthoringRequest authoring;
    private readonly Action<LiveAuthoringStatus> realTimeStatusChanged;
    private readonly Func<TimeSpan> clock;
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private readonly RealTimeMeter meter;
    private readonly List<string> notes = new List<string>();
    private readonly Queue<VideoPlane> pendingAlpha = new Queue<VideoPlane>();
    private readonly string sound;

    private ColourPassEncoder colour;
    private AlphaPassEncoder alpha;
    private byte[] opaqueAlpha;
    private int firstFrameDepth;
    private OpusPassEncoder opus;
    private FlacPassEncoder flac;
    private VorbisPassEncoder vorbis;
    private LivePacketJournal journal;
    private long audioFrames;
    private bool failed;
    private bool disposed;
    private LiveAuthoringResult result;

    /// <summary>
    /// Checks a request against the flavour's rules, creates the recording file and the intermediates, and starts
    /// the encoders.
    /// </summary>
    /// <param name="request">What to write and how; the writer takes its own copy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="request" /> is null.</exception>
    /// <exception cref="VideoAuthoringException">
    /// The request breaks a rule (the message names it), an unfinished recording for the same output is already
    /// there (recover it or delete it first), or an encoder could not be started.
    /// </exception>
    public LiveAuthoringWriter(LiveAuthoringRequest request)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));

        Check(request);
        string recordingPath = LiveRecording.PathFor(request.OutputPath, request.TemporaryFolder);
        Directory.CreateDirectory(Path.GetDirectoryName(recordingPath));
        string outputFolder = Path.GetDirectoryName(Path.GetFullPath(request.OutputPath));
        if (!string.IsNullOrEmpty(outputFolder)) Directory.CreateDirectory(outputFolder);

        if (File.Exists(recordingPath))
        {
            throw new VideoAuthoringException(
                "An unfinished live recording for '" + request.OutputPath + "' is already at '" + recordingPath
                + "'. Complete it with LiveAuthoringWriter.Recover(\"" + recordingPath + "\"), or delete it and the "
                + "'.live.' files beside it, before starting another.");
        }

        // The writer's own copy: the recording file round-trips everything the request says, so the copy is the
        // request the recording will be recovered with.
        recording = LiveRecording.For(request);
        recording.Save();
        try
        {
            recording = LiveRecording.Load(recording.Path);
            this.request = recording.Request;
            authoring = ToAuthoringRequest(this.request, recording.Folder);
            realTimeStatusChanged = request.RealTimeStatusChanged;
            clock = ClockOverride.Value ?? StopwatchClock();

            if (this.request.Flavour != VideoAuthoringFlavour.Master)
            {
                recording.AlphaState = LiveRecording.AlphaNone;
                recording.Save();
            }

            sound = SoundOf(authoring);
            StartSound();

            AuthoringRules.NoteTitleWithoutField(authoring, notes);
            if (this.request.Flavour == VideoAuthoringFlavour.Master) AuthoringRules.NoteMasterExtension(authoring, notes);
            string crop = InProcessAuthoring.DescribeCrop(this.request.Width, this.request.Height, LiveCropAdvice);
            if (crop != null) notes.Add(crop);
            NoteResampledOpus(authoring, sound, notes);

            TimeSpan frameDuration = this.request.FrameRate.FrameDuration;
            meter = new RealTimeMeter(frameDuration, WindowFramesFor(this.request.RealTimeWindow, frameDuration));
        }
        catch
        {
            StopEncoders();
            DeleteRecording(recording);
            throw;
        }
    }

    /// <summary>The writer's own copy of the request it was created from.</summary>
    public LiveAuthoringRequest Request => request;

    /// <summary>
    /// The recording file - the small text file beside the intermediates that describes them. While the recording
    /// runs, and after a failure, it is what <see cref="Recover" /> takes.
    /// </summary>
    public string RecordingPath => recording.Path;

    /// <summary>The number of video frames accepted so far.</summary>
    public long FramesWritten
    {
        get
        {
            lock (gate) return colour?.Frames ?? 0;
        }
    }

    /// <summary>The number of audio frames (one sample per channel) accepted so far.</summary>
    public long AudioFramesWritten
    {
        get
        {
            lock (gate) return audioFrames;
        }
    }

    /// <summary>How much has been written and whether encoding is keeping up with real time - a snapshot.</summary>
    public LiveAuthoringStatus Status
    {
        get
        {
            lock (gate) return Snapshot();
        }
    }

    /// <summary>
    /// The recording file a request's recording uses - to check, before starting, whether an earlier recording of
    /// the same output was left unfinished.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <returns>The path; the file is there only while a recording is unfinished.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request" /> is null.</exception>
    /// <exception cref="VideoAuthoringException">The request states no output path.</exception>
    public static string RecordingPathFor(LiveAuthoringRequest request)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(request.OutputPath))
        {
            throw new VideoAuthoringException("The request states no output path to write to.");
        }

        return LiveRecording.PathFor(request.OutputPath, request.TemporaryFolder);
    }

    /// <summary>
    /// Every unfinished live recording in a folder - what to hand <see cref="Recover" /> at start-up after a crash.
    /// </summary>
    /// <param name="folder">The folder the recordings' intermediates were written to.</param>
    /// <returns>The recording files, in name order; empty when there are none or the folder does not exist.</returns>
    public static IReadOnlyList<string> FindUnfinishedRecordings(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return Array.Empty<string>();

        string[] files = Directory.GetFiles(folder, "*" + LiveRecording.Extension);
        Array.Sort(files, StringComparer.Ordinal);
        return files;
    }

    /// <summary>Adds the next video frame.</summary>
    /// <param name="frame">
    /// An I420 frame of the request's size, 8-bit (or 10-bit for a 10-bit master). Its timestamp and index are not
    /// used. A master may take its alpha from the frame's alpha plane. Its memory may be reused as soon as this
    /// returns.
    /// </param>
    /// <exception cref="ArgumentException">The frame is empty, not I420, of another size, or of a depth not taken.</exception>
    /// <exception cref="InvalidOperationException">The recording has been finished, or failed earlier.</exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    /// <exception cref="VideoAuthoringException">
    /// The frame could not be encoded or written. The recording so far is kept for <see cref="Recover" />.
    /// </exception>
    public void WriteFrame(in VideoFrameData frame)
    {
        lock (gate)
        {
            ThrowUnlessRecording();
            CheckFrame(frame);

            TimeSpan start = clock();
            long index = colour?.Frames ?? 0;
            try
            {
                if (colour == null) StartPicture(frame);
                colour.Write(frame);
                if (alpha != null) FeedAlpha(frame, index);
            }
            catch (Exception ex)
            {
                throw Fail(ex, "writing frame " + index.ToString(CultureInfo.InvariantCulture));
            }

            if (meter.AddFrame(clock() - start)) realTimeStatusChanged?.Invoke(Snapshot());
        }
    }

    /// <summary>Adds sound.</summary>
    /// <param name="interleaved">
    /// Interleaved float samples in [-1, 1] at the request's <c>Audio.SampleRateHz</c> and <c>Audio.Channels</c>;
    /// the length must be a multiple of the channel count.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// The request has no sound (<c>Audio.Include</c> false, or a silent master), or the recording has been
    /// finished or failed earlier.
    /// </exception>
    /// <exception cref="ArgumentException">The length is not a multiple of the channel count.</exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    /// <exception cref="VideoAuthoringException">
    /// The sound could not be encoded or written. The recording so far is kept for <see cref="Recover" />.
    /// </exception>
    public void WriteAudio(ReadOnlySpan<float> interleaved)
    {
        lock (gate)
        {
            ThrowUnlessRecording();
            if (sound == null)
            {
                throw new InvalidOperationException(
                    "The request has no sound - " + (request.Audio.Silent ? "Audio.Silent is set" : "Audio.Include is false")
                    + " - so the writer takes no samples.");
            }

            int channels = request.Audio.Channels;
            if (interleaved.Length % channels != 0)
            {
                throw new ArgumentException(
                    "The samples are interleaved in " + channels.ToString(CultureInfo.InvariantCulture)
                    + " channel(s), so their count must be a multiple of that; it is "
                    + interleaved.Length.ToString(CultureInfo.InvariantCulture) + ".",
                    nameof(interleaved));
            }

            if (interleaved.IsEmpty) return;

            TimeSpan start = clock();
            try
            {
                if (opus != null) opus.Write(interleaved);
                else if (flac != null) flac.Write(interleaved);
                else vorbis.Write(interleaved);
            }
            catch (Exception ex)
            {
                throw Fail(ex, "writing sound");
            }

            audioFrames += interleaved.Length / channels;
            meter.AddAudio(clock() - start);
        }
    }

    /// <summary>
    /// Flushes the encoders, completes the intermediates, muxes the file, deletes the intermediates and the
    /// recording file, and checks the file against the streamable profile. Call it once; a second call returns
    /// the same result.
    /// </summary>
    /// <returns>The file, the passes that made it, the profile report, the notes and the recording's figures.</returns>
    /// <exception cref="InvalidOperationException">
    /// No frame was written, no sound was written to a recording with sound (write some - silence will do - or
    /// author with <c>Audio.Include = false</c>), or the recording failed earlier. Nothing is changed: the writer
    /// is still recording in the first two cases.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    /// <exception cref="VideoAuthoringException">
    /// The file could not be completed - the recording is then KEPT for <see cref="Recover" /> and any partly
    /// written output deleted - or it was written but does not pass the streamable profile and the request asked
    /// to be told so (the file is then left where it is, as <see cref="CbvAuthor.Write" /> leaves it).
    /// </exception>
    public LiveAuthoringResult Finish()
    {
        lock (gate)
        {
            if (result != null) return result;
            ThrowUnlessRecording();

            if (colour == null || colour.Frames == 0) throw new InvalidOperationException("No frame was written.");
            if (sound != null && audioFrames == 0)
            {
                throw new InvalidOperationException(
                    "No sound was written, and the request asks for sound. Write the sound (silence will do), or "
                    + "author with Audio.Include = false for a recording without it.");
            }

            VideoAuthoringResult file;
            try
            {
                List<AuthoringCommand> commands = new List<AuthoringCommand>(4);
                colour.Complete();
                VideoPassResult picture = PictureResult(colour.KeyFrames, colour.Widened, colour.Fill);
                AuthoringRules.NoteWidenedPicture(authoring, picture, notes);
                AddVideoCommand(authoring, recording, picture, commands);

                if (alpha != null)
                {
                    DrainPendingAlpha();
                    alpha.Complete();
                    InProcessAuthoring.RequireLockStep(colour.KeyFrames, alpha.Frames, alpha.KeyFrames);
                    AddAlphaCommand(authoring, recording, picture, LiveFramesInput, commands);
                }
                else if (recording.AlphaState == LiveRecording.AlphaOpaque)
                {
                    EncodeOpaqueAlpha(request, authoring, recording, picture, commands);
                }

                int trailingTrim = 0;
                byte[] flacHeader = null;
                if (opus != null)
                {
                    opus.Complete();
                    trailingTrim = opus.TrailingTrimSamples;
                }
                else if (flac != null)
                {
                    flacHeader = flac.Complete();
                }
                else
                {
                    vorbis?.Complete();
                }

                journal?.Dispose();
                journal = null;
                AddAudioCommand(authoring, recording, sound, commands);

                file = CompleteFile(recording, authoring, sound, trailingTrim, flacHeader, commands, notes, elapsed.Elapsed);
            }
            catch (Exception ex)
            {
                throw Fail(ex, "finishing the file");
            }

            result = new LiveAuthoringResult(file, Snapshot(), false);
            ThrowIfProfileFails(authoring, file);
            return result;
        }
    }

    /// <summary>
    /// Completes a file from the intermediates a live recording left behind - after the process died, or after a
    /// write or <see cref="Finish" /> failed - exactly as <see cref="Finish" /> would have, from every WHOLE frame
    /// and audio packet they hold: a partly written last frame, page or packet is cut off.
    /// </summary>
    /// <param name="recordingPath">
    /// The recording file (<see cref="RecordingPath" />; <see cref="FindUnfinishedRecordings" /> lists them).
    /// </param>
    /// <returns>The file, with <see cref="LiveAuthoringResult.Recovered" /> true and a note saying what was kept.</returns>
    /// <exception cref="ArgumentException"><paramref name="recordingPath" /> is null or blank.</exception>
    /// <exception cref="VideoAuthoringException">
    /// There is no recording there, it is damaged, it holds no whole frame, a caption or chapter file it names is
    /// gone, or the file could not be written (the intermediates are then left as they are). A file that was written
    /// but does not pass the streamable profile throws as <see cref="Finish" /> does.
    /// </exception>
    /// <remarks>
    /// No engine is needed. A master whose alpha plane is made fully opaque (<c>Video.Alpha = Include</c> on frames
    /// without one) gets that plane encoded here. A sound intermediate with no whole packet yields a file without
    /// sound, and the notes say so. The timing figures of the result's status are zero.
    /// </remarks>
    public static LiveAuthoringResult Recover(string recordingPath)
    {
        if (string.IsNullOrWhiteSpace(recordingPath))
        {
            throw new ArgumentException("A recording file is required.", nameof(recordingPath));
        }

        if (!File.Exists(recordingPath))
        {
            throw new VideoAuthoringException("There is no live recording at '" + recordingPath + "'.");
        }

        Stopwatch clock = Stopwatch.StartNew();
        LiveRecording recording = LiveRecording.Load(recordingPath);
        LiveAuthoringRequest request = recording.Request;
        VideoAuthoringRequest authoring = ToAuthoringRequest(request, recording.Folder);
        AuthoringRules.Validate(authoring, true, false);
        if (authoring.Flavour == VideoAuthoringFlavour.WebMProfile) AuthoringRules.RefuseInProcessWebMSound(authoring);

        List<string> notes = new List<string>();
        List<AuthoringCommand> commands = new List<AuthoringCommand>(4);
        AuthoringRules.NoteTitleWithoutField(authoring, notes);
        if (request.Flavour == VideoAuthoringFlavour.Master) AuthoringRules.NoteMasterExtension(authoring, notes);
        string crop = InProcessAuthoring.DescribeCrop(request.Width, request.Height, LiveCropAdvice);
        if (crop != null) notes.Add(crop);

        // THE PICTURE, and the alpha plane in lock step with it: both cut to the frames they both hold whole.
        List<bool> keys = LiveIntermediateRepair.RepairIvf(recording.VideoPath, long.MaxValue, out long droppedBytes);
        string alphaState = recording.AlphaState;
        List<bool> alphaKeys = null;
        if (alphaState == LiveRecording.AlphaFromFrames)
        {
            alphaKeys = LiveIntermediateRepair.RepairIvf(recording.AlphaPath, keys.Count, out long droppedAlpha);
            droppedBytes += droppedAlpha;
            if (alphaKeys.Count < keys.Count)
            {
                keys = LiveIntermediateRepair.RepairIvf(recording.VideoPath, alphaKeys.Count, out long droppedMore);
                droppedBytes += droppedMore;
            }
        }

        if (keys.Count == 0)
        {
            throw new VideoAuthoringException(
                "The live recording '" + recordingPath + "' holds no whole frame of picture, so there is nothing to "
                + "recover. Delete it and the '.live.' files beside it.");
        }

        if (alphaKeys != null) InProcessAuthoring.RequireLockStep(keys, alphaKeys.Count, alphaKeys);

        bool alphaFromFrames = alphaState == LiveRecording.AlphaFromFrames;
        VideoPassResult picture = PictureResult(
            request, keys, alphaFromFrames && request.Video.FillTransparentPixels, alphaFromFrames);
        AddVideoCommand(authoring, recording, picture, commands);
        if (alphaKeys != null)
        {
            AddAlphaCommand(authoring, recording, picture, LiveFramesInput, commands);
        }
        else if (alphaState == LiveRecording.AlphaOpaque)
        {
            EncodeOpaqueAlpha(request, authoring, recording, picture, commands);
        }
        else if (request.Flavour == VideoAuthoringFlavour.Master && request.Video.Alpha == AuthoringAlphaMode.Auto)
        {
            AuthoringRules.ResolveAlpha(AuthoringAlphaMode.Auto, false, true, LiveFramesInput, FirstFrameWithoutAlpha, notes);
        }

        // THE SOUND: every whole packet or page; none at all makes a file without sound.
        string sound = SoundOf(authoring);
        byte[] flacHeader = null;
        long audioFrames = 0;
        long packets = 0;
        if (sound == OpusSound || sound == FlacSound)
        {
            bool whole = LivePacketJournal.TryRead(recording.JournalPath, out LivePacketJournal.Contents contents);
            if (whole) droppedBytes += contents.DroppedBytes;
            packets = whole ? contents.Packets.Count : 0;

            if (packets > 0 && sound == FlacSound)
            {
                flacHeader = FlacHeaderFor(contents, request.Audio.FlacBitDepth);
                audioFrames = contents.TotalSamples;
            }
            else if (packets > 0)
            {
                TimeSpan end = contents.Packets[contents.Packets.Count - 1].Timestamp
                    + contents.Packets[contents.Packets.Count - 1].Duration;
                audioFrames = (long)Math.Round(end.TotalSeconds * request.Audio.SampleRateHz);
            }
        }
        else if (sound == VorbisSound)
        {
            LiveIntermediateRepair.RepairOgg(recording.OggPath, out long droppedOgg);
            droppedBytes += droppedOgg;
            packets = CountVorbisPackets(recording.OggPath, out TimeSpan duration);
            audioFrames = (long)Math.Round(duration.TotalSeconds * request.Audio.SampleRateHz);
        }

        if (sound != null && packets == 0)
        {
            notes.Add(
                "the recording's sound held no whole packet, so the file was written WITHOUT sound (no audio track).");
            authoring.Audio.Include = false;
            sound = null;
        }

        AddAudioCommand(authoring, recording, sound, commands);

        TimeSpan picturedDuration = request.FrameRate.TimestampOf(keys.Count);
        notes.Add(
            "this file was RECOVERED from the unfinished live recording '" + recordingPath + "': "
            + keys.Count.ToString(CultureInfo.InvariantCulture) + " whole frame(s) ("
            + picturedDuration.ToString("c", CultureInfo.InvariantCulture) + ") of picture"
            + (alphaKeys != null ? " and of alpha plane" : string.Empty)
            + (sound != null ? " and " + packets.ToString(CultureInfo.InvariantCulture) + " whole audio packet(s)" : string.Empty)
            + " were kept" + (droppedBytes > 0
                ? ", and " + droppedBytes.ToString(CultureInfo.InvariantCulture) + " byte(s) of partly written tail were cut off."
                : "; nothing was cut off."));

        VideoAuthoringResult file = CompleteFile(recording, authoring, sound, 0, flacHeader, commands, notes, clock.Elapsed);

        TimeSpan frameDuration = request.FrameRate.FrameDuration;
        LiveAuthoringStatus status = new LiveAuthoringStatus(
            keys.Count,
            audioFrames,
            frameDuration,
            picturedDuration,
            sound != null ? TimeSpan.FromTicks(audioFrames * TimeSpan.TicksPerSecond / request.Audio.SampleRateHz) : TimeSpan.Zero,
            TimeSpan.Zero,
            TimeSpan.Zero,
            TimeSpan.Zero,
            0d,
            false,
            0,
            WindowFramesFor(request.RealTimeWindow, frameDuration));

        LiveAuthoringResult recovered = new LiveAuthoringResult(file, status, true);
        ThrowIfProfileFails(authoring, file);
        return recovered;
    }

    /// <summary>
    /// Ends the writer. Without <see cref="Finish" />, the recording is ABANDONED: the encoders are stopped and the
    /// intermediates and the recording file deleted (no output was written). After a failure the files are kept for
    /// <see cref="Recover" />; after <see cref="Finish" /> there is nothing left to do. Safe to call more than once.
    /// </summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            StopEncoders();
            if (result == null && !failed) DeleteRecording(recording);
        }
    }

    private const string FirstFrameWithoutAlpha = "the frames written (the first one carried no alpha plane)";

    // The rules of the live request itself, then every flavour rule a file-fed request is held to.
    private static void Check(LiveAuthoringRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.OutputPath))
        {
            throw new VideoAuthoringException("The request states no output path to write to.");
        }

        VideoAuthoringRequest checkedRequest =
            ToAuthoringRequest(request, LiveRecording.FolderFor(request.OutputPath, request.TemporaryFolder));
        AuthoringRules.Validate(checkedRequest, true, false);
        if (request.Flavour == VideoAuthoringFlavour.WebMProfile) AuthoringRules.RefuseInProcessWebMSound(checkedRequest);

        if (request.Width <= 0 || request.Height <= 0)
        {
            throw new VideoAuthoringException(
                "The request states no frame size: set Width and Height to the size of the frames the writer will be "
                + "handed.");
        }

        InProcessAuthoring.RequireCroppableSize(request.Width, request.Height, LiveFramesInput);
        if (request.Width > ushort.MaxValue || request.Height > ushort.MaxValue)
        {
            throw new VideoAuthoringException(
                "The frames are " + request.Width.ToString(CultureInfo.InvariantCulture) + "x"
                + request.Height.ToString(CultureInfo.InvariantCulture) + ", and the picture's intermediate states "
                + "its size in sixteen bits: 65535 on either side is the most a live recording takes.");
        }

        if (!request.FrameRate.IsSpecified || request.FrameRate.Numerator <= 0 || request.FrameRate.Denominator <= 0)
        {
            throw new VideoAuthoringException(
                "The request states no frame rate. A live recording has a constant frame rate - frame N is at "
                + "FrameRate.TimestampOf(N) - so set FrameRate to the rate the frames are captured at, for example "
                + "new FrameRate(30, 1).");
        }

        if (request.ColorMatrix == VideoColorMatrix.Rgb)
        {
            throw new VideoAuthoringException(
                "The request states the RGB (identity) colour matrix, which no YUV sample is in: the writer takes I420 "
                + "frames. State the matrix the frames' YUV samples were made with, or leave it unspecified.");
        }

        if (request.RealTimeWindow <= TimeSpan.Zero)
        {
            throw new VideoAuthoringException("The real-time window must be longer than zero.");
        }
    }

    // The file-fed request the flavour rules, the settings lines and the muxers read: the same object a file-fed
    // run would build, with the frames and samples standing in for the source.
    private static VideoAuthoringRequest ToAuthoringRequest(LiveAuthoringRequest live, string folder)
    {
        VideoAuthoringRequest request = new VideoAuthoringRequest
        {
            Flavour = live.Flavour,
            SourcePath = LiveFramesInput,
            OutputPath = live.OutputPath,
            ChaptersPath = live.ChaptersPath,
            Title = live.Title,
            Container = live.Container,
            CuesToFront = live.CuesToFront,
            RequireNoExtraPlaybackPackages = live.RequireNoExtraPlaybackPackages,
            ValidateProfile = live.ValidateProfile,
            FailWhenProfileFails = live.FailWhenProfileFails,
            TemporaryFolder = folder,
        };

        live.Video.CopySharedTo(request.Video);

        AuthoringAudioSettings audio = request.Audio;
        audio.Codec = live.Audio.Codec;
        audio.Include = live.Audio.Include;
        audio.BitrateKilobitsPerSecond = live.Audio.BitrateKilobitsPerSecond;
        audio.VorbisQuality = live.Audio.VorbisQuality;
        audio.SampleRateHz = live.Audio.SampleRateHz;
        audio.Channels = live.Audio.Channels;
        audio.Language = live.Audio.Language;
        audio.Name = live.Audio.Name;
        audio.FlacBitDepth = live.Audio.FlacBitDepth;
        audio.Silent = live.Audio.Silent;

        foreach (AuthoringCaptionInput caption in live.Captions) request.Captions.Add(caption);
        return request;
    }

    // Which in-process sound pass a request runs: the flavour's codec, or none.
    private static string SoundOf(VideoAuthoringRequest request)
    {
        if (!AuthoringRules.EncodesSound(request)) return null;

        string encoder = FFmpegVocabulary.AudioEncoderNameFor(request.Audio.Codec, request.Flavour);
        if (encoder == AuthoringEncoderNames.LibOpus) return OpusSound;
        if (encoder == AuthoringEncoderNames.Flac) return FlacSound;
        return VorbisSound;
    }

    private static void NoteResampledOpus(VideoAuthoringRequest request, string sound, List<string> notes)
    {
        if (sound != OpusSound || request.Audio.SampleRateHz == InProcessAuthoring.OpusSampleRate) return;

        notes.Add(
            "the sound arrives at " + request.Audio.SampleRateHz.ToString(CultureInfo.InvariantCulture)
            + " Hz and Opus codes at " + InProcessAuthoring.OpusSampleRate.ToString(CultureInfo.InvariantCulture)
            + " Hz, so the Opus encoder resampled it on the way in.");
    }

    private static int WindowFramesFor(TimeSpan window, TimeSpan frameDuration) =>
        (int)Math.Max(1, Math.Min(int.MaxValue, Math.Ceiling(window.Ticks / (double)Math.Max(1, frameDuration.Ticks))));

    private static Func<TimeSpan> StopwatchClock()
    {
        Stopwatch watch = Stopwatch.StartNew();
        return () => watch.Elapsed;
    }

    private void StartSound()
    {
        AuthoringAudioSettings audio = authoring.Audio;
        switch (sound)
        {
            case OpusSound:
                opus = new OpusPassEncoder(
                    audio,
                    audio.SampleRateHz,
                    audio.Channels,
                    packet => journal.Append(
                        packet.Data,
                        packet.Timestamp,
                        packet.Duration,
                        (int)Math.Round(packet.Duration.TotalSeconds * InProcessAuthoring.OpusSampleRate)));
                journal = LivePacketJournal.Create(
                    recording.JournalPath, ContainerCodecIds.Opus, InProcessAuthoring.OpusSampleRate, audio.Channels, opus.Head);
                break;

            case FlacSound:
                flac = new FlacPassEncoder(
                    audio,
                    audio.SampleRateHz,
                    audio.Channels,
                    (packet, sampleCount) => journal.Append(packet.Data, packet.Timestamp, packet.Duration, sampleCount));
                journal = LivePacketJournal.Create(
                    recording.JournalPath, ContainerCodecIds.Flac, audio.SampleRateHz, audio.Channels, flac.StreamHeader);
                break;

            case VorbisSound:
                vorbis = new VorbisPassEncoder(audio, audio.SampleRateHz, audio.Channels, recording.OggPath, true);
                break;
        }
    }

    // The first frame decides what a master's alpha plane is made of, and so whether the colour pass fills.
    private void StartPicture(VideoFrameData first)
    {
        firstFrameDepth = first.BitDepth;
        bool alphaFromFrames = false;

        if (request.Flavour == VideoAuthoringFlavour.Master)
        {
            bool carried = AuthoringRules.ResolveAlpha(
                request.Video.Alpha, first.HasAlpha, true, LiveFramesInput, FirstFrameWithoutAlpha, notes);
            alphaFromFrames = carried && first.HasAlpha;
            recording.AlphaState = !carried
                ? LiveRecording.AlphaNone
                : alphaFromFrames ? LiveRecording.AlphaFromFrames : LiveRecording.AlphaOpaque;
            recording.Save();
        }

        colour = new ColourPassEncoder(
            authoring.Video,
            request.Width,
            request.Height,
            request.FrameRate,
            request.ColorRange,
            request.ColorMatrix,
            request.ColorPrimaries,
            request.ColorTransfer,
            InProcessAuthoring.FillsTransparentPixels(authoring.Video, alphaFromFrames),
            request.Video.Usage,
            request.Video.CpuUsed,
            request.Video.Threads,
            recording.VideoPath,
            true,
            LiveFramesInput);

        if (alphaFromFrames)
        {
            alpha = new AlphaPassEncoder(
                authoring.Video,
                colour.Width,
                colour.Height,
                request.FrameRate,
                request.Video.CpuUsed,
                request.Video.Threads,
                recording.AlphaPath,
                true);
        }
    }

    // The alpha plane is encoded once the colour pass has said whether its frame is a key frame - at once in
    // real-time usage, a few frames later with a look-ahead, the planes waiting (copied) until then.
    private void FeedAlpha(VideoFrameData frame, long index)
    {
        int depth = authoring.Video.BitDepth;
        VideoFrameData atDepth = frame.BitDepth != depth ? InProcessAuthoring.WidenTo(frame, depth, LiveFramesInput) : frame;
        VideoPlane plane = InProcessAuthoring.AlphaPlaneOf(atDepth, colour.Width, colour.Height, depth, ref opaqueAlpha);

        if (pendingAlpha.Count == 0 && colour.KeyFrames.Count > index)
        {
            alpha.Write(plane, request.FrameRate.TimestampOf(index), index, colour.KeyFrames[(int)index]);
            return;
        }

        pendingAlpha.Enqueue(VideoPlane.FromArray(plane.ToArray(), plane.RowLength, plane.Rows));
        DrainPendingAlpha();
    }

    private void DrainPendingAlpha()
    {
        while (pendingAlpha.Count > 0 && colour.KeyFrames.Count > alpha.Frames)
        {
            long index = alpha.Frames;
            alpha.Write(pendingAlpha.Dequeue(), request.FrameRate.TimestampOf(index), index, colour.KeyFrames[(int)index]);
        }
    }

    private VideoPassResult PictureResult(IReadOnlyList<bool> keyFrames, bool widened, bool fill)
    {
        VideoPassResult basic = PictureResult(request, keyFrames, fill, alpha != null, firstFrameDepth);
        return new VideoPassResult(basic.Info, basic.Width, basic.Height, keyFrames, fill, colour.FilledFrames)
        {
            Widened = widened,
        };
    }

    private static VideoPassResult PictureResult(LiveAuthoringRequest request, IReadOnlyList<bool> keyFrames, bool fill, bool alpha) =>
        PictureResult(request, keyFrames, fill, alpha, request.Video.BitDepth);

    // What the video pass wrote, in the shape the file-fed passes describe it: the frames' size and rate as the
    // source's, the even-cropped size as the encoded one.
    private static VideoPassResult PictureResult(
        LiveAuthoringRequest request,
        IReadOnlyList<bool> keyFrames,
        bool fill,
        bool alpha,
        int sourceDepth)
    {
        VideoSourceInfo info = new VideoSourceInfo
        {
            Width = request.Width,
            Height = request.Height,
            FrameRate = request.FrameRate,
            Duration = request.FrameRate.TimestampOf(keyFrames.Count),
            EstimatedFrameCount = keyFrames.Count,
            PixelLayout = VideoPixelLayout.I420,
            BitDepth = request.Video.BitDepth,
            SourceBitDepth = sourceDepth,
            SourceHasAlpha = alpha,
            HasAlpha = alpha,
            ColorRange = request.ColorRange,
            ColorMatrix = request.ColorMatrix,
        };

        return new VideoPassResult(
            info,
            InProcessAuthoring.EvenFloor(request.Width),
            InProcessAuthoring.EvenFloor(request.Height),
            keyFrames,
            fill,
            0);
    }

    private static void AddVideoCommand(
        VideoAuthoringRequest authoring,
        LiveRecording recording,
        VideoPassResult picture,
        List<AuthoringCommand> commands)
    {
        LiveVideoSettings video = recording.Request.Video;
        commands.Add(new AuthoringCommand(
            InProcessAuthoring.VideoPassLabel,
            InProcessAuthoring.DescribeVideoPass(
                authoring,
                LiveFramesInput,
                recording.VideoPath,
                picture.Filled,
                InProcessAuthoring.EncodedSize(picture),
                video.Usage,
                video.CpuUsed),
            false));
    }

    private static void AddAlphaCommand(
        VideoAuthoringRequest authoring,
        LiveRecording recording,
        VideoPassResult picture,
        string input,
        List<AuthoringCommand> commands)
    {
        commands.Add(new AuthoringCommand(
            InProcessAuthoring.AlphaPassLabel,
            InProcessAuthoring.DescribeAlphaPass(
                authoring, input, recording.AlphaPath, InProcessAuthoring.EncodedSize(picture), recording.Request.Video.CpuUsed),
            false));
    }

    private static void AddAudioCommand(
        VideoAuthoringRequest authoring,
        LiveRecording recording,
        string sound,
        List<AuthoringCommand> commands)
    {
        string line = sound switch
        {
            OpusSound => InProcessAuthoring.DescribeOpusPass(authoring, LiveAudioInput, recording.JournalPath),
            FlacSound => InProcessAuthoring.DescribeAudioPass(authoring, LiveAudioInput, recording.JournalPath),
            VorbisSound => InProcessAuthoring.DescribeVorbisPass(authoring, LiveAudioInput, recording.OggPath),
            _ => authoring.Audio.Silent ? InProcessAuthoring.SilentAudioPass : null,
        };

        if (line != null) commands.Add(new AuthoringCommand(InProcessAuthoring.AudioPassLabel, line, false));
    }

    // Include on frames without an alpha plane: a fully opaque plane, frame for frame with the picture - made when
    // the picture is complete, without anything to read, exactly as the file-fed master makes one.
    private static void EncodeOpaqueAlpha(
        LiveAuthoringRequest request,
        VideoAuthoringRequest authoring,
        LiveRecording recording,
        VideoPassResult picture,
        List<AuthoringCommand> commands)
    {
        IReadOnlyList<bool> keys = InProcessAuthoring.EncodeOpaqueAlpha(
            authoring.Video,
            picture.Width,
            picture.Height,
            request.FrameRate,
            request.Video.CpuUsed,
            request.Video.Threads,
            picture.KeyFrames,
            recording.AlphaPath,
            true,
            null,
            CancellationToken.None);
        InProcessAuthoring.RequireLockStep(picture.KeyFrames, keys.Count, keys);
        AddAlphaCommand(authoring, recording, picture, null, commands);
    }

    // The FLAC stream header a recovered master stores: the one the journal was started with (placeholder totals),
    // its STREAMINFO total sample count set to what the whole packets hold, then checked like any other.
    private static byte[] FlacHeaderFor(LivePacketJournal.Contents contents, int bitsPerSample)
    {
        byte[] header = (byte[])contents.CodecPrivate.Clone();
        long total = contents.TotalSamples;
        if (header.Length >= 8 + 34)
        {
            int at = 8 + 10;
            ulong packed = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(at, 8));
            packed = (packed & ~0xFFFFFFFFFUL) | ((ulong)total & 0xFFFFFFFFFUL);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(at, 8), packed);
        }

        string problem = InProcessAuthoring.DescribeFlacCodecPrivateProblem(
            header, contents.SampleRate, contents.Channels, bitsPerSample, total);
        if (problem != null)
        {
            throw new VideoAuthoringException(
                "The recording's FLAC stream header cannot be stored as the track's codec-private data: " + problem + ".");
        }

        return header;
    }

    private static long CountVorbisPackets(string oggPath, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        if (!File.Exists(oggPath)) return 0;

        try
        {
            using OggAudioStream stream = OggAudioStream.Open(oggPath);
            long count = 0;
            while (stream.TryReadPacket(out OggAudioPacket packet))
            {
                count++;
                duration = packet.Timestamp + packet.Duration;
            }

            return count;
        }
        catch (VideoPlaybackException)
        {
            // Not even the three header packets are whole: there is no sound to keep.
            return 0;
        }
    }

    // Muxes the flavour's container from the finished intermediates - the one step Finish and Recover share - then
    // deletes the recording file and the intermediates, and reads the file back for the profile.
    private static VideoAuthoringResult CompleteFile(
        LiveRecording recording,
        VideoAuthoringRequest authoring,
        string sound,
        int trailingTrimSamples,
        byte[] flacHeader,
        List<AuthoringCommand> commands,
        List<string> notes,
        TimeSpan elapsed)
    {
        CbvAuthoringResult mux = null;
        MatroskaAuthoringResult matroska = null;

        try
        {
            if (authoring.Flavour == VideoAuthoringFlavour.WebMProfile)
            {
                MatroskaPacketAudioInput packets = null;
                string ogg = null;
                string token = null;
                if (sound == OpusSound)
                {
                    packets = ReadOpusPackets(recording, trailingTrimSamples);
                    token = "packets";
                }
                else if (sound == VorbisSound)
                {
                    ogg = recording.OggPath;
                    token = ogg;
                }

                matroska = FlavourMuxing.MuxMatroska(authoring, recording.VideoPath, ogg, packets);
                commands.Add(new AuthoringCommand(
                    InProcessAuthoring.MuxPassLabel,
                    InProcessAuthoring.DescribeMux(authoring, recording.VideoPath, token),
                    false));
                foreach (string notice in matroska.Notices) notes.Add("mux pass: " + notice);
            }
            else if (authoring.Flavour == VideoAuthoringFlavour.Bespoke)
            {
                mux = FlavourMuxing.MuxBespoke(authoring, recording.VideoPath, sound == VorbisSound ? recording.OggPath : null);
            }
            else
            {
                CbvPacketAudioInput audio = sound == FlacSound ? ReadFlacPackets(recording, flacHeader) : null;
                bool alphaPlane = recording.AlphaState == LiveRecording.AlphaFromFrames
                    || recording.AlphaState == LiveRecording.AlphaOpaque;
                mux = FlavourMuxing.MuxMaster(authoring, recording.VideoPath, alphaPlane ? recording.AlphaPath : null, audio);
            }
        }
        catch
        {
            // A half-made file must not be left looking like a result; the intermediates stay for Recover.
            DeleteQuietly(authoring.OutputPath);
            throw;
        }

        // The output is whole: the recording file goes first, so a crash from here on leaves at worst some
        // intermediates behind, never a recording that would be recovered over a finished file.
        DeleteRecording(recording);

        StreamableProfileReport profile = null;
        if (authoring.ValidateProfile)
        {
            profile = matroska != null && matroska.ProfileReport != null
                ? matroska.ProfileReport
                : StreamableProfile.EvaluateFile(authoring.OutputPath);
        }

        return new VideoAuthoringResult(
            authoring.OutputPath,
            new FileInfo(authoring.OutputPath).Length,
            authoring.Flavour,
            commands,
            profile,
            mux,
            notes,
            elapsed,
            null,
            0,
            null,
            matroska);
    }

    private static MatroskaPacketAudioInput ReadOpusPackets(LiveRecording recording, int trailingTrimSamples)
    {
        if (!LivePacketJournal.TryRead(recording.JournalPath, out LivePacketJournal.Contents contents))
        {
            throw new VideoAuthoringException("The recording's Opus packet journal '" + recording.JournalPath + "' is unreadable.");
        }

        MatroskaPacketAudioInput input = new MatroskaPacketAudioInput(
            ContainerCodecIds.Opus, contents.CodecPrivate, InProcessAuthoring.OpusSampleRate, contents.Channels)
        {
            TrailingTrimSamples = trailingTrimSamples,
        };

        foreach (LivePacketJournal.Packet packet in contents.Packets)
        {
            input.Packets.Add(new MatroskaAudioPacket(packet.Data, packet.Timestamp, packet.Duration));
        }

        return input;
    }

    private static CbvPacketAudioInput ReadFlacPackets(LiveRecording recording, byte[] header)
    {
        if (!LivePacketJournal.TryRead(recording.JournalPath, out LivePacketJournal.Contents contents))
        {
            throw new VideoAuthoringException("The recording's FLAC packet journal '" + recording.JournalPath + "' is unreadable.");
        }

        // The packets stay in the journal: the muxer reads them back one at a time, so a long master's sound is never
        // in memory all at once.
        return new CbvPacketAudioInput(ContainerCodecIds.Flac, header, contents.SampleRate, contents.Channels)
        {
            PacketSource = JournalPackets(recording.JournalPath, contents.Packets)
        };
    }

    // Each enumeration opens the journal afresh and reads its packets front to back (the muxer enumerates twice).
    private static IEnumerable<CbvAudioPacket> JournalPackets(string path, List<LivePacketJournal.Packet> packets)
    {
        using SafeFileHandle handle = LivePacketJournal.OpenForReading(path);
        foreach (LivePacketJournal.Packet packet in packets)
        {
            yield return new CbvAudioPacket(packet.ReadData(handle), packet.Timestamp, packet.Duration);
        }
    }

    private static void ThrowIfProfileFails(VideoAuthoringRequest authoring, VideoAuthoringResult file)
    {
        if (file.Profile == null || file.Profile.Passes || !authoring.FailWhenProfileFails) return;

        throw new VideoAuthoringException(AuthoringRules.ProfileFailureMessage(authoring.OutputPath, file.Profile));
    }

    private LiveAuthoringStatus Snapshot() =>
        meter.Snapshot(
            audioFrames,
            sound != null ? request.Audio.SampleRateHz : 0,
            request.FrameRate.TimestampOf(colour?.Frames ?? 0));

    private void CheckFrame(VideoFrameData frame)
    {
        if (frame.IsEmpty) throw new ArgumentException("The frame is empty.", nameof(frame));

        if (frame.Layout != VideoPixelLayout.I420)
        {
            throw new ArgumentException(
                "The live writer takes I420 (planar 4:2:0) frames; this one is " + frame.Layout + ".", nameof(frame));
        }

        if (frame.Width != request.Width || frame.Height != request.Height)
        {
            throw new ArgumentException(
                "The frame is " + frame.Width.ToString(CultureInfo.InvariantCulture) + "x"
                + frame.Height.ToString(CultureInfo.InvariantCulture) + " and the request states "
                + request.Width.ToString(CultureInfo.InvariantCulture) + "x"
                + request.Height.ToString(CultureInfo.InvariantCulture) + "; every frame must be the size the request states.",
                nameof(frame));
        }

        if (frame.BitDepth != 8 && frame.BitDepth != request.Video.BitDepth)
        {
            throw new ArgumentException(
                "The frame is " + frame.BitDepth.ToString(CultureInfo.InvariantCulture) + "-bit; the live writer takes "
                + "8-bit frames, or 10-bit ones for a 10-bit master.",
                nameof(frame));
        }
    }

    private void ThrowUnlessRecording()
    {
        if (disposed) throw new ObjectDisposedException(nameof(LiveAuthoringWriter));
        if (result != null) throw new InvalidOperationException("The recording has been finished; nothing more can go in it.");

        if (failed)
        {
            throw new InvalidOperationException(
                "The live writer failed earlier, so nothing more can go in it. The recording so far was kept: "
                + "complete it with LiveAuthoringWriter.Recover(\"" + recording.Path + "\").");
        }
    }

    // A write or the finish failed: stop everything, KEEP the files, and say how to recover them.
    private VideoAuthoringException Fail(Exception ex, string what)
    {
        failed = true;
        StopEncoders();
        return new VideoAuthoringException(
            "The live writer failed " + what + ": " + ex.Message + " The recording so far was kept: complete it "
            + "with LiveAuthoringWriter.Recover(\"" + recording.Path + "\").",
            ex);
    }

    private void StopEncoders()
    {
        colour?.Dispose();
        alpha?.Dispose();
        opus?.Dispose();
        flac?.Dispose();
        vorbis?.Dispose();
        journal?.Dispose();
        journal = null;
    }

    private static void DeleteRecording(LiveRecording recording)
    {
        DeleteQuietly(recording.Path);
        DeleteQuietly(recording.Path + ".tmp");
        foreach (string file in recording.Intermediates) DeleteQuietly(file);
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
