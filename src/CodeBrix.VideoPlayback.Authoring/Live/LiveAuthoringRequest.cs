using System;
using System.Collections.Generic;
using CodeBrix.VideoPlayback.Authoring.Captions;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoProcessing.Core.Media;

namespace CodeBrix.VideoPlayback.Authoring.Live;

/// <summary>
/// One live recording's worth of decisions: which flavour to write, where, the frames' size, rate and colour,
/// the picture and sound settings, and the text that rides along. Handed to
/// <see cref="LiveAuthoringWriter(LiveAuthoringRequest)" />.
/// </summary>
/// <remarks>
/// <para>
/// THE SAME RULES AS A FILE-FED REQUEST. <see cref="Flavour" />, <see cref="Audio" />, <see cref="Captions" />,
/// <see cref="ChaptersPath" />, <see cref="Title" />, <see cref="Container" /> and the profile switches mean
/// exactly what they mean on <see cref="VideoAuthoringRequest" />, and are checked by the same code when the
/// writer is created: Opus is refused in a bespoke file, FLAC outside a master, Vorbis in a WebM document, more
/// than two Opus channels, a Vorbis bit rate outside libvorbis's band, a malformed language tag, a caption file
/// that is not WebVTT in a WebM-profile file, <c>Audio.Silent</c> outside a master, ten bits outside a master.
/// </para>
/// <para>
/// THE SOUND. <c>Audio.SampleRateHz</c> and <c>Audio.Channels</c> are the format of the samples handed to
/// <see cref="LiveAuthoringWriter.WriteAudio" />. Opus codes at 48000 Hz and resamples anything else on the way
/// in; Vorbis and FLAC are written at the rate given. <c>Audio.Include = false</c> (or, in a master,
/// <c>Audio.Silent = true</c>) writes a file without sound, and <see cref="LiveAuthoringWriter.WriteAudio" /> is
/// then refused.
/// </para>
/// <para>
/// THE INTERMEDIATES. While the recording runs, the picture (and the sound, and a master's alpha plane) are
/// written to intermediate files in <see cref="TemporaryFolder" />, together with a small recording file that
/// describes them - see <see cref="LiveAuthoringWriter.RecordingPath" />. They are what
/// <see cref="LiveAuthoringWriter.Recover" /> completes a file from after the process died. By default they sit
/// next to the output, NOT in the system's temporary folder, which may be cleared on a restart.
/// </para>
/// <para>
/// A plain settings object with no locking; the writer takes its own copy when it is created, so changing the
/// request afterwards changes nothing.
/// </para>
/// </remarks>
public sealed class LiveAuthoringRequest
{
    /// <summary>Which flavour to write. <see cref="VideoAuthoringFlavour.WebMProfile" /> (Mode1) by default.</summary>
    public VideoAuthoringFlavour Flavour { get; set; } = VideoAuthoringFlavour.WebMProfile;

    /// <summary>Where the finished file goes. An existing file is overwritten when the recording finishes.</summary>
    public string OutputPath { get; set; }

    /// <summary>
    /// The width of every frame that will be written, in pixels. An odd width is cropped to even (4:2:0 AV1 needs
    /// even dimensions), and the result says so.
    /// </summary>
    public int Width { get; set; }

    /// <summary>The height of every frame that will be written, in pixels; an odd height is cropped to even.</summary>
    public int Height { get; set; }

    /// <summary>
    /// The CONSTANT frame rate of the recording. Frame N is at <c>FrameRate.TimestampOf(N)</c>: the timestamps of
    /// the frames handed over are not used, exactly as with a video-processing engine's standard writer.
    /// </summary>
    public FrameRate FrameRate { get; set; }

    /// <summary>The range of the frames' samples. <see cref="VideoColorRange.Limited" /> (studio levels) by default.</summary>
    public VideoColorRange ColorRange { get; set; } = VideoColorRange.Limited;

    /// <summary>
    /// The matrix the frames' YUV samples were made with, written into the file as its colour tag; unspecified by
    /// default. The RGB (identity) matrix describes no YUV sample and is refused.
    /// </summary>
    public VideoColorMatrix ColorMatrix { get; set; } = VideoColorMatrix.Unspecified;

    /// <summary>The frames' colour primaries, written as the file's tag; unspecified by default.</summary>
    public VideoColorPrimaries ColorPrimaries { get; set; } = VideoColorPrimaries.Unspecified;

    /// <summary>The frames' transfer characteristic, written as the file's tag; unspecified by default.</summary>
    public VideoColorTransfer ColorTransfer { get; set; } = VideoColorTransfer.Unspecified;

    /// <summary>The picture settings: real-time AV1 by default.</summary>
    public LiveVideoSettings Video { get; } = new LiveVideoSettings();

    /// <summary>The sound settings, including the format of the samples handed to the writer.</summary>
    public AuthoringAudioSettings Audio { get; } = new AuthoringAudioSettings();

    /// <summary>The text tracks, exactly as on a file-fed request. The files are read when the recording finishes.</summary>
    public IList<AuthoringCaptionInput> Captions { get; } = new List<AuthoringCaptionInput>();

    /// <summary>An ffmetadata chapter file, or null. Read when the recording finishes.</summary>
    public string ChaptersPath { get; set; }

    /// <summary>The file's title, or null; only the WebM-profile flavour has a field for it.</summary>
    public string Title { get; set; }

    /// <summary>The WebM-profile flavour's document type: WebM (the default) or Matroska.</summary>
    public AuthoringContainerFormat Container { get; set; } = AuthoringContainerFormat.WebM;

    /// <summary>Whether the WebM-profile file's index goes in front. True by default.</summary>
    public bool CuesToFront { get; set; } = true;

    /// <summary>Refuses a recording whose sound would be Opus. False by default.</summary>
    public bool RequireNoExtraPlaybackPackages { get; set; }

    /// <summary>Whether the finished file is read back and judged against the streamable profile. True by default.</summary>
    public bool ValidateProfile { get; set; } = true;

    /// <summary>Whether a finished file that does not pass the profile is a failure. True by default.</summary>
    public bool FailWhenProfileFails { get; set; } = true;

    /// <summary>
    /// Where the intermediate files and the recording file go, or null - the default - for the output's own folder.
    /// Choose a folder that survives a restart: these files are what a recording is recovered from.
    /// </summary>
    public string TemporaryFolder { get; set; }

    /// <summary>
    /// How much recent recording the real-time judgement looks at: one second by default. Encoding is behind real
    /// time when the frames in this window took longer to process than they last.
    /// </summary>
    public TimeSpan RealTimeWindow { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Called, on the thread that wrote the frame, whenever <see cref="LiveAuthoringStatus.IsBehindRealTime" />
    /// changes - when encoding falls behind real time and when it catches up again - or null.
    /// </summary>
    public Action<LiveAuthoringStatus> RealTimeStatusChanged { get; set; }
}
