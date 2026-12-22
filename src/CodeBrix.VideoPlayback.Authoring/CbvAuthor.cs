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
using CodeBrix.VideoPlayback.Captions;
using CodeBrix.VideoPlayback.Chapters;
using CodeBrix.VideoPlayback.Containers;
using CodeBrix.VideoPlayback.Containers.Cbv;
using CodeBrix.VideoPlayback.Containers.Ivf;
using CodeBrix.VideoPlayback.Containers.Matroska;
using CodeBrix.VideoPlayback.Codecs;
using CodeBrix.VideoPlayback.Decoding;
using CodeBrix.VideoPlayback.Sources;
using CodeBrix.VideoProcessing.Core;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;
using CodeBrix.VideoProcessing.Core.Tools;

// Both libraries have a Chapter type; the one this program means is the container's.
using Chapter = CodeBrix.VideoPlayback.Chapters.Chapter;

// The playback core describes the streams of a file it PLAYS; the master flavour reads its source through the
// video-processing contract, whose stream descriptions these are.
using AudioStreamInfo = CodeBrix.VideoProcessing.Core.Media.AudioStreamInfo;
using VideoStreamInfo = CodeBrix.VideoProcessing.Core.Media.VideoStreamInfo;

namespace CodeBrix.VideoPlayback.Authoring;

/// <summary>
/// Writes <c>.cbv</c> files, in either flavour, from one media file plus the text that rides along with it.
/// </summary>
/// <remarks>
/// <para>
/// This is the whole front door. <see cref="RenderCommands" /> shows what would be run and touches nothing;
/// <see cref="Write" /> runs it, muxes where muxing is needed, checks the result against the streamable
/// profile and hands back everything it learned.
/// </para>
/// <para>
/// WHAT RUNS. The WebM-profile flavour is ONE FFmpeg pass: the picture, the sound and every caption file go
/// in together and FFmpeg's own WebM muxer writes the file with its seek index moved to the front. The
/// bespoke flavour is TWO FFmpeg passes into temporary files - the picture as an AV1 elementary stream in an
/// IVF wrapper, the sound as an Ogg stream - which the core's own muxer then turns into a <c>CBVF</c> file
/// together with the caption and chapter text. The temporary files are deleted whether the run succeeded or
/// failed. With <see cref="AuthoringVideoEncoder.Av1Package" /> - or as the fallback when the ffmpeg path is
/// not available - the bespoke flavour's two passes run IN PROCESS instead, like the master flavour's, and
/// write the same two intermediates. The WebM-profile flavour follows the same rule: in process, its picture is
/// encoded by the in-process AV1 encoder, its sound by the in-process Opus encoder, and the file written by the
/// core's managed WebM muxer (<c>MatroskaMuxer</c>) with the captions, the chapters and the index in front -
/// no FFmpeg pass at all unless a prepare pass is needed.
/// </para>
/// <para>
/// The master flavour (<c>.cbvmaster</c>, Mode3) runs IN PROCESS: its source is decoded through the
/// video-processing engine the application registered (with none registered, authoring refuses),
/// the picture is encoded to AV1 by an in-process encoder - fully transparent pixels first given the colour of
/// the nearest visible one - then, when the file carries alpha, the alpha channel as a monochrome AV1 stream
/// whose key frames are forced onto the picture's, and the sound as lossless FLAC packets - then the same
/// muxer. The two video streams are checked for lock step before they are muxed. Only when the request asks
/// for something the engine's decoded frames cannot give - a frame size, a frame rate, a colour grade, or a
/// rotated source turned upright - does an FFmpeg PREPARE pass run first, writing a lossless intermediate the
/// in-process passes read instead. That pass needs the ffmpeg engine; on any other engine the same steps run
/// IN PROCESS, in the same order, through the core's managed scaler, rotator, frame-rate resampler and LUT
/// grader, and the result lists them as "prepare pass" lines that ran no FFmpeg (<c>rotate 90</c>,
/// <c>scale 1280x720 lanczos3</c>, <c>fps 30/1 drop/dup</c>, <c>grade "..." 33-node tetrahedral</c>). A master
/// may be 10-bit (<c>Video.BitDepth</c>).
/// </para>
/// <para>
/// WHAT IS TAKEN FROM THE SOURCE. Its picture and its sound - the first video and the first audio stream, or
/// FFmpeg's own choice with <c>SelectStreamsExplicitly</c> off. NEVER its own subtitle streams and NEVER its
/// own chapters, in either flavour: captions come from <c>Captions</c> and chapters from <c>ChaptersPath</c>,
/// and a source that carries text of its own earns a note in the result naming what was left behind and how
/// to bring it along. A chapter file always wins over the source's chapters.
/// </para>
/// <para>
/// WHAT HAS TO BE INSTALLED. FFmpeg, and nothing else. That is a rule of this program rather than an
/// accident: authoring a <c>.cbv</c> file must be possible with CodeBrix software plus the one encoder. The
/// master flavour needs less still: FFmpeg only as the desktop engine that decodes its source, and nothing
/// at all on an engine of its own, such as Android's.
/// </para>
/// <para>
/// WHAT HAS TO BE REGISTERED. A video-processing engine, once at start-up: <c>CodeBrixVideoProcessing.Register()</c>
/// on the desktop (the ffmpeg engine) or <c>CodeBrixVideoProcessingAndroid.Register()</c> on Android. Every entry
/// point - the dry run included - works through the registered engine, and refuses with a
/// <see cref="VideoAuthoringException" /> naming those two calls when there is none. The FFmpeg command lines run
/// through that engine's external tools (<c>CodeBrix.VideoProcessing.Core.Tools</c>); this library composes them
/// and never references the ffmpeg package.
/// </para>
/// <para>
/// THIS IS A DEVELOPER-MACHINE LIBRARY. It launches a child process and it expects an encoder to be sitting
/// on the machine. It has no place inside a shipped application, and the packages an application needs to
/// PLAY what this writes do not include it.
/// </para>
/// </remarks>
public static class CbvAuthor
{
    /// <summary>Renders every command line a request would run, without running or writing anything.</summary>
    /// <param name="request">The request to render.</param>
    /// <returns>
    /// One command for a WebM-profile file, two for a bespoke one. For a master file, one entry per in-process
    /// pass - video, alpha (unless the request excludes alpha), audio (unless it excludes sound) - whose
    /// <see cref="AuthoringCommand.RunsFFmpeg" /> is false and whose arguments are the pass's settings line,
    /// preceded by the FFmpeg command of the prepare pass when the request's own settings need one - or, on an
    /// engine other than ffmpeg, by one "prepare pass" line per in-process step (<c>scale ...</c>,
    /// <c>fps ...</c>, <c>grade ...</c>) whose <see cref="AuthoringCommand.RunsFFmpeg" /> is false. A rotated
    /// source needs one too, and only a real run, which reads the source, can see that. A bespoke or
    /// WebM-profile file encoded in process is listed the same way - video, then audio - and the WebM-profile
    /// one ends with its mux, <c>mux webm ...</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="request" /> is null.</exception>
    /// <exception cref="VideoAuthoringException">
    /// The request cannot be honoured as it stands, or no video-processing engine is registered.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <c>request.CancellationToken</c> was already cancelled when this was called. Nothing was rendered and
    /// nothing was touched.
    /// </exception>
    /// <remarks>
    /// Nothing is read from the disk and no file is written, so this works on a machine with no FFmpeg
    /// installed and with the source file absent. Where a colour-grade chain would be composed into one
    /// table, the command names the file that composing WOULD write - the temporary one, or the one
    /// <c>request.Video.ComposedLutPath</c> asks to keep - which is the same path a real run uses, so the
    /// two render identically. Where ONE table is used at full strength the command names that table, whether
    /// or not a kept path is set, because that is the file FFmpeg reads; the copy a kept path asks for
    /// appears only when <see cref="Write" /> runs.
    /// </remarks>
    public static IReadOnlyList<AuthoringCommand> RenderCommands(VideoAuthoringRequest request)
    {
        Validate(request, false);

        // A dry run starts no process and touches no disk, so one look at the token is all it can honour -
        // and all it needs to, because there is nothing here to interrupt.
        request.CancellationToken.ThrowIfCancellationRequested();

        string temporaryFolder = ResolveTemporaryFolder(request);
        ResolvedLutChain lut = LutChainResolver.Resolve(
            request.Video.Luts,
            request.OutputPath,
            temporaryFolder,
            false,
            null,
            request.Video.ComposedLutPath);

        if (request.Flavour == VideoAuthoringFlavour.WebMProfile)
        {
            // Judged like the bespoke flavour's path: the package encoder always runs in process, an FFmpeg
            // encoder only when the registered engine is not the ffmpeg one.
            if (!InProcessAuthoring.UsesFFmpegPath(request, false, out _))
            {
                return RenderInProcessWebMCommands(request, lut, temporaryFolder);
            }

            return new[]
            {
                new AuthoringCommand("one pass", FFmpegVocabulary.BuildWebMProfile(request, lut).Render()),
            };
        }

        if (request.Flavour == VideoAuthoringFlavour.Master)
        {
            return RenderMasterCommands(request, lut, temporaryFolder);
        }

        // A dry run runs nothing, so it judges the bespoke path from the request and the registered engine
        // alone; a real run also checks that ffmpeg can be run, and says so in its notes when it falls back.
        if (!InProcessAuthoring.UsesFFmpegPath(request, false, out _))
        {
            return RenderInProcessBespokeCommands(request, lut, temporaryFolder);
        }

        List<AuthoringCommand> commands = new List<AuthoringCommand>(2)
        {
            new AuthoringCommand(
                "video pass",
                FFmpegVocabulary.BuildBespokeVideo(request, lut, IvfPathFor(request, temporaryFolder)).Render()),
        };

        if (request.Audio.Include)
        {
            commands.Add(new AuthoringCommand(
                "audio pass",
                FFmpegVocabulary.BuildBespokeAudio(request, OggPathFor(request, temporaryFolder)).Render()));
        }

        return commands;
    }

    /// <summary>Authors one file.</summary>
    /// <param name="request">What to write and how.</param>
    /// <returns>The file, the commands that made it, the profile report and any notes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request" /> is null.</exception>
    /// <exception cref="VideoAuthoringException">
    /// The request cannot be honoured, no video-processing engine is registered, FFmpeg is not installed, an
    /// encode failed, or the finished file does not pass the streamable profile and the request asked to be told so.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <c>request.CancellationToken</c> was cancelled. The partly written output file has been deleted and so
    /// have the intermediate files; an effective colour table the request asked to keep is left where it is,
    /// because it was written whole before any encoding began.
    /// </exception>
    public static VideoAuthoringResult Write(VideoAuthoringRequest request)
    {
        Validate(request, true);

        CancellationToken cancellationToken = request.CancellationToken;

        // Before the tool check, so a request cancelled before it started never even looks for FFmpeg.
        cancellationToken.ThrowIfCancellationRequested();

        // Everything goes through the engine the application registered - and with none registered, nothing runs.
        // The master flavour decodes through it, and needs FFmpeg only when that engine IS the ffmpeg one (it has
        // external tools); the other two flavours are FFmpeg command lines, run through that engine's tools.
        // The bespoke flavour encodes in process instead - by request, or as the fallback when the ffmpeg path is
        // not available.
        // The WebM-profile flavour follows the bespoke flavour's rule, with the managed WebM muxer in FFmpeg's place.
        IVideoProcessor engine = InProcessAuthoring.ResolveEngine();
        IVideoProcessor masterEngine = null;
        IExternalTools tools = null;
        string fallbackReason = null;
        bool inProcess = request.Flavour == VideoAuthoringFlavour.Master
            || !InProcessAuthoring.UsesFFmpegPath(request, true, out fallbackReason);

        if (inProcess)
        {
            if (request.Flavour == VideoAuthoringFlavour.WebMProfile) AuthoringRules.RefuseInProcessWebMSound(request);

            masterEngine = engine;
            if (!InProcessAuthoring.TryVerifyEngine(masterEngine, out string problem))
            {
                throw new VideoAuthoringException(problem);
            }

            InProcessAuthoring.RequireBitDepthSupport(masterEngine, request);
        }
        else
        {
            tools = AuthoringTools.Require(engine);
        }

        Stopwatch clock = Stopwatch.StartNew();
        string temporaryFolder = ResolveTemporaryFolder(request);
        List<string> notes = new List<string>();
        List<AuthoringCommand> commands = new List<AuthoringCommand>(2);
        List<string> temporaryFiles = new List<string>(3);

        // One analysis of the source by the engine, for the text this library does NOT carry: the source's own
        // subtitle streams and chapters. The run says what it left behind rather than letting the caller find out
        // from the finished file.
        cancellationToken.ThrowIfCancellationRequested();
        SourceTextSurvey survey = SurveySourceText(engine, request, notes);
        NoteUncarriedSourceText(request, survey, notes);
        AuthoringRules.NoteTitleWithoutField(request, notes);

        Directory.CreateDirectory(temporaryFolder);
        string outputFolder = Path.GetDirectoryName(Path.GetFullPath(request.OutputPath));
        if (!string.IsNullOrEmpty(outputFolder)) Directory.CreateDirectory(outputFolder);

        CbvAuthoringResult mux = null;
        MatroskaAuthoringResult matroska = null;
        ResolvedLutChain lut = ResolvedLutChain.None;

        try
        {
            lut = LutChainResolver.Resolve(
                request.Video.Luts,
                request.OutputPath,
                temporaryFolder,
                true,
                notes,
                request.Video.ComposedLutPath);

            if (!string.IsNullOrEmpty(lut.TemporaryPath)) temporaryFiles.Add(lut.TemporaryPath);

            cancellationToken.ThrowIfCancellationRequested();

            if (request.Flavour == VideoAuthoringFlavour.WebMProfile && inProcess)
            {
                if (fallbackReason != null) notes.Add(fallbackReason);
                matroska = WriteInProcessWebM(
                    request, masterEngine, lut, temporaryFolder, temporaryFiles, commands, notes);
            }
            else if (request.Flavour == VideoAuthoringFlavour.WebMProfile)
            {
                NoteCollapsedChapterTitles(request, notes);
                NoteDroppedCaptionFlags(request, notes);

                FFmpegVocabulary.CommandLine pass = FFmpegVocabulary.BuildWebMProfile(request, lut);
                FFmpegVocabulary.Run(tools, pass, request, "one pass", 1, 1, commands, notes);
            }
            else if (request.Flavour == VideoAuthoringFlavour.Master)
            {
                mux = WriteMaster(request, masterEngine, lut, survey, temporaryFolder, temporaryFiles, commands, notes);
            }
            else if (inProcess)
            {
                if (fallbackReason != null) notes.Add(fallbackReason);
                mux = WriteInProcessBespoke(request, masterEngine, lut, temporaryFolder, temporaryFiles, commands, notes);
            }
            else
            {
                string ivf = IvfPathFor(request, temporaryFolder);
                string ogg = OggPathFor(request, temporaryFolder);
                temporaryFiles.Add(ivf);
                int passCount = request.Audio.Include ? 2 : 1;

                FFmpegVocabulary.CommandLine videoPass = FFmpegVocabulary.BuildBespokeVideo(request, lut, ivf);
                FFmpegVocabulary.Run(tools, videoPass, request, "video pass", 1, passCount, commands, notes);

                if (request.Audio.Include)
                {
                    temporaryFiles.Add(ogg);
                    FFmpegVocabulary.CommandLine audioPass = FFmpegVocabulary.BuildBespokeAudio(request, ogg);
                    FFmpegVocabulary.Run(tools, audioPass, request, "audio pass", 2, passCount, commands, notes);
                }

                // The mux is managed code over two finished files and takes a fraction of a second, so it is
                // not interrupted part-way; it is only started when the token still allows it.
                cancellationToken.ThrowIfCancellationRequested();
                mux = FlavourMuxing.MuxBespoke(request, ivf, request.Audio.Include ? ogg : null);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (VideoAuthoringException) when (request.Flavour == VideoAuthoringFlavour.Master)
        {
            // A master run can fail AFTER the muxer has created the output - a lock-step refusal - and an
            // empty or half-made file must not be left looking like a result.
            DeleteQuietly(request.OutputPath);
            throw;
        }
        catch (OperationCanceledException)
        {
            // A cancelled run leaves a partly written file behind, and a partly written video file is worse
            // than no file at all: it looks playable. The intermediate files go in the finally below, exactly
            // as they do after a successful run and after a failed one.
            DeleteQuietly(request.OutputPath);
            throw;
        }
        finally
        {
            foreach (string file in temporaryFiles) DeleteQuietly(file);
        }

        StreamableProfileReport profile = null;
        if (request.ValidateProfile)
        {
            // The managed WebM muxer has already judged the file it wrote, when it was asked to.
            profile = matroska != null && matroska.ProfileReport != null
                ? matroska.ProfileReport
                : StreamableProfile.EvaluateFile(request.OutputPath);

            if (!profile.Passes && request.FailWhenProfileFails)
            {
                throw new VideoAuthoringException(AuthoringRules.ProfileFailureMessage(request.OutputPath, profile));
            }
        }

        clock.Stop();

        return new VideoAuthoringResult(
            request.OutputPath,
            new FileInfo(request.OutputPath).Length,
            request.Flavour,
            commands,
            profile,
            mux,
            notes,
            clock.Elapsed,
            lut.WasComposed ? lut.Title : null,
            lut.WasComposed ? lut.Size : 0,
            lut.KeptPath,
            matroska);
    }

    /// <summary>Reports whether the one tool authoring needs is installed.</summary>
    /// <param name="problem">
    /// What is missing and where it was looked for, or an empty string when nothing is missing.
    /// </param>
    /// <returns>True when <c>ffmpeg</c> and <c>ffprobe</c> can both be run.</returns>
    /// <remarks>
    /// This checks the binaries only. The overload that also hands back <c>warnings</c> checks the encoders
    /// in the build as well. The binaries are looked for by the REGISTERED engine's external tools - the desktop
    /// ffmpeg engine looks in <c>GlobalFFOptions.Current.BinaryFolder</c> first, then on the PATH - so this is false,
    /// with the reason, when no engine is registered or the registered one has no external tools (Android's).
    /// </remarks>
    public static bool TryVerifyTools(out string problem) => AuthoringTools.TryVerify(out problem);

    /// <summary>
    /// Reports whether the one tool authoring needs is installed, and warns about any encoder this library can
    /// ask for that the installed build does not have.
    /// </summary>
    /// <param name="problem">
    /// What is missing and where it was looked for, or an empty string when nothing is missing.
    /// </param>
    /// <param name="warnings">
    /// One sentence per missing encoder, saying what will fail and what to do about it - most importantly
    /// when the default AV1 encoder, SVT-AV1 (<c>libsvtav1</c>), is absent, which is when
    /// <see cref="VideoAuthoringRequest.AllowAv1EncoderFallback" /> matters. Empty when every encoder is
    /// there, and empty when <paramref name="problem" /> is set, because nothing was asked then.
    /// </param>
    /// <returns>
    /// True when <c>ffmpeg</c> and <c>ffprobe</c> can both be run. A missing encoder is a WARNING and never
    /// makes this false: a machine without SVT-AV1 can still author with libaom.
    /// </returns>
    public static bool TryVerifyTools(out string problem, out IReadOnlyList<string> warnings) =>
        AuthoringTools.TryVerify(out problem, out warnings);

    /// <summary>Throws unless the one tool authoring needs is installed.</summary>
    /// <exception cref="VideoAuthoringException">
    /// <c>ffmpeg</c> or <c>ffprobe</c> could not be found by the registered engine, or no engine with external
    /// tools is registered; the message says which, and where the binaries were looked for.
    /// </exception>
    /// <remarks>
    /// This checks the binaries only. The overload that also hands back <c>warnings</c> checks the encoders
    /// in the build as well.
    /// </remarks>
    public static void VerifyTools() => AuthoringTools.Verify();

    /// <summary>
    /// Throws unless the one tool authoring needs is installed, and warns about any encoder this library can
    /// ask for that the installed build does not have.
    /// </summary>
    /// <param name="warnings">
    /// One sentence per missing encoder, saying what will fail and what to do about it - most importantly
    /// when the default AV1 encoder, SVT-AV1 (<c>libsvtav1</c>), is absent. Empty when every encoder is there.
    /// </param>
    /// <exception cref="VideoAuthoringException">
    /// <c>ffmpeg</c> or <c>ffprobe</c> could not be found by the registered engine, or no engine with external
    /// tools is registered; the message says which. A missing ENCODER never throws: it is a warning.
    /// </exception>
    public static void VerifyTools(out IReadOnlyList<string> warnings) => AuthoringTools.Verify(out warnings);

    // ffmpeg's Matroska muxer writes ONE untagged ChapterDisplay per chapter, so a chapter file that names a
    // title per language loses all but the untagged one in the WebM-profile flavour. That is a real
    // limitation of the container path and it is reported rather than hidden; the bespoke flavour keeps
    // every language, and the two end-to-end tests assert exactly that difference.
    private static void NoteCollapsedChapterTitles(VideoAuthoringRequest request, IList<string> notes)
    {
        if (string.IsNullOrWhiteSpace(request.ChaptersPath)) return;

        List<string> languages = new List<string>();

        foreach (Chapter chapter in FfMetadataChapters.ReadFile(request.ChaptersPath))
        {
            foreach (KeyValuePair<string, string> title in chapter.Titles)
            {
                if (title.Key.Length == 0) continue;
                if (!languages.Contains(title.Key)) languages.Add(title.Key);
            }
        }

        if (languages.Count == 0) return;

        notes.Add(
            "chapter titles in " + string.Join(", ", languages) + " were DROPPED: FFmpeg's Matroska muxer writes "
            + "one untagged chapter title per chapter, so the WebM-profile flavour keeps only the untagged "
            + "'title=' value. The bespoke flavour authored from the same chapter file keeps every language.");
    }

    // A WebM document has no FlagHearingImpaired element - Matroska gained one, WebM's element list never
    // did - so ffmpeg's webm muxer silently drops the disposition even though it is on the command line. The
    // default and forced flags DO survive. Found and measured 2026-08-29; reported rather than hidden, and
    // the bespoke flavour keeps all three.
    private static void NoteDroppedCaptionFlags(VideoAuthoringRequest request, IList<string> notes)
    {
        List<string> tracks = new List<string>();

        for (int i = 0; i < request.Captions.Count; i++)
        {
            AuthoringCaptionInput caption = request.Captions[i];
            if ((caption.Flags & CaptionTrackFlags.HearingImpaired) == 0) continue;

            tracks.Add(caption.Name.Length > 0 ? caption.Name : caption.Language);
        }

        if (tracks.Count == 0) return;

        notes.Add(
            "the hearing-impaired flag on caption track(s) " + string.Join(", ", tracks) + " was DROPPED: a WebM "
            + "document has no element for it, so FFmpeg's WebM muxer writes the default and forced flags and "
            + "not that one. Author the bespoke flavour, or set Container to Matroska, to keep it.");
    }

    // What a probe of the source found of the text this library does NOT carry. Captions come from the
    // request's Captions inputs and chapters from ChaptersPath, in BOTH flavours; a source's own subtitle
    // streams and chapters are left behind. Measured 2026-09-02 on a Matroska source with a subrip track and
    // two chapters: the WebM-profile pass dropped the track and - until -map_chapters was named - carried the
    // chapters with their titles stripped; the bespoke passes carried neither. Now both flavours agree (the
    // command factory keeps a source's chapters out unconditionally), and the run says so.
    private sealed class SourceTextSurvey
    {
        public bool Probed;
        public List<string> SubtitleStreams = new List<string>();
        public int ChapterCount;
        public string PixelFormat;
    }

    private static SourceTextSurvey SurveySourceText(IVideoProcessor engine, VideoAuthoringRequest request, IList<string> notes)
    {
        SourceTextSurvey survey = new SourceTextSurvey();

        MediaInfo media;
        try
        {
            media = engine.Analyse(request.SourcePath, request.CancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // The encode is the judge of whether the source can be read at all. A probe that fails costs the
            // caller this one piece of information, and the note says so.
            notes.Add(
                "the source could not be probed for subtitle streams and chapters of its own ("
                + FirstLine(exception.Message) + "); if it carries any, they were not carried.");
            return survey;
        }

        survey.Probed = true;
        survey.PixelFormat = media.PrimaryVideo?.PixelFormatName;

        foreach (SubtitleStreamInfo stream in media.SubtitleStreams)
        {
            string description = "#" + stream.Index.ToString(CultureInfo.InvariantCulture) + " "
                + (string.IsNullOrEmpty(stream.CodecName) ? "unknown" : stream.CodecName);
            if (!string.IsNullOrEmpty(stream.Language)) description += " (" + stream.Language + ")";
            survey.SubtitleStreams.Add(description);
        }

        // An engine that reads chapters says so (VideoProcessorCapabilities.Chapters). One that does not - Android's
        // MediaExtractor has no chapter API - reports none whatever the file holds, so its empty list is not taken
        // for an answer: the run says what was checked and what was not.
        if (engine.Supports(VideoProcessorCapabilities.Chapters))
        {
            survey.ChapterCount = media.Chapters.Count;
        }
        else
        {
            notes.Add(
                "the source was checked for subtitle streams of its own through the '" + engine.Name + "' engine, "
                + "but not for chapters: that engine does not read chapters. If it carries any, they were not "
                + "carried - chapters come only from ChaptersPath.");
        }

        return survey;
    }

    private static void NoteUncarriedSourceText(
        VideoAuthoringRequest request,
        SourceTextSurvey survey,
        IList<string> notes)
    {
        if (!survey.Probed) return;

        if (survey.SubtitleStreams.Count > 0)
        {
            notes.Add(
                "the source's own subtitle stream(s) " + string.Join(", ", survey.SubtitleStreams) + " were NOT "
                + "carried: this library encodes a source's picture and sound and takes captions only from the "
                + "request's Captions inputs. To keep a text track, extract it to WebVTT (ffmpeg -i <source> "
                + "-map 0:<index> -c:s webvtt <track>.vtt) and add it as an AuthoringCaptionInput; an "
                + "image-based track has no text form and cannot be carried at all.");
        }

        if (survey.ChapterCount == 0) return;

        string count = survey.ChapterCount.ToString(CultureInfo.InvariantCulture) + " chapter(s)";
        if (string.IsNullOrWhiteSpace(request.ChaptersPath))
        {
            notes.Add(
                "the source's own " + count + " were NOT carried: chapters come only from ChaptersPath. To keep "
                + "them, export them to a chapter file (ffmpeg -i <source> -f ffmetadata <chapters>.txt) and "
                + "pass it as ChaptersPath.");
        }
        else
        {
            int fromFile = FfMetadataChapters.ReadFile(request.ChaptersPath).Count;
            notes.Add(
                "the source's own " + count + " were REPLACED by the "
                + fromFile.ToString(CultureInfo.InvariantCulture) + " chapter(s) in '" + request.ChaptersPath
                + "': chapters come only from ChaptersPath.");
        }
    }

    private static string FirstLine(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        int newline = text.IndexOfAny(new[] { '\r', '\n' });
        return newline < 0 ? text : text.Substring(0, newline);
    }

    private static void Validate(VideoAuthoringRequest request, bool forRunning) =>
        AuthoringRules.Validate(request, forRunning, true);

    private static IReadOnlyList<AuthoringCommand> RenderMasterCommands(
        VideoAuthoringRequest request,
        ResolvedLutChain lut,
        string temporaryFolder)
    {
        IVideoProcessor engine = InProcessAuthoring.ResolveEngine();
        InProcessAuthoring.RequireBitDepthSupport(engine, request);

        // Whether an Auto request carries alpha depends on the source, which a dry run does not read - so the
        // alpha pass (and the transparent-pixel fill) is listed unless the request rules it out. A rotated
        // source adds a prepare pass (or an in-process turn) that only a real run can see.
        bool alpha = request.Video.Alpha != AuthoringAlphaMode.Exclude;
        List<AuthoringCommand> commands = new List<AuthoringCommand>(4);
        string input = AddDryRunPreparation(request, lut, temporaryFolder, alpha, engine, commands);

        string ivf = IvfPathFor(request, temporaryFolder);
        commands.Add(new AuthoringCommand(
            InProcessAuthoring.VideoPassLabel,
            InProcessAuthoring.DescribeVideoPass(
                request,
                input,
                ivf,
                InProcessAuthoring.FillsTransparentPixels(request.Video, alpha),
                InProcessAuthoring.DryRunSize(request)),
            false));

        if (alpha)
        {
            commands.Add(new AuthoringCommand(
                InProcessAuthoring.AlphaPassLabel,
                InProcessAuthoring.DescribeAlphaPass(
                    request, input, AlphaIvfPathFor(request, temporaryFolder), InProcessAuthoring.DryRunSize(request)),
                false));
        }

        if (request.Audio.Silent)
        {
            commands.Add(new AuthoringCommand(InProcessAuthoring.AudioPassLabel, InProcessAuthoring.SilentAudioPass, false));
        }
        else if (request.Audio.Include)
        {
            commands.Add(new AuthoringCommand(
                InProcessAuthoring.AudioPassLabel,
                InProcessAuthoring.DescribeAudioPass(request, request.SourcePath),
                false));
        }

        return commands;
    }

    private static IReadOnlyList<AuthoringCommand> RenderInProcessWebMCommands(
        VideoAuthoringRequest request,
        ResolvedLutChain lut,
        string temporaryFolder)
    {
        AuthoringRules.RefuseInProcessWebMSound(request);

        IVideoProcessor engine = InProcessAuthoring.ResolveEngine();
        string ivf = IvfPathFor(request, temporaryFolder);
        List<AuthoringCommand> commands = new List<AuthoringCommand>(4);
        string input = AddDryRunPreparation(request, lut, temporaryFolder, false, engine, commands);

        commands.Add(new AuthoringCommand(
            InProcessAuthoring.VideoPassLabel,
            InProcessAuthoring.DescribeVideoPass(request, input, ivf, false, InProcessAuthoring.DryRunSize(request)),
            false));

        string audio = null;
        if (request.Audio.Include)
        {
            bool opus = InProcessAuthoring.IsOpus(request);
            audio = opus ? "packets" : OggPathFor(request, temporaryFolder);
            commands.Add(new AuthoringCommand(
                InProcessAuthoring.AudioPassLabel,
                opus
                    ? InProcessAuthoring.DescribeOpusPass(request, request.SourcePath)
                    : InProcessAuthoring.DescribeVorbisPass(request, request.SourcePath, audio),
                false));
        }

        commands.Add(new AuthoringCommand(
            InProcessAuthoring.MuxPassLabel,
            InProcessAuthoring.DescribeMux(request, ivf, audio),
            false));

        return commands;
    }

    // The WebM-profile flavour's in-process path: the bespoke flavour's picture pass, the sound as Opus packets
    // (or, in a Matroska document that asked for it, the Vorbis pass's Ogg file), then the managed WebM /
    // Matroska muxer with the captions, the chapters, the index in front and the profile judged on the way out.
    private static MatroskaAuthoringResult WriteInProcessWebM(
        VideoAuthoringRequest request,
        IVideoProcessor engine,
        ResolvedLutChain lut,
        string temporaryFolder,
        List<string> temporaryFiles,
        List<AuthoringCommand> commands,
        List<string> notes)
    {
        CancellationToken cancellationToken = request.CancellationToken;
        string ivf = IvfPathFor(request, temporaryFolder);
        string ogg = OggPathFor(request, temporaryFolder);
        string prepared = PreparedPathFor(request, temporaryFolder);
        bool opus = request.Audio.Include && InProcessAuthoring.IsOpus(request);

        NoteSettingsWithoutInProcessMeaning(request, opus, notes);

        MediaInfo media = AnalyseSource(engine, request.SourcePath, cancellationToken);
        VideoStreamInfo stream = media.PrimaryVideo;
        if (stream == null)
        {
            throw new VideoAuthoringException("'" + request.SourcePath + "' has no video stream.");
        }

        ManagedFrameShaping shaping = ChoosePreparation(request, engine, lut, stream, notes, out bool prepare);
        int passCount = (prepare ? 1 : 0) + 1 + (request.Audio.Include ? 1 : 0);
        int pass = 1;
        string input = request.SourcePath;
        VideoStreamInfo pictureStream = stream;

        if (prepare)
        {
            temporaryFiles.Add(prepared);
            FFmpegVocabulary.CommandLine preparePass = FFmpegVocabulary.BuildPreparePass(request, lut, prepared, false);
            FFmpegVocabulary.Run(
                AuthoringTools.Require(engine),
                preparePass,
                request,
                InProcessAuthoring.PreparePassLabel,
                pass++,
                passCount,
                commands,
                notes);

            input = prepared;
            pictureStream = AnalyseSource(engine, prepared, cancellationToken).PrimaryVideo ?? stream;
        }

        cancellationToken.ThrowIfCancellationRequested();
        temporaryFiles.Add(ivf);
        VideoPassResult picture = RunInProcess(
            request,
            InProcessAuthoring.VideoPassLabel,
            pass++,
            passCount,
            progress => InProcessAuthoring.EncodeVideo(
                engine, request, input, false, pictureStream, ivf, progress, cancellationToken, shaping));
        AddShapingCommands(picture, commands);
        commands.Add(new AuthoringCommand(
            InProcessAuthoring.VideoPassLabel,
            InProcessAuthoring.DescribeVideoPass(request, input, ivf, false, InProcessAuthoring.EncodedSize(picture)),
            false));
        AuthoringRules.NoteCrop(picture, notes);

        MatroskaPacketAudioInput packets = null;
        string audioToken = null;
        if (request.Audio.Include)
        {
            cancellationToken.ThrowIfCancellationRequested();

            AudioStreamInfo sound = media.PrimaryAudio;
            if (sound == null)
            {
                throw new VideoAuthoringException(
                    "'" + request.SourcePath + "' has no audio stream. Set Audio.Include to false to author a file "
                    + "without sound.");
            }

            TimeSpan duration = sound.Duration > TimeSpan.Zero ? sound.Duration : media.Duration;
            if (opus)
            {
                packets = RunInProcess(
                    request,
                    InProcessAuthoring.AudioPassLabel,
                    pass,
                    passCount,
                    progress => InProcessAuthoring.EncodeOpus(
                        engine, request, request.SourcePath, duration, progress, cancellationToken));
                audioToken = "packets";
                commands.Add(new AuthoringCommand(
                    InProcessAuthoring.AudioPassLabel,
                    InProcessAuthoring.DescribeOpusPass(request, request.SourcePath),
                    false));
            }
            else
            {
                temporaryFiles.Add(ogg);
                RunInProcess(
                    request,
                    InProcessAuthoring.AudioPassLabel,
                    pass,
                    passCount,
                    progress =>
                    {
                        InProcessAuthoring.EncodeVorbis(
                            engine, request, request.SourcePath, ogg, duration, progress, cancellationToken);
                        return true;
                    });
                audioToken = ogg;
                commands.Add(new AuthoringCommand(
                    InProcessAuthoring.AudioPassLabel,
                    InProcessAuthoring.DescribeVorbisPass(request, request.SourcePath, ogg),
                    false));
            }
        }

        // The mux is managed code over finished intermediates; like the bespoke mux it is not interrupted part-way.
        cancellationToken.ThrowIfCancellationRequested();
        MatroskaAuthoringResult result = FlavourMuxing.MuxMatroska(
            request, ivf, request.Audio.Include && !opus ? ogg : null, packets);

        commands.Add(new AuthoringCommand(
            InProcessAuthoring.MuxPassLabel,
            InProcessAuthoring.DescribeMux(request, ivf, audioToken),
            false));

        foreach (string notice in result.Notices) notes.Add("mux pass: " + notice);
        return result;
    }

    // Two of the request's settings shape the FFmpeg command line only - on the in-process WebM-profile (Mode1)
    // path and the in-process bespoke (Mode2) path alike. The in-process path reads the source's
    // FIRST video and FIRST audio stream - which is what SelectStreamsExplicitly asks of FFmpeg - and copies none
    // of its metadata. Opus also codes at 48000 Hz whatever the request's sample rate says. Each is said rather
    // than silently ignored.
    private static void NoteSettingsWithoutInProcessMeaning(VideoAuthoringRequest request, bool opus, List<string> notes)
    {
        if (request.CopySourceMetadata)
        {
            notes.Add(
                "CopySourceMetadata has no in-process meaning: the source's own metadata (its title, creation time, "
                + "device strings) was NOT copied. "
                + (request.Flavour == VideoAuthoringFlavour.WebMProfile
                    ? "The file's title is Title when set, else the chapter file's 'title=' line when ChaptersPath "
                        + "names one, and there is none otherwise."
                    : "The bespoke container has no file-level metadata to copy it into in any case."));
        }

        if (!request.SelectStreamsExplicitly)
        {
            notes.Add(
                "SelectStreamsExplicitly = false has no in-process meaning: the in-process path always reads the "
                + "source's first video stream and first audio stream, which is what SelectStreamsExplicitly = true "
                + "asks of FFmpeg.");
        }

        if (opus && request.Audio.SampleRateHz != InProcessAuthoring.OpusSampleRate)
        {
            notes.Add(
                "Audio.SampleRateHz = " + request.Audio.SampleRateHz.ToString(CultureInfo.InvariantCulture)
                + " has no in-process meaning for Opus: Opus codes at "
                + InProcessAuthoring.OpusSampleRate.ToString(CultureInfo.InvariantCulture)
                + " Hz, so the sound was decoded and encoded at that rate.");
        }
    }

    private static IReadOnlyList<AuthoringCommand> RenderInProcessBespokeCommands(
        VideoAuthoringRequest request,
        ResolvedLutChain lut,
        string temporaryFolder)
    {
        IVideoProcessor engine = InProcessAuthoring.ResolveEngine();
        List<AuthoringCommand> commands = new List<AuthoringCommand>(3);
        string input = AddDryRunPreparation(request, lut, temporaryFolder, false, engine, commands);

        commands.Add(new AuthoringCommand(
            InProcessAuthoring.VideoPassLabel,
            InProcessAuthoring.DescribeVideoPass(
                request, input, IvfPathFor(request, temporaryFolder), false, InProcessAuthoring.DryRunSize(request)),
            false));

        if (request.Audio.Include)
        {
            commands.Add(new AuthoringCommand(
                InProcessAuthoring.AudioPassLabel,
                InProcessAuthoring.DescribeVorbisPass(request, request.SourcePath, OggPathFor(request, temporaryFolder)),
                false));
        }

        return commands;
    }

    // The bespoke flavour's in-process path: the master flavour's colour pass without alpha and without the
    // fill, the sound through the in-process Vorbis encoder into the Ogg file the muxer has always taken, then
    // the same mux as the FFmpeg path - captions and chapters included.
    private static CbvAuthoringResult WriteInProcessBespoke(
        VideoAuthoringRequest request,
        IVideoProcessor engine,
        ResolvedLutChain lut,
        string temporaryFolder,
        List<string> temporaryFiles,
        List<AuthoringCommand> commands,
        List<string> notes)
    {
        CancellationToken cancellationToken = request.CancellationToken;
        string ivf = IvfPathFor(request, temporaryFolder);
        string ogg = OggPathFor(request, temporaryFolder);
        string prepared = PreparedPathFor(request, temporaryFolder);

        MediaInfo media = AnalyseSource(engine, request.SourcePath, cancellationToken);
        VideoStreamInfo stream = media.PrimaryVideo;
        if (stream == null)
        {
            throw new VideoAuthoringException("'" + request.SourcePath + "' has no video stream.");
        }

        NoteSettingsWithoutInProcessMeaning(request, false, notes);

        ManagedFrameShaping shaping = ChoosePreparation(request, engine, lut, stream, notes, out bool prepare);
        int passCount = (prepare ? 1 : 0) + 1 + (request.Audio.Include ? 1 : 0);
        int pass = 1;
        string input = request.SourcePath;
        VideoStreamInfo pictureStream = stream;

        if (prepare)
        {
            temporaryFiles.Add(prepared);
            FFmpegVocabulary.CommandLine preparePass = FFmpegVocabulary.BuildPreparePass(request, lut, prepared, false);
            FFmpegVocabulary.Run(
                AuthoringTools.Require(engine),
                preparePass,
                request,
                InProcessAuthoring.PreparePassLabel,
                pass++,
                passCount,
                commands,
                notes);

            input = prepared;
            pictureStream = AnalyseSource(engine, prepared, cancellationToken).PrimaryVideo ?? stream;
        }

        cancellationToken.ThrowIfCancellationRequested();
        temporaryFiles.Add(ivf);
        VideoPassResult picture = RunInProcess(
            request,
            InProcessAuthoring.VideoPassLabel,
            pass++,
            passCount,
            progress => InProcessAuthoring.EncodeVideo(
                engine, request, input, false, pictureStream, ivf, progress, cancellationToken, shaping));
        AddShapingCommands(picture, commands);
        commands.Add(new AuthoringCommand(
            InProcessAuthoring.VideoPassLabel,
            InProcessAuthoring.DescribeVideoPass(request, input, ivf, false, InProcessAuthoring.EncodedSize(picture)),
            false));
        AuthoringRules.NoteCrop(picture, notes);

        if (request.Audio.Include)
        {
            cancellationToken.ThrowIfCancellationRequested();

            AudioStreamInfo sound = media.PrimaryAudio;
            if (sound == null)
            {
                throw new VideoAuthoringException(
                    "'" + request.SourcePath + "' has no audio stream. Set Audio.Include to false to author a file "
                    + "without sound.");
            }

            TimeSpan duration = sound.Duration > TimeSpan.Zero ? sound.Duration : media.Duration;
            temporaryFiles.Add(ogg);
            RunInProcess(
                request,
                InProcessAuthoring.AudioPassLabel,
                pass,
                passCount,
                progress =>
                {
                    InProcessAuthoring.EncodeVorbis(
                        engine, request, request.SourcePath, ogg, duration, progress, cancellationToken);
                    return true;
                });
            commands.Add(new AuthoringCommand(
                InProcessAuthoring.AudioPassLabel,
                InProcessAuthoring.DescribeVorbisPass(request, request.SourcePath, ogg),
                false));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return FlavourMuxing.MuxBespoke(request, ivf, request.Audio.Include ? ogg : null);
    }

    // What a dry run lists ahead of the video pass when the request's own settings shape the picture: the ffmpeg
    // prepare pass's command line on the ffmpeg engine (and the video pass then reads its intermediate), or the
    // deterministic in-process lines on any other engine (and the video pass reads the source). Returns what the
    // video pass reads.
    private static string AddDryRunPreparation(
        VideoAuthoringRequest request,
        ResolvedLutChain lut,
        string temporaryFolder,
        bool alpha,
        IVideoProcessor engine,
        List<AuthoringCommand> commands)
    {
        List<string> needs = InProcessAuthoring.SettingsNeedingPreparePass(request, lut.HasGrade);
        if (needs.Count == 0) return request.SourcePath;

        if (InProcessAuthoring.IsFFmpegEngine(engine))
        {
            string prepared = PreparedPathFor(request, temporaryFolder);
            commands.Add(new AuthoringCommand(
                InProcessAuthoring.PreparePassLabel,
                FFmpegVocabulary.BuildPreparePass(request, lut, prepared, alpha).Render()));
            return prepared;
        }

        foreach (string line in ManagedFrameShaping.Create(request, lut, false).DescribeDryRun())
        {
            commands.Add(new AuthoringCommand(InProcessAuthoring.PreparePassLabel, line, false));
        }

        return request.SourcePath;
    }

    // Decides how a real run shapes the picture once the source has been analysed: by the ffmpeg prepare pass on
    // the ffmpeg engine (prepare = true), in process on any other (the shaping returned), or not at all.
    private static ManagedFrameShaping ChoosePreparation(
        VideoAuthoringRequest request,
        IVideoProcessor engine,
        ResolvedLutChain lut,
        VideoStreamInfo stream,
        List<string> notes,
        out bool prepare)
    {
        List<string> needs = InProcessAuthoring.SettingsNeedingPreparePass(request, lut.HasGrade);
        if (request.Video.AutoRotate && stream.RotationDegrees % 360 != 0) needs.Add("AutoRotate");
        if (request.Video.AutoRotate && needs.Count == 0 && IsMirrored(request, engine)) needs.Add("AutoRotate");

        prepare = false;
        if (needs.Count == 0) return null;

        if (InProcessAuthoring.IsFFmpegEngine(engine))
        {
            prepare = true;
            return null;
        }

        ManagedFrameShaping shaping = ManagedFrameShaping.Create(request, lut, true);
        notes.AddRange(shaping.DescribeIgnoredOptions(request));
        return shaping;
    }

    // A mirrored source that needs no turn: only the frame source reports the mirror, not the analysis. Asked only
    // when nothing else calls for preparation, because either path sets a mirrored picture upright once it runs.
    private static bool IsMirrored(VideoAuthoringRequest request, IVideoProcessor engine)
    {
        using IVideoFrameSource source = engine.OpenVideo(
            request.SourcePath,
            new VideoSourceOptions { PixelLayout = CodeBrix.VideoProcessing.Core.Frames.VideoPixelLayout.I420, BitDepth = 8 });
        return source.Info.IsMirrored;
    }

    // The in-process shaping's lines, listed where the ffmpeg prepare pass's command would be: ahead of the video
    // pass, in the order the steps ran, none of them an FFmpeg command.
    private static void AddShapingCommands(VideoPassResult picture, List<AuthoringCommand> commands)
    {
        if (picture.Shaping == null) return;

        foreach (string line in picture.Shaping.DescribeRun(
            picture.Flipped, picture.Rotation, picture.TurnedWidth, picture.TurnedHeight))
        {
            commands.Add(new AuthoringCommand(InProcessAuthoring.PreparePassLabel, line, false));
        }
    }

    private static CbvAuthoringResult WriteMaster(
        VideoAuthoringRequest request,
        IVideoProcessor engine,
        ResolvedLutChain lut,
        SourceTextSurvey survey,
        string temporaryFolder,
        List<string> temporaryFiles,
        List<AuthoringCommand> commands,
        List<string> notes)
    {
        CancellationToken cancellationToken = request.CancellationToken;
        string ivf = IvfPathFor(request, temporaryFolder);
        string alphaIvf = AlphaIvfPathFor(request, temporaryFolder);
        string prepared = PreparedPathFor(request, temporaryFolder);

        AuthoringRules.NoteMasterExtension(request, notes);

        MediaInfo media = AnalyseSource(engine, request.SourcePath, cancellationToken);
        VideoStreamInfo stream = media.PrimaryVideo;
        if (stream == null)
        {
            throw new VideoAuthoringException(
                "'" + request.SourcePath + "' has no video stream, and a master file is a picture first.");
        }

        bool alpha = ResolveAlpha(request, engine, stream, survey, notes);

        NoteSettingsWithoutInProcessMeaning(request, false, notes);
        ManagedFrameShaping shaping = ChoosePreparation(request, engine, lut, stream, notes, out bool prepare);
        int passCount = (prepare ? 1 : 0) + 1 + (alpha ? 1 : 0) + (AuthoringRules.EncodesSound(request) ? 1 : 0);
        int pass = 1;

        string input = request.SourcePath;
        VideoStreamInfo pictureStream = stream;

        if (prepare)
        {
            temporaryFiles.Add(prepared);
            FFmpegVocabulary.CommandLine preparePass = FFmpegVocabulary.BuildPreparePass(request, lut, prepared, alpha);
            FFmpegVocabulary.Run(
                AuthoringTools.Require(engine),
                preparePass,
                request,
                InProcessAuthoring.PreparePassLabel,
                pass++,
                passCount,
                commands,
                notes);

            input = prepared;
            pictureStream = AnalyseSource(engine, prepared, cancellationToken).PrimaryVideo ?? stream;
        }

        cancellationToken.ThrowIfCancellationRequested();
        temporaryFiles.Add(ivf);
        VideoPassResult picture = RunInProcess(
            request,
            InProcessAuthoring.VideoPassLabel,
            pass++,
            passCount,
            progress => InProcessAuthoring.EncodeVideo(
                engine, request, input, alpha, pictureStream, ivf, progress, cancellationToken, shaping));
        AddShapingCommands(picture, commands);
        commands.Add(new AuthoringCommand(
            InProcessAuthoring.VideoPassLabel,
            InProcessAuthoring.DescribeVideoPass(
                request, input, ivf, picture.Filled, InProcessAuthoring.EncodedSize(picture)),
            false));
        AuthoringRules.NoteCrop(picture, notes);
        AuthoringRules.NoteWidenedPicture(request, picture, notes);

        if (alpha)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A source with no alpha channel - Alpha set to Include - yields a fully opaque plane, made without
            // decoding anything a second time.
            string alphaInput = picture.Info.HasAlpha ? input : null;
            temporaryFiles.Add(alphaIvf);
            RunInProcess(
                request,
                InProcessAuthoring.AlphaPassLabel,
                pass++,
                passCount,
                progress =>
                {
                    InProcessAuthoring.EncodeAlpha(
                        engine, request, alphaInput, picture, alphaIvf, progress, cancellationToken);
                    return true;
                });
            commands.Add(new AuthoringCommand(
                InProcessAuthoring.AlphaPassLabel,
                InProcessAuthoring.DescribeAlphaPass(
                    request, alphaInput, alphaIvf, InProcessAuthoring.EncodedSize(picture)),
                false));
        }

        CbvPacketAudioInput audio = null;
        if (request.Audio.Silent)
        {
            commands.Add(new AuthoringCommand(InProcessAuthoring.AudioPassLabel, InProcessAuthoring.SilentAudioPass, false));
        }
        else if (request.Audio.Include)
        {
            cancellationToken.ThrowIfCancellationRequested();

            AudioStreamInfo sound = media.PrimaryAudio;
            if (sound == null)
            {
                throw new VideoAuthoringException(
                    "'" + request.SourcePath + "' has no audio stream. Set Audio.Include to false to author a master "
                    + "file without sound.");
            }

            TimeSpan duration = sound.Duration > TimeSpan.Zero ? sound.Duration : media.Duration;
            audio = RunInProcess(
                request,
                InProcessAuthoring.AudioPassLabel,
                pass,
                passCount,
                progress => InProcessAuthoring.EncodeAudio(
                    engine, request, request.SourcePath, duration, progress, cancellationToken));
            commands.Add(new AuthoringCommand(
                InProcessAuthoring.AudioPassLabel,
                InProcessAuthoring.DescribeAudioPass(request, request.SourcePath),
                false));
        }

        cancellationToken.ThrowIfCancellationRequested();

        return FlavourMuxing.MuxMaster(request, ivf, alpha ? alphaIvf : null, audio);
    }

    private static MediaInfo AnalyseSource(IVideoProcessor engine, string path, CancellationToken cancellationToken)
    {
        try
        {
            return engine.Analyse(path, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new VideoAuthoringException(
                "'" + path + "' could not be read by the '" + engine.Name + "' engine: " + FirstLine(ex.Message),
                ex);
        }
    }

    // Runs one in-process pass: progress as a percentage of the pass, and every failure that is not already
    // this library's own - an engine that cannot decode, an encoder that refuses - reported as which pass
    // failed and why.
    private static T RunInProcess<T>(
        VideoAuthoringRequest request,
        string label,
        int passNumber,
        int passCount,
        Func<Action<int>, T> body)
    {
        Action<int> progress = null;
        if (request.ProgressCallback != null)
        {
            progress = percent => request.ProgressCallback(new AuthoringProgress(label, passNumber, passCount, percent));
        }

        try
        {
            return body(progress);
        }
        catch (VideoAuthoringException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            request.CancellationToken.ThrowIfCancellationRequested();
            throw new VideoAuthoringException("The " + label + " failed: " + FirstLine(ex.Message), ex);
        }
    }

    private static bool ResolveAlpha(
        VideoAuthoringRequest request,
        IVideoProcessor engine,
        VideoStreamInfo stream,
        SourceTextSurvey survey,
        List<string> notes)
    {
        // The engine's own description first; the survey's pixel format, when there is one, can only add to it.
        bool sourceHasAlpha = stream.HasAlpha || (survey.Probed && PixelFormatHasAlpha(survey.PixelFormat));
        string pixelFormat = !string.IsNullOrEmpty(stream.PixelFormatName) ? stream.PixelFormatName : survey.PixelFormat;

        return AuthoringRules.ResolveAlpha(
            request.Video.Alpha,
            sourceHasAlpha,
            engine.Supports(VideoProcessorCapabilities.AlphaFrameSource),
            engine.Name,
            "the source's pixel format '" + (pixelFormat ?? "unknown") + "'",
            notes);
    }

    /// <summary>True when an FFmpeg pixel format name carries an alpha channel.</summary>
    /// <param name="pixelFormat">The name FFprobe reports, such as <c>yuva420p</c> or <c>rgba</c>.</param>
    /// <returns>True for a format with an alpha component.</returns>
    internal static bool PixelFormatHasAlpha(string pixelFormat)
    {
        if (string.IsNullOrEmpty(pixelFormat)) return false;
        string name = pixelFormat.ToLowerInvariant();

        return name.StartsWith("yuva", StringComparison.Ordinal)
            || name.StartsWith("gbrap", StringComparison.Ordinal)
            || name.StartsWith("rgba", StringComparison.Ordinal)
            || name.StartsWith("bgra", StringComparison.Ordinal)
            || name.StartsWith("argb", StringComparison.Ordinal)
            || name.StartsWith("abgr", StringComparison.Ordinal)
            || name.StartsWith("ya", StringComparison.Ordinal)
            || name.StartsWith("ayuv", StringComparison.Ordinal)
            || name.StartsWith("vuya", StringComparison.Ordinal);
    }

    private static string ResolveTemporaryFolder(VideoAuthoringRequest request) =>
        string.IsNullOrWhiteSpace(request.TemporaryFolder) ? Path.GetTempPath() : request.TemporaryFolder;

    private static string IvfPathFor(VideoAuthoringRequest request, string temporaryFolder) =>
        Path.Combine(temporaryFolder, BaseNameFor(request) + ".video.ivf");

    private static string OggPathFor(VideoAuthoringRequest request, string temporaryFolder) =>
        Path.Combine(temporaryFolder, BaseNameFor(request) + ".audio.ogg");

    private static string AlphaIvfPathFor(VideoAuthoringRequest request, string temporaryFolder) =>
        Path.Combine(temporaryFolder, BaseNameFor(request) + ".alpha.ivf");

    private static string PreparedPathFor(VideoAuthoringRequest request, string temporaryFolder) =>
        Path.Combine(temporaryFolder, BaseNameFor(request) + ".prepared.mkv");

    private static string BaseNameFor(VideoAuthoringRequest request) =>
        string.IsNullOrWhiteSpace(request.OutputPath)
            ? "authoring"
            : Path.GetFileNameWithoutExtension(request.OutputPath);

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // A temporary file that cannot be deleted is not a reason to lose an encode; the folder is the
            // system's temporary one and it will be swept.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
