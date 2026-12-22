================================================================================
AGENT-README: CodeBrix.VideoPlayback.Authoring
A Guide for AI Coding Agents - CONSUMING the CodeBrix.VideoPlayback.Authoring.MitLicenseForever NuGet package
================================================================================

REGISTER AN ENGINE (READ THIS FIRST)
====================================
Authoring works through the video-processing engine the APPLICATION registered,
and through nothing else. Register one, once, at start-up, before the first
call into this package:

    // Desktop (Linux, Windows, macOS) - the ffmpeg engine.
    //   <PackageReference Include="CodeBrix.VideoProcessing.MitLicenseForever" ... />
    using CodeBrix.VideoProcessing;
    CodeBrixVideoProcessing.Register();

    // Android - the MediaCodec engine.
    //   <PackageReference Include="CodeBrix.VideoProcessing.Android.MitLicenseForever" ... />
    using CodeBrix.VideoProcessing.Android;
    CodeBrixVideoProcessingAndroid.Register();

WHAT REFUSES WITHOUT ONE: everything that authors or exports - CbvAuthor.Write
and CbvAuthor.RenderCommands (the dry run too) in every flavour, the ffmpeg
command-line ones included, and VideoExporter.Run / DryRun. Each throws a
VideoAuthoringException:

    Authoring decodes through the registered video-processing engine and none
    is registered. Call CodeBrixVideoProcessing.Register() (the ffmpeg engine,
    desktop) or CodeBrixVideoProcessingAndroid.Register() (Android) once at
    start-up.

CbvAuthor.TryVerifyTools answers false with the same sentence. There is no
fallback: this package does not reference the ffmpeg package and never picks an
engine for the process.

THE ONE EXCEPTION: THE LIVE WRITER. LiveAuthoringWriter (namespace
CodeBrix.VideoPlayback.Authoring.Live) is handed its frames and samples by the
application, decodes nothing, runs no ffmpeg and needs NO engine - see THE LIVE
WRITER. The rule above is for the file-fed entry points only.

WHY. The ffmpeg command lines of the WebM-profile and bespoke flavours (and the
optional prepare pass) are composed here but RUN through the registered
engine's external tools (CodeBrix.VideoProcessing.Core.Tools - the ffmpeg
engine reports VideoProcessorCapabilities.ExternalTools and locates and starts
ffmpeg for us); the in-process passes, the source survey and the MP4 export
decode through the same engine. An engine without external tools - Android's -
simply takes the in-process paths.


OVERVIEW
========
CodeBrix.VideoPlayback.Authoring WRITES the files CodeBrix.VideoPlayback plays.

It is the other end of the same program. The playback library opens a ".cbv"
file, demultiplexes it and hands frames to a presenter; this library takes a
video you already have, encodes it, packages it with its captions and its
chapters, and produces the ".cbv" the player expects - in either of that
format's two flavours, from one request object - or a ".cbvmaster": the
master flavour, with the source's ALPHA CHANNEL and LOSSLESS sound.

    your source video ─► CbvAuthor.Write(request) ─► clip.cbv
      (anything ffmpeg      (ffmpeg for the pixels    (WebM-profile, or
       can decode)           and the sound; CodeBrix   the bespoke CBVF)
                             for the container)

    your source video ─► CbvAuthor.Write(request) ─► clip.cbv
      (anything the         (Video.Encoder =          (WebM-profile with
       registered engine     Av1Package: the engine    Opus, or bespoke -
       can decode)           decodes; CodeBrix         the same files,
                             encodes AND muxes, in     no ffmpeg encoder)
                             process)

    your source video ─► CbvAuthor.Write(request) ─► clip.cbvmaster
      (anything the         (the registered engine    (the master CBVF:
       registered engine     decodes; CodeBrix         alpha + FLAC)
       can decode)           encodes and muxes, in
                             process)

    live frames + sound ─► LiveAuthoringWriter ─────► .webm / .cbv /
      (WriteFrame /         (no engine, no ffmpeg:    .cbvmaster - any
       WriteAudio, e.g.      CodeBrix encodes and      of the three
       from a webcam)        muxes, in process)        flavours

WHAT EACH ENTRY POINT NEEDS ON THE MACHINE. The file-fed WebM-profile and
bespoke flavours launch ffmpeg as a child process, so they expect an encoder to
be sitting on the machine. (The master flavour is
the exception: it decodes through whichever video-processing engine the
application registered and encodes in process, so it also runs where there is
no ffmpeg - see THE MASTER FLAVOUR. The other two flavours do the same with
Video.Encoder = Av1Package, or when ffmpeg is not there - see THE BESPOKE
FLAVOUR IN PROCESS and THE WEBM-PROFILE FLAVOUR IN PROCESS.) An application that only PLAYS video
needs none of that: it needs CodeBrix.VideoPlayback, a decoder package and,
optionally, a presenter. The file-fed entry points expect ffmpeg (and a
registered engine) on the machine they run on; the live writer launches nothing
and needs nothing installed (see THE LIVE WRITER).

WHAT IT ACTUALLY DOES, AND WHY THE SHAPE IS WHAT IT IS

  * TWO FLAVOURS, ONE REQUEST. A ".cbv" file is either a constrained WebM with
    its seek index moved to the front, or the bespoke "CBVF" container. They
    share an extension because a reader sniffs the first four bytes and knows
    which it has. They share a REQUEST here for the same reason: almost every
    decision - the encoder, the frame size, the rate, the captions, the
    chapters - means the same thing either way, and the handful that do not are
    named where they differ. The bespoke flavour can also be encoded IN
    PROCESS - see THE BESPOKE FLAVOUR IN PROCESS.

  * AND A THIRD FLAVOUR FOR MASTERS. VideoAuthoringFlavour.Master writes the
    bespoke container in its version-1 form, ".cbvmaster" ("CodeBrix Video
    Mode3"): an AV1 picture, plus an ALPHA-PLANE track when the source has an
    alpha channel, plus FLAC sound - all encoded IN PROCESS from frames and
    samples the registered video-processing engine decodes, on any engine.
    See THE MASTER FLAVOUR.

  * ONE FFMPEG PASS, OR TWO AND A MUX. The WebM-profile flavour is a single
    ffmpeg command: pixels, sound and every caption file go in together and
    ffmpeg's own WebM muxer writes the result. The bespoke flavour is two
    commands into temporary files - the picture as an AV1 elementary stream in
    an IVF wrapper, the sound as an Ogg stream - which the playback library's
    own managed muxer then turns into a CBVF file together with the caption and
    chapter text. The temporary files are deleted whether the run succeeded or
    failed. Both can instead be encoded IN PROCESS, the WebM-profile file then
    written by the playback library's own managed WebM muxer - see THE
    WEBM-PROFILE FLAVOUR IN PROCESS.

  * ONE TOOL, AND ONLY ONE. FFmpeg (ffmpeg and ffprobe) is the only thing that
    has to be installed. Not mkvtoolnix, not a dav1d command-line tool, not
    Python, not anything else. Everything past the encoder is CodeBrix code.
    That is a rule of this program, not an accident of the current version, and
    a step that needed a second tool would be a step designed wrong. The
    master flavour needs even less: ffmpeg only as the desktop engine that
    decodes its source (and for its optional prepare pass), and nothing at all
    on an engine of its own. Either way ffmpeg is located and started by the
    REGISTERED engine (see REGISTER AN ENGINE), never by this package.

  * A DRY RUN THAT TOUCHES NOTHING. RenderCommands returns the exact command
    lines a request would execute, without running them, without reading the
    source, and without writing a temporary file. It works on a machine with no
    ffmpeg at all. That is what makes the arguments TESTABLE, and it is what
    lets a pipeline show its work before it spends an hour encoding. A master
    request's in-process passes are listed as settings lines (see THE MASTER
    FLAVOUR).

  * IT JUDGES WHAT IT WROTE. Every authored file is read back and checked
    against the streamable-profile rules that live in the playback library -
    the same rules the cbvinfo tool prints - and the report comes back in the
    result. By default a file that does not pass is a failure.

  * IT TELLS YOU WHAT IT COULD NOT KEEP. Two things do not survive the
    WebM-profile flavour when ffmpeg writes it, and neither is papered over:
    per-language chapter titles and the hearing-impaired caption flag. See THE
    TWO ASYMMETRIES. (Written in process, that flavour keeps both.)

Package references: the playback core; CodeBrix.VideoProcessing.Core (the
engine-neutral contract everything goes through: the in-process passes decode
through it, and the ffmpeg command lines run through its external-tools facet)
- and NOT the ffmpeg package: a desktop application references
CodeBrix.VideoProcessing itself and registers it, an Android application
references CodeBrix.VideoProcessing.Android instead; and the four
ENCODER packages the in-process passes write with - CodeBrix.VideoEncoding.Av1
(picture and alpha plane), CodeBrix.Audio.FlacWriter (the master flavour's
lossless sound), CodeBrix.Audio.Vorbis (the bespoke flavour's sound when it is
encoded in process) and CodeBrix.Audio.Opus, for its ENCODER only (the
WebM-profile flavour's sound when it is encoded in process). No SkiaSharp, no
decoder, no presenter, and nothing is ever registered for playback: this library
writes files, it does not play them or draw them. The live writer uses the same
four encoder packages and the core's muxers, and nothing else.

Target framework: .NET 10 or later. License: MIT.


INSTALLATION
============
    dotnet add package CodeBrix.VideoPlayback.Authoring.MitLicenseForever

Or in a project file:

    <PackageReference Include="CodeBrix.VideoPlayback.Authoring.MitLicenseForever" Version="*" />

That pulls in CodeBrix.VideoPlayback (and, through it, CodeBrix.Audio.Core),
CodeBrix.VideoProcessing.Core, and the AV1, FLAC, Vorbis and Opus encoder
packages (which carry their own encoders for every supported platform - nothing
to install for them). It does NOT pull in an engine: add the one for your
platform and register it (see REGISTER AN ENGINE) -

    dotnet add package CodeBrix.VideoProcessing.MitLicenseForever          (desktop)
    dotnet add package CodeBrix.VideoProcessing.Android.MitLicenseForever  (Android)

Then, on the desktop, install FFMPEG on the machine that will run the authoring,
built with the encoders you intend to name:

    sudo apt install ffmpeg          (a Debian-based machine)
    ffmpeg -encoders | grep -E 'libsvtav1|libaom-av1|libopus|libvorbis'

The library never downloads or installs anything. If ffmpeg is somewhere other
than the PATH, point the ffmpeg ENGINE at it once at start-up - the engine reads
this setting when it locates ffmpeg for authoring; this package does not:

    using CodeBrix.VideoProcessing;
    GlobalFFOptions.Configure(o => o.BinaryFolder = "/opt/ffmpeg/bin");
    CodeBrixVideoProcessing.Register();

CbvAuthor.TryVerifyTools(out string problem) answers "is it there?" without
throwing, and the message it hands back names both binaries and every place the
engine looked for them (its own account - for the ffmpeg engine "in
'<folder>/x64', then in '<folder>', and then on the PATH", or "on the PATH").

CbvAuthor.TryVerifyTools(out string problem, out IReadOnlyList<string> warnings)
also lists the encoders this library can ask for that the build LACKS - above all
a missing SVT-AV1 (libsvtav1), the default AV1 encoder, which the Windows
"essentials" builds do not carry. A missing encoder is a warning, never a failed
check: see AV1 WITHOUT SVT-AV1 under VideoAuthoringRequest.

WHAT NOT TO INSTALL. Nothing else. An application that only plays video does not
need this package at all.


KEY NAMESPACES / USINGS
=======================
    using CodeBrix.VideoPlayback.Authoring;           // CbvAuthor, the request,
                                                      //   the result, the flavour
    using CodeBrix.VideoPlayback.Authoring.Encoding;  // the video and audio settings,
                                                      //   frame sizes, encoder names
    using CodeBrix.VideoPlayback.Authoring.Captions;  // AuthoringCaptionInput
    using CodeBrix.VideoPlayback.Authoring.Effects;   // AuthoringLutInput, AuthoringColorGrading
    using CodeBrix.VideoPlayback.Authoring.Presets;   // the device-class table
    using CodeBrix.VideoPlayback.Authoring.Commands;  // AuthoringCommand, AuthoringProgress
    using CodeBrix.VideoPlayback.Authoring.Export;    // VideoExporter, VideoExportRequest, ExportBackdrop
    using CodeBrix.VideoPlayback.Authoring.Live;      // LiveAuthoringWriter, LiveAuthoringRequest,
                                                      //   LiveVideoSettings, LiveAuthoringStatus,
                                                      //   LiveAuthoringResult

And, from the playback library, for the types this one borrows rather than
duplicates:

    using CodeBrix.VideoPlayback.Captions;            // CaptionTrackFlags
    using CodeBrix.VideoPlayback.Containers;          // StreamableProfileReport
    using CodeBrix.VideoPlayback.Containers.Cbv;      // CbvAuthoringResult (the mux summary)
    using CodeBrix.VideoPlayback.Containers.Matroska; // MatroskaAuthoringResult (the in-process
                                                      //   WebM-profile mux summary)


CORE API REFERENCE
==================

CbvAuthor (static) - the whole front door
------------------------------------------
    IReadOnlyList<AuthoringCommand> RenderCommands(VideoAuthoringRequest request)
        The dry run. Validates the request, resolves the colour-grade chain to
        the one file ffmpeg would look up, and renders the command lines. Reads
        nothing, writes nothing, needs no ffmpeg - but does need a registered
        engine, whose kind decides which path it renders. One command for a WebM-profile
        file, two for a bespoke one (one when its audio is left out). A master
        file lists its in-process passes as settings lines, preceded by the
        ffmpeg prepare pass when the request needs one - see THE MASTER FLAVOUR;
        so does a bespoke or WebM-profile file encoded in process, the latter
        with its mux listed last - see THE WEBM-PROFILE FLAVOUR IN PROCESS.

    VideoAuthoringResult Write(VideoAuthoringRequest request)
        The real run. Validates, checks that ffmpeg is there (for a master file,
        or any file encoded in process: that an engine is there - see THE MASTER
        FLAVOUR), composes the grade
        chain if it needs composing, encodes, muxes where muxing is needed,
        deletes every temporary file, reads the finished file back and checks it
        against the streamable profile. It watches request.CancellationToken
        throughout and throws OperationCanceledException if it is cancelled,
        having deleted the part-written output.

    bool TryVerifyTools(out string problem)
    void VerifyTools()
        Is ffmpeg installed? Asked of the REGISTERED engine's external tools. The
        message names ffmpeg AND ffprobe and says where the engine looked for
        them; with no engine registered, or an engine without external tools
        (Android's), it says that instead.

    bool TryVerifyTools(out string problem, out IReadOnlyList<string> warnings)
    void VerifyTools(out IReadOnlyList<string> warnings)
        The same check, plus one warning per encoder this library can ask for
        that the build does not have - libsvtav1, libaom-av1, libopus,
        libvorbis - each saying what will fail and what to do about it. A
        missing encoder never makes the check fail or throw. The master flavour
        asks the installed ffmpeg for no encoder at all, so nothing here is
        about it.

  Everything throws VideoAuthoringException, which derives from the playback
  library's VideoPlaybackException, so one catch covers the family. Every message
  names the piece involved.

  A FAILED FFMPEG PASS reads "The video pass failed. The command was: ffmpeg ...",
  followed by a line with ffmpeg's exit code and then the last lines ffmpeg wrote
  to its error stream (there is no InnerException for a non-zero exit). When
  FFmpeg said it did not have an encoder the pass asked for ("Unknown encoder
  '...'" on its error stream) an explanation sits between the first two
  sentences. For libsvtav1 it says the SVT-AV1 library is not
  present or could not be found, and names AllowAv1EncoderFallback, so a caller
  that logs only Message still sees the cause and the cure.


VideoAuthoringRequest - one file's worth of decisions
-----------------------------------------------------
    VideoAuthoringFlavour Flavour            WebMProfile (default) | Bespoke
    string SourcePath                        what to encode from
    string OutputPath                        where the finished file goes
    AuthoringVideoSettings Video             the picture (see below)
    AuthoringAudioSettings Audio             the sound (see below)
    IList<AuthoringCaptionInput> Captions    the text tracks
    string ChaptersPath                      an ffmetadata file, or null
    string Title                             the file's title, or null (unset)

    AuthoringContainerFormat Container       WebM (default) | Matroska
    bool CuesToFront                         true by default
    bool SelectStreamsExplicitly             true by default
    bool CopySourceMetadata                  false by default
    bool RequireNoExtraPlaybackPackages      false by default
    bool AllowAv1EncoderFallback             false by default
    bool ValidateProfile                     true by default
    bool FailWhenProfileFails                true by default
    string TemporaryFolder                   null means the system's own
    TimeSpan SourceDuration                  needed for progress
    Action<AuthoringProgress> ProgressCallback
    CancellationToken CancellationToken      None by default

  Title IS THE FILE'S TITLE, AND ONLY THE WEBM-PROFILE FLAVOUR HAS ONE. On the
  ffmpeg pass it is "-metadata title=<Title>", in process the Matroska Info
  Title; either way it wins over the chapter file's file-level "title=" line,
  which is the title otherwise. It is emitted ONLY when set, so a request
  without it renders the same line as ever. The bespoke and master containers
  carry chapter titles but no file title (the format was not changed for it):
  Title is not written there, and the result carries a note saying so.

  THE WEBM-PROFILE FFMPEG PASS NAMES ITS TRACKS TOO. Audio.Language,
  Audio.Name and Video.TrackName become "-metadata:s:a:0 language=",
  "-metadata:s:a:0 title=" and "-metadata:s:v:0 title=" - each ONLY when set
  (the sound's only when there is sound) - exactly what the bespoke muxer and
  the in-process Matroska muxer already wrote.

  CancellationToken STOPS A RUN IN PROGRESS. Write watches it between stages and
  through every ffmpeg pass, so a cancel lands within moments instead of at the
  end of the encode:

      using CancellationTokenSource cancellation = new CancellationTokenSource();
      request.CancellationToken = cancellation.Token;
      // ... from the Cancel button:
      cancellation.Cancel();

  The child process is KILLED OUTRIGHT rather than asked to quit tidily. ffmpeg
  offers a graceful "q" quit and it is deliberately not used: it hangs on the
  machine this library is developed on, which would turn a cancel into a wait of
  unbounded length, and the file being written is being thrown away in any case.
  The partly written output file is DELETED - a half-written video file is worse
  than none, because it looks playable - the intermediate files are deleted just
  as they are after any run, and OperationCanceledException is thrown, which is
  the ordinary .NET contract. An effective colour table the request asked to KEEP
  is left alone: it was written whole before any encoding began. RenderCommands
  checks the token once and never again; a dry run starts nothing.

  Container and CuesToFront are WebM-profile settings; the bespoke flavour
  writes its own container and is index-first by construction. Setting Container
  to Matroska and CuesToFront to false produces an ORDINARY .mkv - useful as a
  negative control, and it will not pass the profile, so pair it with
  FailWhenProfileFails = false.

  SelectStreamsExplicitly renders `-map 0:v:0 -map 0:a:0` instead of leaving the
  choice to ffmpeg. Leave it on: a phone recording carries a third, timed-metadata
  stream that nothing downstream wants. With it OFF the line carries `-sn`
  instead, because ffmpeg's automatic selection would otherwise also take the
  source's first subtitle stream and push it through a subtitle encoder nobody
  asked for. And the moment the request has Captions, the picture and the sound
  are mapped explicitly whatever the switch says: any -map on an output turns
  ffmpeg's automatic selection off for that output, and without this a request
  with the switch off and one caption produced a file holding the caption track
  and nothing else (measured).

  CopySourceMetadata off renders `-map_metadata -1` and drops the recording's
  creation time and device strings. A chapter file is an extra input named by
  BOTH `-map_metadata` and `-map_chapters`, so the file's chapters are the ones
  written even when the source carries chapters of its own. See WHAT IS TAKEN
  FROM THE SOURCE.

  RequireNoExtraPlaybackPackages refuses a WEBM-PROFILE request whose audio would
  be Opus. Opus needs the PLAYING application to reference CodeBrix.Audio.Opus and
  call CodeBrixAudioOpus.Register(); Vorbis needs nothing. Set it when the point of
  the file is that the shipped application carries no Opus binary at all, and the
  refusal happens at authoring time rather than on a customer's machine. It is not
  needed for a BESPOKE request, and setting it there changes nothing: a bespoke
  file never carries Opus in the first place - see THE ONE RULE ABOUT SOUND below.

  AV1 WITHOUT SVT-AV1 - AllowAv1EncoderFallback. The default video encoder is
  SVT-AV1 (libsvtav1), and not every ffmpeg build has it: the Windows "essentials"
  builds carry libaom (libaom-av1) and NOT libsvtav1. On such a build a request
  for the default encoder FAILS, with a message like:

      The video pass failed. The SVT-AV1 encoder library (libsvtav1) is not
      present on this machine, or the ffmpeg being used could not find it. To
      author AV1 without installing anything, opt in to the libaom-av1
      fallback: set AllowAv1EncoderFallback = true on the
      VideoAuthoringRequest. Or ask for libaom-av1 outright with Video.Encoder
      = AuthoringVideoEncoder.LibAomAv1, or install an ffmpeg build that
      includes libsvtav1. The command was: ffmpeg ...
      ffmpeg exited with code 1. The end of what it wrote to its error stream:
      ...

  Setting AllowAv1EncoderFallback = true lets the pass that asked for libsvtav1
  be rewritten for libaom-av1 just before ffmpeg starts - but only when the build
  has no libsvtav1 and does have libaom-av1. The speed preset becomes libaom's
  -cpu-used, capped at 8, and -b:v 0 follows the rate factor. A build that HAS
  SVT-AV1 is left completely alone, so the switch is safe to set everywhere.
  Afterwards:
      result.Commands   holds the line that REALLY ran, naming libaom-av1
      result.Notes      carries "video pass: ..." / "one pass: ..." lines
                        saying what was changed
      RenderCommands    is a dry run, cannot know what the build has, and goes
                        on rendering the line the request asked for
  The request's switch is the ONLY one: the ffmpeg package's process-wide
  GlobalFFOptions.AllowAv1EncoderFallback does NOT apply to authoring (this
  package composes its own lines, runs them through the engine's tools and does
  the rewrite itself). If the fallback is on and still cannot help - the build
  has no libaom-av1 either - the failure message says so instead. libaom is far
  slower than SVT-AV1 and the same rate factor does not give identical quality,
  so the switch is off by default.


AuthoringVideoSettings - the picture
-------------------------------------
    AuthoringVideoEncoder Encoder            LibSvtAv1 (default) | LibAomAv1 |
                                             Av1Package (bespoke and
                                             WebM-profile: in process)
    int SpeedPreset                          0..13; 6 by default
    int ConstantRateFactor                   0..63; 30 by default
    AuthoringFrameSize FrameSize             Source by default
    string ScalerFlags                       "lanczos" by default
    double FrameRate                         0 leaves the source's own alone
    AuthoringFrameRateMode FrameRateMode     Encoder (default) | Filter
    int KeyframeIntervalFrames               0 leaves the encoder's default
    bool AutoRotate                          true by default
    IList<AuthoringLutInput> Luts            the colour grade, in order
    string ComposedLutPath                   keep the effective table here
    string TrackName                         every flavour (the WebM-profile
                                             ffmpeg pass: -metadata:s:v:0 title=)
    AuthoringAlphaMode Alpha                 Auto (default) | Include | Exclude;
                                             master flavour only
    bool FillTransparentPixels               true by default; master flavour
                                             with alpha only
    int? AlphaConstantRateFactor             null = six below ConstantRateFactor
    int BitDepth                             8 (default) or 10; 10 is master
                                             only, 12 is refused

    const string PixelFormat = "yuv420p"     NOT a setting - see below
    const int DefaultBitDepth = 8

  THE PIXEL FORMAT IS PINNED. Every file this library authors is 4:2:0, 8-bit
  by default, which is what the streamable profile recommends and what every
  decoder and every display path handles without a conversion nobody asked for.
  The chain pins it twice - as the last filter and as the encoder's -pix_fmt -
  so neither an unusual source nor a filter that hands on RGB can change it. A
  MASTER may be 10-bit instead (BitDepth = 10, see TEN-BIT MASTERS); the
  WebM-profile and bespoke files are 8-bit by decision, and BitDepth = 10 on
  either is refused before anything runs.

  THE SPEED PRESET means -preset for SVT-AV1 (0 slowest and best, 13 fastest and
  worst) and -cpu-used for libaom (0..8). libaom also needs -b:v 0 for the rate
  factor to take effect; this library emits it for you.

  THE FRAME SIZE has three shapes:
        AuthoringFrameSize.Source            no scale filter at all
        AuthoringFrameSize.Exact(w, h)       both numbers, both even
        AuthoringFrameSize.LongSide(n)       n on the longer side, aspect kept
        AuthoringFrameSize.ShortSide(n)      n on the shorter side, aspect kept
    The aspect-preserving forms render an ffmpeg expression rather than a
    number, so they still need no probe of the source: one rung table row -
    "1080 on the long side" - serves a landscape clip and a portrait one. Odd
    dimensions are refused: 4:2:0 chroma has half as many samples per axis, so
    an odd dimension has nowhere to put the last one.

  THE FRAME RATE is always ffmpeg's fps filter (fps=N), which drops and
  duplicates whole frames and makes the output constant-frame-rate - so a
  keyframe interval in FRAMES means a fixed number of seconds. FrameRateMode
  only decides WHERE in the chain it sits: Encoder (the default) puts it at the
  output end, after the grade and ahead of the final format; Filter puts it
  straight after the scale, so a lookup is never computed for a frame that is
  about to be thrown away. Both modes keep the SAME frames, and on an engine
  without ffmpeg the in-process shaping keeps those same frames too (Encoder
  earns a note there, because in process the frames are always dropped before
  the grade). Lowering 10 frames a second to 5 over a 2-second clip gives 10
  frames on every path.

  AUTOROTATE is an INPUT option, and the library puts it where ffmpeg will honour
  it - before the -i it belongs to. With it on, a portrait phone recording comes
  out with TRUE portrait pixels and no rotation left for a player to apply. A clip
  marked as MIRRORED (some front cameras do that) is flipped the same way.

  THE ONE FILTER CHAIN, and the order it is built in:
        1. scale     the resample first, so everything after works on less
        2. fps       in Filter mode; drops frames before the expensive part
        3. lut3d     the colour grade; ffmpeg's lookup works in RGB and inserts
                     the conversion itself, exactly as the playback presenter
                     applies its own lookup to RGB after the same conversion
        (3a. fps     in Encoder mode, the same filter at the output end)
        4. format    LAST, so the encoder is handed 8-bit 4:2:0 whatever the
                     chain did
    ffmpeg keeps only the last -vf it is given, so there is exactly one, always.

  ON AN ENGINE WITHOUT FFMPEG (Android's, a frame-buffer device's) the in-process
  flavours run the SAME steps IN PROCESS, in the same order - rotate (ffmpeg
  turns the picture while decoding, ahead of every filter), scale, fps, grade -
  through the playback core's managed primitives (CodeBrix.VideoPlayback.
  Processing: FrameRotator, FrameScaler, FrameRateResampler, PlanarLutGrader).
  How each setting is read there:
        FrameSize      the same three shapes; LongSide / ShortSide round the
                       free side to the nearest pair exactly as ffmpeg's -2
        ScalerFlags    the first "lanczos" (Lanczos-3) or "bilinear" token
                       picks the kernel; every other token steers ffmpeg only
                       and earns a note; flags naming neither get the managed
                       default (Lanczos when a side shrinks, else bilinear)
        FrameRate      the decimal becomes the fraction ffmpeg makes of it
                       (29.97 -> 2997/100); frames are dropped and duplicated
                       exactly as ffmpeg's fps filter does, in BOTH
                       FrameRateModes - the frames the ffmpeg path keeps too
                       (Encoder earns a note: in process the drop is always
                       before the grade)
        Luts           the same chain, composed by the same composer, read as a
                       3-D table and applied tetrahedrally in YUV with the
                       matrix the engine reports (untagged = BT.601, as ffmpeg's
                       scaler assumes); a BT.2020 picture is refused
        AutoRotate     the engine's mirror (a top-to-bottom flip of the stored
                       picture) and then its clockwise rotation, both exact; a
                       4:2:0 picture with an odd side cannot be turned a quarter
                       and is refused with the reason (AutoRotate = false
                       authors it as stored)
  The alpha plane gets the same turn, scale and frame-rate conversion - never
  the grade - so the colour and alpha passes stay in lock step. Measured against
  the ffmpeg prepare pass on the same pixels: rotation and frame selection
  exact, timestamps exact, scaling within a few levels at hard edges (mean well
  under one), grading within a few levels of luma (wider in 10-bit chroma, where
  ffmpeg's own conversion round lut3d is the coarser one). The ffmpeg engine
  keeps its prepare pass as the default.


AuthoringAudioSettings - the sound
-----------------------------------
    AuthoringAudioCodec Codec                Default | LibOpus | LibVorbis | Flac
    bool Include                             true by default
    int BitrateKilobitsPerSecond             128 by default
    double? VorbisQuality                    null means rate-control by bit rate
    int SampleRateHz                         48000 by default
    int Channels                             2 by default
    string Language                          a well-formed BCP 47 tag, or null
    string Name                              a menu name, or null
    int FlacBitDepth                         16 (default) or 24; master only
    bool Silent                              false by default; master only

  IN PROCESS, THE WEBM-PROFILE FLAVOUR'S SOUND IS OPUS AT 48000 Hz, MONO OR
  STEREO. BitrateKilobitsPerSecond means what -b:a means to libopus: the target
  of the whole stream, all channels together, variable bit rate, complexity 10,
  general audio. SampleRateHz is not used for Opus (it codes at 48000 Hz; the
  result says so when another rate was asked for), and more than two Channels
  is refused there. Vorbis in a WebM document is refused in process - Mode1 is
  WebM with Opus - and allowed in a Matroska document (Container = Matroska),
  with the bespoke flavour's Vorbis rules.

  SILENT IS A MASTER-FILE FLAG. Audio.Silent = true says the master file is
  silent BY INTENT: no audio pass runs (whatever Include says, and the codec is
  not judged), no audio track is written, and the file carries the bespoke
  container's Silent header flag (format version 1) - CbvReader.IsSilent and
  VideoPlaybackSession.IsSilent read it back. The dry run lists
  "audio pass: silent - ..." where the FLAC pass would be. On the WebM-profile
  or bespoke flavour it is refused before anything runs; there, a file without
  sound is Include = false. A file with no audio track and no flag is silent by
  absence, and players treat the two alike.

  DEFAULT RESOLVES PER FLAVOUR: Opus for a WebM-profile file, which is what the
  wider world expects of a WebM, Vorbis for a bespoke one, which is the
  flavour an application ships inside itself, and FLAC for a master one. FLAC
  is the ONLY codec a master file takes, and it is refused in the other two
  flavours. That is the whole reason for the
  split - a Vorbis file needs no codec package beyond the core (sound output on
  the desktop still needs CodeBrix.Audio).

  THE ONE RULE ABOUT SOUND: A BESPOKE ".cbv" NEVER CARRIES OPUS. That flavour
  exists so that the file plays with CodeBrix.VideoPlayback - whose one
  dependency, CodeBrix.Audio.Core, has Vorbis built in - plus a video decoder
  package, and NOTHING else. Opus would need the playing application to reference
  CodeBrix.Audio.Opus and call CodeBrixAudioOpus.Register(), which is one package
  more than the flavour promises, so a bespoke request that asks for Opus is
  REFUSED - always, whatever the switches say, before anything runs. Opus is
  fully supported, and is the DEFAULT, in the WEBM-PROFILE flavour, which is the
  one to author for the web. The headless cbvmux tool holds the same line and
  refuses an Ogg Opus input.

  A LANGUAGE TAG MUST BE WELL FORMED. Audio.Language, when it is set, and every
  AuthoringCaptionInput.Language, which is never optional, are checked for BCP 47
  SHAPE before anything runs: hyphen-separated subtags of letters and digits, the
  first of them two to eight letters. The registry itself is not consulted, so an
  unusual but well-formed tag is accepted - what is caught is the common mistake.
  "en", "en-GB" and "zh-Hant-TW" pass; "en_GB", "english" and "e" are REFUSED
  with VideoAuthoringException before any process starts. Never an underscore.

  FFMPEG'S BUILT-IN vorbis ENCODER IS NEVER NAMED. It is experimental and poor.
  This library asks for libvorbis, always.

  THE BIT RATE HAS A BAND, AND IT IS libvorbis's, NOT THIS LIBRARY'S. libvorbis
  opens only BETWEEN a floor and a ceiling that both depend on the sample rate
  AND the channel count, and it refuses at SETUP - the run would die part-way
  through with ffmpeg's own message. A request that names a bit rate outside the
  band for its rate and channel count is refused HERE instead, before any process
  starts, and the message names the band. The bands, MEASURED against a current
  ffmpeg's libvorbis rather than assumed (kbit/s, by channel count;
  "none" means no bit rate in this library's whole 6..512 range was accepted):

                   1        2        3        4        5        6        7        8
       8000    8..42   12..84  24..126  32..168  40..210  48..252  56..294  64..336
      11025   12..50  16..100  36..150  48..200  60..250  72..300  84..350  96..400
      12000   12..50  16..100  36..150  48..200  60..250  72..300  84..350  96..400
      16000  16..100  24..200  48..300  64..400  80..500  96..512 112..512 128..512
      22050   16..90  30..180  48..270  64..360  80..450  96..512 112..512 128..512
      24000   16..90  30..180  48..270  64..360  80..450  96..512 112..512 128..512
      32000  30..190  36..380  90..512 120..512 150..512 180..512 210..512 240..512
      44100  32..240  45..500  96..512 128..512 160..512  84..512 224..512 256..512
      48000  32..240  45..500  96..512 128..512 160..512  84..512 224..512 256..512
      64000     none     none     none     none     none  84..512     none     none
      88200     none     none     none     none     none     none     none     none
      96000     none     none     none     none     none     none     none     none
     176400     none     none     none     none     none     none     none     none
     192000     none     none     none     none     none     none     none     none

  Every band came out CONTIGUOUS: every value between the floor and the ceiling
  opened and every value outside it failed. Three of the numbers surprise people,
  so they are stated rather than smoothed. 48 kHz STEREO opens from 45 kbit/s,
  and not from a higher floor such as 64 or 96. SIX channels
  at 44.1 or 48 kHz open LOWER than five do, because libvorbis has a coupled 5.1
  setup that the odd channel counts do not get. And below 16 kHz the CEILING is
  low enough to matter: 8 kHz stereo tops out at 84 kbit/s, so this library's own
  maximum of 512 is refused there by the encoder.

  ABOVE 48 kHz THE BIT-RATE MODE MOSTLY DOES NOT OPEN AT ALL, and that is now
  refused up front too. At 88.2, 96, 176.4 and 192 kHz nothing opened at any
  channel count at any bit rate - 4,056 attempts per rate, all refused - and at
  64 kHz only the coupled six-channel setup opened, from 84 kbit/s up. A request
  naming a bit rate at one of those rates is refused with a message that says the
  bit-rate mode does not open there and points at VorbisQuality; the 64 kHz
  six-channel band is enforced as an ordinary band, floor and ceiling. Author
  high-rate sound with VorbisQuality, or resample to 48 kHz - which is what the
  default does.

  THE CHECKS ARE APPLIED ONLY AT THE MEASURED SAMPLE RATES, the ones in that
  table. The bands do not move smoothly with the rate, so a value guessed between
  two rows could refuse something libvorbis would have accepted; an unmeasured
  rate therefore behaves exactly as it did before, and the failure stays ffmpeg's.

  THE QUALITY PATH HAS NEITHER FLOOR NOR CEILING. Set VorbisQuality and the bit
  rate is not emitted at all; -q:a opened at every rate and channel count in the
  sweep, INCLUDING every rate above 48 kHz. That is why every refusal above
  points at it. Fewer channels is the other way out of a floor, and a higher
  sample rate the way out of a ceiling.

  NONE OF THIS APPLIES TO OPUS, which has no such bands and is never held to
  them.


AuthoringCaptionInput - one text track
---------------------------------------
    new AuthoringCaptionInput(path, language, name = null,
                              flags = CaptionTrackFlags.None)
        string Path         string Language      string Name
        CaptionTrackFlags Flags     bool IsWebVtt

  EVERY CAPTION TRACK NEEDS A LANGUAGE, and it must be a WELL-FORMED BCP 47 tag.
  A blank or malformed one is refused up front, with the offending track's path
  named, because that tag is how a player's subtitle menu names the track.

  The flags are the playback library's own: Default, Forced, HearingImpaired.
  The bespoke flavour reads WebVTT (.vtt) and SubRip (.srt); the WebM-profile
  flavour takes WebVTT ONLY, and says so rather than producing a file ffmpeg
  would have refused.

  CAPTION TRACKS ARE COPIED, NEVER RE-ENCODED. The command carries `-c:s copy`.
  ffmpeg's webvtt ENCODER discards cue identifiers and positioning settings, so a
  track that went through it would arrive stripped of the parts a player needs.


CodeBrixVideoPlaybackAuthoring - ".cube" files during PLAYBACK
--------------------------------------------------------------
    static void RegisterColorGrading()

  The playback library reads no ".cube" file on its own. An application that
  previews one calls this once, at start-up, and LutEffect.FromCubeFile works:

      CodeBrixVideoPlaybackAuthoring.RegisterColorGrading();
      presenter.Effects.Add(LutEffect.FromCubeFile("teal.cube", 60));

  This is separate from the video-processing engine: previewing needs no engine,
  and authoring reads a request's tables without this call. AuthoringColorGrading (…Effects) carries
  grades made in code with CodeBrix.Imaging.ViewTransforms.Luts over to playback:

      static LutEffect CreateEffect(LutLayer layer)     table, curves, or both
      static Lut3D     ToPlaybackTable(Lut3D table)     Imaging's table -> playback's

  Both libraries have a type called Lut3D. Where one file needs both, name one of
  them with a using alias.


AuthoringLutInput - one step of a colour grade
-----------------------------------------------
    new AuthoringLutInput(cubePath, applyAtPercent = 100)
        string Path      double ApplyAtPercent      bool HasEffect

  A chain of these is folded into ONE effective table by CodeBrix.Imaging's
  LutComposer - the same code playback reads ".cube" files with once
  RegisterColorGrading() has been called (below) - so a grade baked into a file and the same grade applied live are the same
  arithmetic and therefore the same colour.

  ONE table at 100 percent is handed to ffmpeg as it stands; there is nothing to
  compose. Anything else - two tables, or one at some other percentage - is
  composed and written to a temporary ".cube" file, which ffmpeg looks up and
  the run then deletes. The result records what was composed:
  ComposedLutTitle and ComposedLutSize.

  A table applied at 0 percent is skipped entirely.

  KEEPING THE TABLE THE FILE WAS GRADED WITH. Set Video.ComposedLutPath and the
  run leaves the ONE effective table behind for you:

      request.Video.Luts.Add(new AuthoringLutInput("film-stock.cube", 70));
      request.Video.Luts.Add(new AuthoringLutInput("cool-shadows.cube", 40));
      request.Video.ComposedLutPath = "grades/intro.effective.cube";

      VideoAuthoringResult result = CbvAuthor.Write(request);
      Console.WriteLine(result.ComposedLutPath);   // grades/intro.effective.cube

  The path means the same thing whatever the chain was - "the table this file was
  graded with" - and it is populated whenever the request carried any grade at
  all. It gets there by two routes, and the difference is visible:

    * WHEN THE CHAIN COMPOSES - two or more tables, or one at any percentage
      other than 100 - the folded table is written to exactly that path and
      ffmpeg's lookup reads it FROM there. What is on the disk afterwards is the
      file the encode consumed, byte for byte, not a copy written afterwards, and
      the rendered command line names that path.

    * WHEN ONE TABLE IS USED AT FULL STRENGTH there is nothing to fold: ffmpeg
      reads your own file and the command line goes on naming THAT file. A
      byte-for-byte COPY of it is placed at the kept path, so the property still
      holds the table the picture was graded with. ComposedLutSize is 0 and
      ComposedLutTitle is null in that case, which is how the two are told apart.

  So it is the thing to inspect, to diff against last week's grade, or to commit
  beside the video it produced. Any folder in the path is created. A composed
  table reads back through CodeBrix.Imaging's CubeLutFile.ReadFile and
  holds what LutComposer.Compose would have produced from the same chain, written
  in the invariant culture like every other table this family writes.

  A REQUEST WITH NO GRADE KEEPS NOTHING. With an empty Luts list there is no
  table to record, nothing is written whatever this is set to, and the result's
  ComposedLutPath is null. RenderCommands writes nothing in any case, because a
  dry run touches no disk. Leaving the setting unset changes nothing whatsoever:
  a composed table is then a temporary file and is deleted exactly as it always
  was.


VideoAuthoringResult - what came out
-------------------------------------
    string OutputPath                        long SizeInBytes
    VideoAuthoringFlavour Flavour            TimeSpan Elapsed
    IReadOnlyList<AuthoringCommand> Commands the lines that actually ran -
                                             after any AV1 fallback rewrite
    StreamableProfileReport Profile          null when validation was switched off
    bool PassesProfile
    CbvAuthoringResult Mux                   bespoke and master; frame and
                                             packet counts
    MatroskaAuthoringResult MatroskaMux      WebM-profile in process only:
                                             tracks, clusters, cue points,
                                             chapters, the muxer's own notices
    IReadOnlyList<string> Notes              what could not be kept, and what
                                             the source had that was left behind
    string ComposedLutTitle                  int ComposedLutSize
    string ComposedLutPath                   where the effective table was kept


DeviceClassPresets - starting numbers, not limits
--------------------------------------------------
    DeviceClassPresets.Desktop4K     3840 long side, preset 6, crf 28, 128 kbit/s
    DeviceClassPresets.Pi1080p       1920 long side, preset 5, crf 26, 128 kbit/s
    DeviceClassPresets.RiscV720p     1280 long side, preset 4, crf 24,  96 kbit/s
    DeviceClassPresets.All / For(DeviceClass)
    preset.ApplyTo(request)          writes its four numbers and returns the request

  The two rules the table encodes: the speed preset gets FASTER as the frame
  gets bigger, because encode cost scales with the pixel count and that keeps a
  whole ladder's wall clock level; and the rate factor gets LOWER as the frame
  gets smaller, because AV1's rate factor is resolution-relative and the same
  number looks better the more pixels are hiding the error.

  They are a starting point. Apply one and then override anything.


THE MASTER FLAVOUR (.cbvmaster, "CodeBrix Video Mode3")
=======================================================
A master file is the bespoke container at format version 1. It is written IN
PROCESS: the source is DECODED through the video-processing engine the
application registered (VideoProcessors in CodeBrix.VideoProcessing.Core - with
none registered the run is refused, see REGISTER AN ENGINE; the library never
registers one itself), and ENCODED by the AV1 and FLAC encoder packages this library
references. Up to four passes, then the same managed muxer:

  0. THE PREPARE PASS - ffmpeg, and only when it is needed. The engine delivers
     the source's frames as they are stored, so anything that RESHAPES them is
     done first by one ffmpeg command writing a LOSSLESS intermediate (FFV1 in
     Matroska, yuva420p when alpha is carried, yuv420p otherwise, no sound)
     through the same filter chain the bespoke flavour uses - scale, fps,
     lut3d, then format - except that its scale flags gain
     accurate_rnd+full_chroma_int (exact rounding and full chroma
     interpolation; flags the request already names are not repeated). It runs when the request sets ANY of:
         Video.FrameSize       (anything but Source)
         Video.FrameRate       (above 0, in either FrameRateMode)
         Video.Luts            (a grade that is not empty)
         Video.AutoRotate      (true, and the source is rotated or mirrored)
     and never otherwise: a request that needs none of them reads the source
     directly. The intermediate is large; it lives in TemporaryFolder and is
     deleted like every other intermediate. The prepare pass needs the ffmpeg
     engine; ON ANY OTHER ENGINE the same settings are served IN PROCESS
     instead - no intermediate, the shaping wrapped round the video and alpha
     passes' own decodes (see ON AN ENGINE WITHOUT FFMPEG, above). At
     BitDepth = 10 the intermediate is yuva420p10le / yuv420p10le.
  1. THE VIDEO PASS - the picture as 4:2:0 AV1 (8-bit, or 10-bit with
     Video.BitDepth = 10) into an IVF: good-quality
     usage, cq-level = Video.ConstantRateFactor (the same 0..63 number ffmpeg's
     -crf hands libaom), cpu-used = Video.SpeedPreset capped at 8, at most
     KeyframeIntervalFrames between key frames, colour tags from the source.
     Video.Encoder and AllowAv1EncoderFallback do not apply. When the file
     carries alpha, FULLY transparent pixels first take the colour of the
     nearest visible one (see THE TRANSPARENT-PIXEL FILL). 4:2:0 AV1 needs EVEN
     dimensions: an odd last column and/or row is CROPPED away (never
     resampled) - in the alpha pass too, so both planes stay the same size - and
     result.Notes says exactly what was cropped. (A picture 1 pixel wide or high
     is refused.) Set FrameSize to choose the size instead.
  2. THE ALPHA PASS - only when the file carries alpha. The source is decoded a
     SECOND time and its alpha channel encoded as a MONOCHROME, FULL-range AV1
     stream (at the picture's bit depth; fully opaque is 255, or 1023 at 10
     bits) at AlphaConstantRateFactor (by default six below the picture's: an
     error in an edge shows more in the alpha than in the colour), in realtime
     usage with no key frame of the encoder's own and a key frame FORCED on
     exactly the frames that are key frames in the picture. The frame counts
     and key frames are compared before muxing, and the muxer checks again; a
     mismatch fails the run naming the frame, and nothing is written.
  3. THE AUDIO PASS - the source's first sound stream, decoded by the engine at
     Audio.SampleRateHz and Audio.Channels and encoded as lossless FLAC at
     FlacBitDepth (16 or 24), one packet per FLAC frame, straight into the
     muxer. The stream header is checked before it is stored: "fLaC", a
     34-byte STREAMINFO first, the last-block flag on the last block, and the
     final sample count. A 16-bit source comes out sample for sample.

THE DRY RUN of a master request lists one AuthoringCommand per pass. The
prepare pass, when the request's own settings need it, is a real ffmpeg command
(RunsFFmpeg = true) on the ffmpeg engine; on any other engine it is one
"prepare pass" line per in-process step instead, RunsFFmpeg = false, in the
order they run:
    flip vertical                             (real runs only - a mirrored source)
    rotate <90|180|270>                       (real runs only - the source decides)
    scale <WxH|long-side-N|short-side-N> <lanczos3|bilinear|default-filter>
    fps <num>/<den> drop/dup
    grade "<chain>" [<N>-node ]tetrahedral    (the node count once the table is read)
and the video pass then reads the source itself. The in-process passes have
RunsFFmpeg = false and an Arguments string that is a SETTINGS LINE, always in
this shape:
    video  av1 i420 <8|10>-bit <size> good-quality cq-level <crf> cpu-used <n>
           keyint <frames|auto>[ fill-transparent-pixels] <- <input> -> <ivf>
    alpha  av1 gray <8|10>-bit <size> full-range realtime cq-level <crf>
           cpu-used <n> key-frames-of-video-pass
           <- <input|fully-opaque-plane> -> <ivf>
<size> in a dry run is "size WxH" when Video.FrameSize is Exact and otherwise
"size decoded-cropped-to-even" (a dry run reads no source); in result.Commands
it is the size really encoded, "size 128x72", plus " cropped-from 129x73" when
an odd size was cropped.
    audio  flac <16|24>-bit <rate> Hz <n> channel(s) compression-level 5
           <- <source> -> packets
<input> is the source, or the prepared intermediate when there is a prepare
pass. result.Commands holds the same objects for what REALLY ran; it differs
from the dry run only where the source decided: Auto finding no alpha (no alpha
pass, no fill), a rotated or mirrored source (a prepare pass the dry run could not see),
and Include on a source without alpha (the alpha pass reads nothing). Progress
for the in-process passes is reported from frames and samples counted, with or
without SourceDuration.

TEN-BIT MASTERS - Video.BitDepth = 10:
  Master only; the WebM-profile and bespoke flavours refuse it by name. The
  engine must deliver 10-bit frames (VideoProcessorCapabilities.
  HighBitDepthFrameSource - the desktop ffmpeg engine does); on one that does
  not, the run - and the dry run - is refused naming the engine. The picture is
  10-bit 4:2:0 AV1 and the alpha plane 10-bit monochrome AV1; the depth rides in
  the AV1 sequence header and the container format is unchanged, so CbvReader
  reports BitDepth 10 on both tracks and a playing session hands the frames on
  at 10 bits (two bytes a sample). The fill, the crop, the in-process shaping
  and the opaque plane all work at 10 bits; the sound is unchanged. An 8-bit
  source is WIDENED (the result says so) - nothing is gained but size. The
  picture is widened by a shift (value << 2), so studio levels stay studio
  levels; the ALPHA is widened by BIT REPLICATION (value << 2 | value >> 6),
  so 8-bit 255 - fully opaque - becomes 1023 and stays fully opaque, and 0
  stays 0.

THE TRANSPARENT-PIXEL FILL - Video.FillTransparentPixels (true by default):
  Alpha is stored straight, not premultiplied, so the colour under a fully
  transparent pixel is still in the picture, and a player that scales or
  filters mixes it into the visible pixels beside it. Left as most tools leave
  it - usually black - it shows as a dark fringe around a soft edge. Filled,
  every pixel whose alpha is 0 takes the colour of the NEAREST pixel whose
  alpha is above 0 (chessboard distance; one breadth-first flood from every
  visible pixel, fixed neighbour order, so every run gives the same picture).
  Partly transparent pixels keep their colour; the alpha plane is never
  touched; a frame with nothing visible is left alone; a chroma sample changes
  only when all four pixels it covers are fully transparent. Set it false to
  keep the source's colour there. It does nothing without alpha.

WHETHER IT CARRIES ALPHA - Video.Alpha:
    Auto      carry alpha when the engine describes the source's picture as
              having an alpha channel (the ffmpeg engine: yuva*, rgba, bgra,
              argb, abgr, gbrap*, ya* pixel formats, and a VP8/VP9 WebM whose
              alpha rides alongside); otherwise leave it out and say so in the
              result's notes
    Include   always; a source with no alpha yields a fully opaque plane
    Exclude   never; the file plays like a Mode2 file with lossless sound
  An engine that cannot deliver alpha at all leaves Auto opaque (with a note)
  and refuses Include on a source that has alpha.

WHAT IT NEEDS. A registered engine. On the desktop that is the ffmpeg engine,
which needs ffmpeg and ffprobe - and nothing else: no particular encoder in the
ffmpeg build, because nothing is encoded by ffmpeg. On an engine of its own
(Android's), nothing to install at all. The AV1 and FLAC encoders travel inside
their packages. The source is also surveyed for subtitle streams and chapters
of its own through the engine's Analyse, as in the other flavours; an engine
without external tools (Android's) reports subtitle streams but reads no
chapters, and the result says chapters were not checked.

WHAT PLAYING IT NEEDS. The AV1 decoder package as usual - the alpha plane is an
ordinary monochrome AV1 stream - and, for the sound, a CodeBrix.Audio.Core whose
shared output serves FLAC packets. The player pairs the two video tracks and
presents premultiplied BGRA with real opacity.

THE EXTENSION is ".cbvmaster" by convention; any other name earns a note, and
the file plays either way because readers sniff the content.

AN RGB SOURCE ON THE FFMPEG ENGINE authors in process like any other: no
conversion first, no prepare pass. An RGB source (PNG, qtrle or FFV1 RGB/RGBA in
a .mov or .mkv, for example) is delivered by the engine as 4:2:0 YUV converted
with the BT.709 matrix, and the engine reports the matrix of what it delivers -
BT.709 - so the file is tagged BT.709 and plays back in the source's colours.
An RGBA source keeps its alpha: Video.Alpha Auto or Include writes the alpha
plane as for any alpha source. Every in-process run (master, bespoke, WebM
profile) still checks the engine's word: an engine that reports the RGB
(identity) matrix for the 4:2:0 samples it delivers is refused with a message
naming the engine, because no correct tag exists for that.


THE BESPOKE FLAVOUR IN PROCESS (Video.Encoder = AuthoringVideoEncoder.Av1Package)
==================================================================================
  A bespoke ".cbv" can be written without any ffmpeg ENCODER: the picture by the
  in-process AV1 encoder and the sound by the in-process Vorbis encoder, from
  frames and samples the registered engine decodes - the master flavour's
  machinery, without alpha and without the fill. The result is the same kind of
  Mode2 file (Vorbis sound, captions and chapters exactly as on the ffmpeg
  path), so it plays with the same packages. An odd-sized source is cropped to
  even exactly as in the master flavour, with the same note.
  THE RULE:
    Av1Package               ALWAYS in process.
    LibSvtAv1 / LibAomAv1    ffmpeg command lines when the registered engine
                             has external tools (the ffmpeg engine) and they
                             find ffmpeg and ffprobe; otherwise - an engine
                             without them registered (Android), or no ffmpeg -
                             IN PROCESS, with a note in result.Notes saying
                             what was asked for and what ran.
  THE TRADE-OFF: the in-process AV1 encoder is the same reference encoder
  ffmpeg names libaom-av1, which is slower than libsvtav1 on a desktop, and
  the same rate factor does not give identical quality. The scale is the
  same - ConstantRateFactor is the encoder's cq-level - and the speed is
  cpu-used = SpeedPreset capped at 8. The same prepare-pass rule applies
  (FrameSize, FrameRate, Luts, AutoRotate on a rotated source: the ffmpeg
  prepare pass on the ffmpeg engine, served in process on any other). Vorbis
  settings mean what they mean to
  libvorbis: VorbisQuality q is Vorbis quality q / 10, otherwise
  BitrateKilobitsPerSecond is the nominal bit rate, and the same bit-rate bands
  are refused up front. The dry run lists the passes as settings lines:
    video  av1 i420 8-bit <size> good-quality cq-level <crf> cpu-used <n>
           keyint <frames|auto> <- <input> -> <ivf>
    audio  vorbis <quality q|N kbit/s> <rate> Hz <n> channel(s)
           <- <source> -> <ogg>
  TWO SETTINGS SHAPE ONLY THE FFMPEG COMMAND LINE: CopySourceMetadata (the
  bespoke container has no file-level metadata to copy into) and
  SelectStreamsExplicitly = false (the in-process path always reads the
  source's first video and first audio stream). Set on an in-process run - a
  master run included - each earns a note in result.Notes rather than being
  ignored silently.
  A dry run decides the path from the registered engine alone - whether it
  reports external tools (it runs nothing and looks for nothing); only a real
  run asks the engine to locate ffmpeg and ffprobe, so only it can find that
  ffmpeg is missing, and says so in its
  notes and commands. The WebM-profile flavour follows the same rule - see the
  next section.


THE WEBM-PROFILE FLAVOUR IN PROCESS (Mode1 without ffmpeg)
==========================================================
  A WebM-profile file - CodeBrix Video Mode1, WebM with AV1 and Opus - can be
  written without ffmpeg at all: the picture by the in-process AV1 encoder, the
  sound by the in-process Opus encoder, and the CONTAINER by the playback
  library's own managed WebM muxer (MatroskaMuxer), from frames and samples the
  registered engine decodes. It runs anywhere an engine does - Android
  included.
  THE RULE is the bespoke flavour's:
    Av1Package               ALWAYS in process.
    LibSvtAv1 / LibAomAv1    the one ffmpeg pass when the ffmpeg engine is the
                             one in use and ffmpeg can be run; otherwise IN
                             PROCESS, with a note in result.Notes saying what
                             was asked for and what ran.
  THE PASSES - [prepare] -> video -> [audio] -> mux:
    prepare  only for FrameSize, FrameRate, Luts or AutoRotate on a rotated
             source: ffmpeg on the ffmpeg engine, in process on any other - the
             same rule as the master flavour.
    video    the bespoke in-process video pass: 8-bit 4:2:0 AV1, cq-level =
             ConstantRateFactor, cpu-used = SpeedPreset capped at 8, at most
             KeyframeIntervalFrames between key frames; an odd last column or
             row is cropped, with the same note.
    audio    the source's first sound stream decoded at 48000 Hz in
             Audio.Channels and encoded as Opus at BitrateKilobitsPerSecond
             (see AuthoringAudioSettings) by the Opus package's packet encoder,
             in memory - no temporary file. Handed to the muxer as packets: the
             OpusHead as the track's codec-private data, the first packet at
             zero, the encoder's pre-skip as the track's CodecDelay, the
             padding at the end as the last block's DiscardPadding. In a
             Matroska document that asks for Vorbis, the bespoke Vorbis pass
             instead, into an Ogg file.
    mux      MatroskaMuxer.Write: document type webm (or matroska with
             Container = Matroska), the caption tracks with their language,
             name and flags, the chapters, the index in front (CuesToFront),
             and the streamable profile judged on the finished file when
             ValidateProfile is set - FailWhenProfileFails then refuses a file
             that does not pass, exactly as on the ffmpeg path.
  THE DRY RUN lists them as settings lines:
    video  av1 i420 8-bit <size> good-quality cq-level <crf> cpu-used <n>
           keyint <frames|auto> <- <input> -> <ivf>
    audio  opus <N> kbit/s 48000 Hz <n> channel(s) vbr complexity 10
           <- <source> -> packets
           (or the bespoke "vorbis ..." line, in a Matroska document)
    mux    mux <webm|matroska> <cues-to-front|cues-at-end> <n> caption track(s)
           <chapters <path>|no chapters> <- <ivf>[ + packets| + <ogg>]
           -> <output>
  result.Commands holds what really ran, result.MatroskaMux the muxer's own
  summary (result.Mux is null), and result.Profile the muxer's profile report.
  WHAT DIFFERS FROM THE FFMPEG PASS:
    * Every chapter title's translation is KEPT, and the hearing-impaired flag
      survives (the codec identifier D_WEBVTT/CAPTIONS and the flag element),
      so neither of THE TWO ASYMMETRIES applies and no note is added for them.
    * The file's title is Title when set, else the chapter file's own
      file-level "title=" line, as the ffmpeg pass's -map_metadata makes it;
      nothing else of the source's
      metadata is copied. CopySourceMetadata has no in-process meaning, and
      the result says so when it is set.
    * The source's FIRST video and FIRST audio stream are read, which is what
      SelectStreamsExplicitly = true asks of ffmpeg; setting it false has no
      in-process meaning, and the result says so.
    * Audio.Language and Audio.Name, and Video.TrackName, are written onto
      their tracks.
    * Captions are WebVTT only, as on the ffmpeg pass.
  WHAT IT NEEDS: a registered engine (on the desktop the ffmpeg engine -
  ffmpeg and ffprobe, no particular encoder). The AV1 and Opus encoders
  travel inside their packages; the muxer is managed code.
  WHAT PLAYING IT NEEDS: exactly what any Mode1 file needs - the AV1 decoder
  package and CodeBrix.Audio.Opus with CodeBrixAudioOpus.Register().


THE LIVE WRITER (LiveAuthoringWriter - frames and sound pushed in as they arrive)
==================================================================================
For an application that HOLDS live raw frames - a webcam, a screen grab, a
renderer - and live sound, and wants a CodeBrix Video file of them written as
they arrive. Any of the three flavours: Mode1 (WebMProfile, AV1 + Opus), Mode2
(Bespoke, AV1 + Vorbis), Mode3 (Master, AV1 + FLAC or silent, with an alpha
plane when the frames carry one).

    using CodeBrix.VideoPlayback.Authoring;
    using CodeBrix.VideoPlayback.Authoring.Live;
    using CodeBrix.VideoProcessing.Core.Frames;   // VideoFrameData
    using CodeBrix.VideoProcessing.Core.Media;    // FrameRate, VideoColorMatrix

    LiveAuthoringRequest request = new LiveAuthoringRequest
    {
        Flavour = VideoAuthoringFlavour.WebMProfile,   // Mode1, the default
        OutputPath = "recording.webm",
        Width = 1280,                                   // every frame's size
        Height = 720,
        FrameRate = new FrameRate(30, 1),               // CONSTANT; required
        ColorMatrix = VideoColorMatrix.Bt601,           // the frames' own tags
    };
    request.Video.KeyframeIntervalFrames = 60;          // a key frame every 2 s
    request.Audio.SampleRateHz = 48000;                 // what WriteAudio is given
    request.Audio.Channels = 1;
    request.Audio.BitrateKilobitsPerSecond = 64;
    request.RealTimeStatusChanged = status => Console.WriteLine(status);

    using LiveAuthoringWriter writer = new LiveAuthoringWriter(request);
    // camera thread:       writer.WriteFrame(frame);       // I420, 8-bit
    // microphone thread:   writer.WriteAudio(samples);     // interleaved float
    LiveAuthoringResult result = writer.Finish();          // the file is complete
    Console.WriteLine(result);              // the file, its profile verdict, the figures

  It is shaped like a video-processing engine's standard writer
  (IStandardVideoWriter): create, WriteFrame / WriteAudio, Finish, Dispose.

  WHAT IT NEEDS: NOTHING REGISTERED AND NOTHING INSTALLED. No video-processing
  engine and no ffmpeg - nothing is decoded. The picture, the alpha plane and the
  sound are encoded in process by the AV1, Opus, Vorbis and FLAC encoder packages
  this package already references, and the file is written by the playback
  library's own muxers. It runs on any platform those encoders support.

  THE RULES ARE THE FLAVOURS' OWN - the same code the file-fed in-process passes
  run: the same AV1 colour and alpha passes, the same Opus, Vorbis and FLAC passes,
  the same muxers, the same streamable-profile check, and the same refusals before
  anything is written (Opus in a bespoke file, FLAC outside a master, Vorbis in a
  WebM document, more than two Opus channels, a Vorbis bit rate outside the band,
  a malformed language tag, SubRip in a WebM-profile file, Audio.Silent or ten
  bits outside a master, an odd size cropped to even with a note). A live file is
  the same kind of file CbvAuthor.Write writes in process, and plays with the same
  packages.

LiveAuthoringRequest - one recording's worth of decisions
    VideoAuthoringFlavour Flavour        WebMProfile (default) | Bespoke | Master
    string OutputPath                    overwritten when the recording finishes
    int Width, Height                    EVERY frame's size; odd -> cropped to even
    FrameRate FrameRate                  required; the recording is constant-rate
    VideoColorRange ColorRange           Limited (default) | Full
    VideoColorMatrix ColorMatrix         Unspecified (default); Rgb is refused
    VideoColorPrimaries ColorPrimaries   Unspecified (default)
    VideoColorTransfer ColorTransfer     Unspecified (default)
    LiveVideoSettings Video              the picture - see below
    AuthoringAudioSettings Audio         the same settings as a file-fed request;
                                         SampleRateHz and Channels are the format
                                         of the samples WriteAudio is handed
    IList<AuthoringCaptionInput> Captions, string ChaptersPath, string Title,
    AuthoringContainerFormat Container, bool CuesToFront,
    bool RequireNoExtraPlaybackPackages, bool ValidateProfile,
    bool FailWhenProfileFails            exactly as on VideoAuthoringRequest; the
                                         caption and chapter files are read when
                                         the recording finishes
    string TemporaryFolder               where the intermediates go; null (the
                                         default) = the OUTPUT's folder
    TimeSpan RealTimeWindow              1 second by default
    Action<LiveAuthoringStatus> RealTimeStatusChanged
  The writer takes its own copy of the request; changing it afterwards changes
  nothing (writer.Request is the copy).

LiveVideoSettings - the picture
    Av1EncoderUsage Usage                Realtime (default) | GoodQuality | AllIntra
    int CpuUsed                          0..9; 8 by default (DefaultCpuUsed - the
                                         AV1 encoder's own real-time speed)
    int Threads                          0 (default) = processor count, capped at 16
    int ConstantRateFactor               0..63; 30 by default (the cq-level)
    int KeyframeIntervalFrames           0 (default) leaves it to the encoder
    string TrackName
    AuthoringAlphaMode Alpha             master only: Auto (default) | Include | Exclude
    bool FillTransparentPixels           true by default; master with alpha only
    int? AlphaConstantRateFactor         null = six below ConstantRateFactor
    int BitDepth                         8 (default) or 10 (master only)
  Everything from ConstantRateFactor down means what it means in
  AuthoringVideoSettings and is checked by the same setters. A recording that
  will be scrubbed wants a key frame every second or two: the encoder's own
  default interval is long. The alpha plane is always encoded in real-time usage
  (only there are its forced key frames exact), at the same CpuUsed and Threads.

LiveAuthoringWriter
    new LiveAuthoringWriter(request)     checks every rule, creates the recording
                                         file and the intermediates, starts the
                                         sound encoder (the picture's starts with
                                         the first frame)
    void WriteFrame(in VideoFrameData frame)
    void WriteAudio(ReadOnlySpan<float> interleaved)
    LiveAuthoringResult Finish()         once; a second call returns the same result
    void Dispose()
    LiveAuthoringRequest Request         the writer's own copy
    string RecordingPath                 the recording file (see CRASH RECOVERY)
    long FramesWritten, AudioFramesWritten
    LiveAuthoringStatus Status           a snapshot, at any moment
    static LiveAuthoringResult Recover(string recordingPath)
    static string RecordingPathFor(LiveAuthoringRequest request)
    static IReadOnlyList<string> FindUnfinishedRecordings(string folder)

  FRAMES go in presentation order, one call per frame: I420 (planar 4:2:0) at the
  request's Width and Height, 8-bit - or 10-bit for a 10-bit master, where 8-bit
  frames are widened and the result says so. Anything else is an
  ArgumentException and the recording goes on. The frame's Timestamp and
  FrameIndex are NOT used: frame N is at FrameRate.TimestampOf(N). A master takes
  its alpha plane from the frame's A plane; the other flavours ignore one. The
  frame's memory may be reused as soon as WriteFrame returns.

  SOUND goes in as interleaved 32-bit float samples, in [-1, 1], at
  Audio.SampleRateHz in Audio.Channels, in as many calls as you like; the length
  must be a multiple of the channel count (ArgumentException otherwise). The
  sound starts with the first frame and its samples are laid end to end. Opus
  codes at 48000 Hz and resamples anything else on the way in (a note says so);
  Vorbis and FLAC are written at the rate given. With Audio.Include = false (or a
  master with Audio.Silent = true) WriteAudio is an InvalidOperationException.
  Feed pictures and sound roughly in step; the containers interleave them when
  the file is finished. Keeping the microphone's clock in step with the camera's
  is the caller's job: the writer neither stretches nor trims the sound.

  FINISH flushes the encoders, completes the intermediates, muxes the file,
  deletes the intermediates and the recording file, and reads the file back for
  the streamable profile. It throws InvalidOperationException, changing nothing,
  when no frame was written, or when a recording with sound was given none
  (write some - silence will do - or author with Audio.Include = false).

  THREADS. Calls are serialized, so a camera thread may call WriteFrame while a
  microphone thread calls WriteAudio; each waits while the other encodes.

  CONSTANT FRAME RATE, AND NO CALLER TIMESTAMPS. The AV1 encoder numbers its
  frames itself, and both the bespoke container and the WebM muxer state one
  frame duration per track, read from the intermediate's time base - so a
  variable frame rate is not offered. Hold the rate yourself: repeat a frame for
  one the camera missed, drop one when it delivers too many.

  REAL TIME. The defaults are the AV1 encoder's real-time usage at its real-time
  speed, which is what a live source needs. LiveAuthoringStatus says how it is
  going:
    FramesWritten, AudioFramesWritten, RecordedDuration, AudioDuration
    FrameDuration                        the real-time budget per frame
    ProcessingTime                       time spent in WriteFrame + WriteAudio
    AverageFrameProcessingTime           over the whole recording
    RecentFrameProcessingTime            over the window
    LongestFrameProcessingTime
    RealTimeFactor                       window media time / window processing time:
                                         above 1 keeps up, below 1 falls behind
    IsBehindRealTime                     the window took longer than it lasts
    TimesFellBehind, WindowFrames
  Each frame is charged its own WriteFrame plus every WriteAudio since the
  previous frame, so the sound counts against the picture's budget. The window is
  RealTimeWindow's worth of frames (one second by default); nothing is judged
  before it has filled. RealTimeStatusChanged is called - on the writing thread -
  whenever IsBehindRealTime changes, both ways. THE WRITER NEVER DROPS A FRAME: a
  frame handed over is a frame written. What to do when it falls behind is the
  caller's decision - drop frames before WriteFrame, record a smaller frame, raise
  Video.CpuUsed, or record now and author later.

  CRASH RECOVERY. While the recording runs, everything goes to intermediate files
  in TemporaryFolder (by default the output's own folder - NOT the system's
  temporary folder, which a restart may clear), named after the output:
    <name>.live-recording          the recording file: the request, as text
    <name>.live.video.ivf          the picture, AV1 in IVF
    <name>.live.alpha.ivf          a master's alpha plane from the frames
    <name>.live.audio.packets      the Opus (Mode1) or FLAC (Mode3) packets, in
                                   an append-only journal, each one checksummed
    <name>.live.audio.ogg          the Vorbis sound (Mode2, or Vorbis in a
                                   Matroska document)
  Every frame and every packet is handed to the operating system as it is
  written, and the files can be read (copied) while the recording runs. If the
  process dies, they stay, and
      LiveAuthoringResult result = LiveAuthoringWriter.Recover(recordingPath);
  completes the file from every WHOLE frame and packet they hold - a partly
  written last frame, Ogg page or packet is cut off, a master's picture and alpha
  plane are cut to the frames both hold - exactly as Finish would have, with
  result.Recovered = true and a note saying what was kept and cut. It needs no
  engine either. A master's fully opaque plane (Alpha = Include on frames without
  one) is made during recovery. A sound intermediate with no whole packet gives a
  file without sound, and a note. The recovered status's timing figures are zero.
  FindUnfinishedRecordings(folder) lists what to recover at start-up, and
  RecordingPathFor(request) says where a request's recording file would be. A new
  writer for an output whose recording file is still there is REFUSED - recover
  it, or delete it and its ".live." files, first.
  HOW MUCH A CRASH COSTS: nothing of the picture or of the Opus and FLAC sound
  beyond what was being written at that instant. Vorbis sound is written in whole
  Ogg pages; the live writer completes one at least every half second of sound, so
  a crash can also cost up to about half a second of Vorbis sound. A power cut can cost more: what the
  operating system had not yet written out is lost, and the rest is recovered
  the same way.

  DISPOSE WITHOUT FINISH ABANDONS the recording - the encoders are stopped and
  the intermediates and the recording file deleted (no output was written) -
  exactly as a standard writer abandons its file. A process that dies does not
  dispose, which is what leaves the files behind. AFTER A FAILURE - a WriteFrame,
  a WriteAudio or a Finish that threw a VideoAuthoringException - the files are
  KEPT (the message names Recover and the recording file), any partly written
  output is deleted, and every later WriteFrame, WriteAudio or Finish is an
  InvalidOperationException. Fix the cause (a caption file that went missing, a
  full disk) and Recover.

  ALPHA IN A LIVE MASTER. The FIRST frame decides, by the master's own rules:
  Auto carries an alpha plane when the first frame has an A plane, and otherwise
  writes none, with the note the file-fed master writes for a source without
  alpha; Include always carries one - a FULLY OPAQUE plane, made when the
  recording finishes, when the frames have none; Exclude never does. With alpha
  from the frames, fully transparent pixels are filled (FillTransparentPixels),
  a frame without an A plane gets an opaque one, and the plane is encoded with
  its key frames forced onto the picture's, then checked for lock step.

  THE RESULT. LiveAuthoringResult:
    VideoAuthoringResult Authoring       the same type CbvAuthor.Write returns:
                                         OutputPath, SizeInBytes, Flavour,
                                         Commands (the passes as settings lines,
                                         "<- live frames" / "<- live audio"),
                                         Profile, Mux / MatroskaMux, Notes, Elapsed
    LiveAuthoringStatus Status           the final figures
    bool Recovered
    OutputPath, PassesProfile, Notes     shortcuts into Authoring
  A file that was written but fails the profile throws, with
  FailWhenProfileFails, as CbvAuthor.Write does, and is left where it is.

  LONG RECORDINGS. The finishing mux reads the intermediates back from disk a
  chunk at a time in every flavour (the master's FLAC packets stay in their
  journal until the muxer takes them), so finishing an hours-long recording
  needs no more memory than finishing a short one - only disk for the
  intermediates and the finished file. A FLAC master is many times larger than
  a lossy file; on weak hardware, record Mode1 or Mode2 live and author the
  master later.

  WHAT IT DOES NOT DO: no frame size, frame rate, colour grade or rotation (it
  encodes the frames it is handed, at the rate stated - shape them first); no
  NV12, RGBA or 4:4:4 frames (convert to I420); no variable frame rate; no
  dropping; no audio drift correction; no captions or chapters that arrive during
  the recording (they are files, read at the end).


WHAT IS TAKEN FROM THE SOURCE, AND WHAT IS LEFT BEHIND
======================================================
The source contributes its PICTURE and its SOUND - the first video stream and
the first audio stream, or ffmpeg's own choice with SelectStreamsExplicitly off.
It never contributes its own SUBTITLE STREAMS and never its own CHAPTERS, in
EITHER flavour: captions come from the request's Captions inputs and chapters
from ChaptersPath, and from nowhere else. Both flavours agree on this
(measured).

The run says so rather than letting you find out from the finished file. Write
surveys the source once through the registered engine (engine.Analyse - the
ffmpeg engine asks ffprobe), and when it finds text of the source's own the
result's Notes carry one line per kind:

    the source's own subtitle stream(s) #2 subrip (eng) were NOT carried: ...
    the source's own 2 chapter(s) were NOT carried: ...
    the source's own 2 chapter(s) were REPLACED by the 3 chapter(s) in '...'

On an engine without external tools (Android's) chapters are not read, so a
fourth line may appear instead of the chapter ones:

    the source was checked for subtitle streams of its own through the
    '<engine>' engine, but not for chapters: that engine does not read
    chapters. ...

TO BRING THEM ALONG, extract them first and hand them in as inputs:

    ffmpeg -i source.mkv -map 0:2 -c:s webvtt en.vtt          (one text track)
    ffmpeg -i source.mkv -f ffmetadata chapters.txt           (the chapters)

    request.Captions.Add(new AuthoringCaptionInput("en.vtt", "en"));
    request.ChaptersPath = "chapters.txt";

An image-based subtitle track (PGS, DVB, VobSub) has no text form and cannot be
carried at all. A chapter file ALWAYS wins over the source's chapters: the
WebM-profile line carries `-map_chapters <chapter file>` when there is one and
`-map_chapters -1` when there is not, so RenderCommands and Write always render
the same line.


EXPORTING CODEBRIX VIDEO TO MP4
===============================
VideoExporter writes a CodeBrix video file - a .cbv (Mode2), a .cbvmaster (Mode3)
or a WebM-profile .webm / .mkv (Mode1) - out as a standard MP4 that any player,
phone or editor plays: H.264 by default, HEVC on request, AAC sound.

    using CodeBrix.VideoPlayback.Authoring.Export;

    CodeBrixVideoPlaybackDav1d.Register();     // AV1 - the application's decoder
    CodeBrixAudioOpus.Register();              // only for Opus (Mode1) sound

    VideoExportResult result = VideoExporter.Run(new VideoExportRequest
    {
        SourcePath = "intro.cbvmaster",
        OutputPath = "intro.mp4",
        Backdrop = ExportBackdrop.FromImage("stage.jpg"),   // default: 50% grey
    });
    // result.FramesWritten, Duration, Width, Height, FrameRate, CodecUsed,
    // AudioSource (Ours | Backdrop | None), EngineName, Notes

    string plan = VideoExporter.DryRun(request);   // reads the header only, writes nothing

VideoExportRequest
    SourcePath, OutputPath (must end in .mp4 - MP4 is the only container)
    Codec            VideoExportCodec.H264 (default) | Hevc - HEVC only on an
                     engine reporting VideoProcessorCapabilities.HevcOutput;
                     any other engine refuses it, naming itself
    Quality          CodeBrix.VideoProcessing.Core.Output.VideoQuality
                     (EngineDefault by default; ConstantQuality(0..51);
                     TargetBitrate(kbps))
    KeyframeIntervalFrames  0 = engine default
    FastStart        true (default): the MP4 index before the data
    Title            null = the source's own title (a Matroska file's), if any
    IncludeAudio     true (default); AudioBitrateKilobitsPerSecond 128
    Backdrop         ExportBackdrop (Mode3 with alpha only - see below)
    ProgressCallback Action<AuthoringProgress>, one pass labelled "export"
    CancellationToken  a cancelled export deletes its partial output

WHERE THE PIECES COME FROM
  * Decoders: what the APPLICATION registered, exactly as VideoPlaybackSession
    uses it - VideoDecoders for the picture and the alpha plane; for the sound,
    the packet codec factories the shared audio output holds (the built-in
    Vorbis and FLAC factories plus everything registered with
    SharedAudioOutput.RegisterPacketCodecFactory, CodeBrix.Audio.Opus's among
    them), highest priority first. This package references no decoder
    package: Vorbis and FLAC come with CodeBrix.Audio.Core, which the core
    already depends on, and everything else is the application's to register. A
    missing one is refused with the session's own advice ("reference
    CodeBrix.VideoPlayback.Dav1d and call CodeBrixVideoPlaybackDav1d.Register()",
    "...CodeBrixAudioOpus.Register()").
  * NO AUDIO DEVICE IS NEEDED. The sound's decoder is made by asking those
    factories DIRECTLY - never through SharedAudioOutput.CreatePacketDecoder,
    which starts the shared output and opens the audio device - so an export
    runs on a headless machine or in a background service with no sound
    hardware at all. A backdrop video's sound is read through the
    video-processing engine, which needs no device either.
  * Writer: the registered video-processing engine - the same choice the
    master flavour of CbvAuthor makes. With none registered the export is
    refused (see REGISTER AN ENGINE).

THE BACKDROP (a master file WITH an alpha-plane track - nothing else composites)
    ExportBackdrop.FromColour(0xRRGGBB)            default: 0x808080, 50% grey
    ExportBackdrop.FromImage(path)                 JPG/PNG/... via CodeBrix.Imaging
    ExportBackdrop.FromImageRgba(w, h, rgbaBytes)  your own decoder's pixels
    ExportBackdrop.FromVideo(path)                 decoded through the same engine,
                                                   set upright if rotated/mirrored
  * Straight-alpha "over"; the output is always the SOURCE's size. An image or
    video of another size is scaled to it with the core's FrameScaler (default
    filter) - once for an image, frame by frame for a video.
  * A BACKDROP HAS NO TRANSPARENCY OF ITS OWN IN THE RESULT. An image's or a
    video's own transparency is flattened over 50% grey first, and the
    composite is made over that - an MP4 has no alpha to carry it in.
  * Video backdrop: each output frame takes the backdrop frame shown at or
    before its time (no resampling). Output length = the LONGER of the two.
    When ours ends first the backdrop plays on alone; when the backdrop ends
    first ours is composited over 50% grey - never over Backdrop.Colour.
  * Any other source (Mode1, Mode2, a master without alpha): the backdrop is
    ignored, with the note "the source has no alpha plane; backdrop ignored"
    (only when a non-default backdrop was given).

THE SOUND
  * Ours - decoded, pre-skip and end trim honoured - unless the master is
    flagged Silent OR has no audio track at all: then a backdrop VIDEO's sound
    (a colour or image backdrop has none, so the MP4 has no audio track).
    Silence fills the rest of the picture after the chosen sound ends.
  * SOUND LONGER THAN THE PICTURE IS CUT at the picture's end, and the result's
    Notes say so - the MP4 is never longer than its picture.
  * The AAC track takes the decoded rate when AAC allows it (8-96 kHz);
    otherwise it is resampled to 48 kHz (linear, with a note). 1-8 channels.

WHAT THE PICTURE BECOMES
  * 8-bit always: a 10-bit or 12-bit source is reduced to 8 bits, and the
    result's Notes say so - by rounding on the I420 path, by the converter's
    ordered dither on the RGBA path.
  * The source's nominal frame rate (the track's frame duration, else its first
    timestamps); frames on other timing are dropped or repeated with the core's
    FrameRateResampler (note).
  * Odd sizes are cropped to even (note). Opaque I420 sources go straight to the
    writer as I420; an alpha master goes as composited RGBA (needs the engine's
    RgbaInput - both shipped engines have it).
  * Captions and chapters are NOT carried into the MP4 (note).


THE TWO ASYMMETRIES
===================
The two flavours are not interchangeable, and where they differ this library
says so in the result's Notes rather than letting you find out later.

1. CHAPTER TITLES ARE SINGLE-LANGUAGE IN THE WEBM-PROFILE FLAVOUR.
   One ffmetadata chapter file serves both flavours, and it may name a title per
   language:

       [CHAPTER]
       TIMEBASE=1/1000
       START=0
       END=12000
       title=Opening
       title-de=Anfang
       title-fr=Ouverture

   The BESPOKE flavour keeps all three. The WEBM-PROFILE flavour written by
   ffmpeg keeps only the untagged one: ffmpeg's Matroska muxer writes a single,
   unlanguaged chapter title per chapter, so `title-de` and `title-fr` are
   dropped on the way in. The result carries a note naming the languages that
   were lost. Written IN PROCESS the WebM-profile flavour keeps all three.

   This is a limitation of the container path, not a decision, and it is not
   worked around here. Matroska can express the missing titles as Tags attached
   to a chapter's identifier; teaching the pipeline to write them is a separate
   piece of work.

2. THE HEARING-IMPAIRED CAPTION FLAG IS LOST IN THE WEBM-PROFILE FLAVOUR.
   A WebM document has no element for it - Matroska gained one, WebM's element
   list never did - so ffmpeg's WebM muxer writes the default and forced flags
   and silently drops that one. The bespoke flavour keeps all three, and so does
   Container = Matroska. Again the result says which tracks it happened to.
   Written IN PROCESS, a WebM document keeps it: the track's codec identifier
   becomes D_WEBVTT/CAPTIONS and the flag element is written as well.

If your captions carry an SDH track, or your chapters are multilingual, author
the BESPOKE flavour, or the WebM-profile flavour in process.


COMPLETE EXAMPLES
=================

1. The smallest possible authoring run.

    using CodeBrix.VideoPlayback.Authoring;

    VideoAuthoringRequest request = new VideoAuthoringRequest
    {
        SourcePath = "master.mov",
        OutputPath = "clip.cbv",
    };

    VideoAuthoringResult result = CbvAuthor.Write(request);
    Console.WriteLine(result);          // path, size, flavour, profile verdict

2. Show the command line without running it.

    foreach (AuthoringCommand command in CbvAuthor.RenderCommands(request))
    {
        Console.WriteLine(command);     // "ffmpeg -autorotate -i ... -f webm ..."
    }

3. A clip to ship inside an application: bespoke, Vorbis, nothing extra needed.
   The sound is Vorbis because the flavour says so - a bespoke file never carries
   Opus - so there is no switch to set here at all.

    VideoAuthoringRequest request = new VideoAuthoringRequest
    {
        Flavour = VideoAuthoringFlavour.Bespoke,
        SourcePath = "master.mov",
        OutputPath = "intro.cbv",
    };

    DeviceClassPresets.Pi1080p.ApplyTo(request);
    request.Video.FrameRate = 30;
    request.Video.KeyframeIntervalFrames = 60;

    CbvAuthor.Write(request);

4. A ladder: the same source at three device classes.

    foreach (DeviceClassPreset preset in DeviceClassPresets.All)
    {
        VideoAuthoringRequest request = new VideoAuthoringRequest
        {
            Flavour = VideoAuthoringFlavour.Bespoke,
            SourcePath = "master.mov",
            OutputPath = $"intro-{preset.LongSidePixels}.cbv",
        };

        preset.ApplyTo(request);
        CbvAuthor.Write(request);
    }

5. Captions and chapters.

    request.Captions.Add(new AuthoringCaptionInput(
        "captions.en.vtt", "en", "English", CaptionTrackFlags.Default));
    request.Captions.Add(new AuthoringCaptionInput(
        "captions.en.sdh.vtt", "en", "English SDH", CaptionTrackFlags.HearingImpaired));
    request.Captions.Add(new AuthoringCaptionInput(
        "captions.de.vtt", "de", "Deutsch"));
    request.ChaptersPath = "chapters.ffmeta";

    VideoAuthoringResult result = CbvAuthor.Write(request);
    foreach (string note in result.Notes) Console.WriteLine("note: " + note);

6. A colour grade, baked in, that matches what the player would have shown.

    request.Video.Luts.Add(new AuthoringLutInput("looks/teal-orange.cube", 60));
    request.Video.Luts.Add(new AuthoringLutInput("looks/warm.cube", 25));

    VideoAuthoringResult result = CbvAuthor.Write(request);
    Console.WriteLine(result.ComposedLutTitle + " at " + result.ComposedLutSize);

  The same two files at the same two percentages, handed to the presenter's
  Effects collection, produce the same picture - one composer, one answer.

7. Progress.

    request.SourceDuration = FFProbe.Analyse(request.SourcePath).Duration;
    request.ProgressCallback = p => Console.WriteLine(p);   // "video pass (1 of 2): 40%"

8. An ordinary .mkv, on purpose, as a negative control.

    request.Container = AuthoringContainerFormat.Matroska;
    request.CuesToFront = false;
    request.FailWhenProfileFails = false;

    VideoAuthoringResult result = CbvAuthor.Write(request);
    foreach (StreamableProfileRule rule in result.Profile.FailedRules())
    {
        Console.WriteLine(rule);       // "[FAIL] cues sit before the first cluster"
    }

9. Fail early on a machine with no encoder.

    if (!CbvAuthor.TryVerifyTools(out string problem))
    {
        Console.Error.WriteLine(problem);
        return 1;
    }

10. Check a file somebody else made.

    using CodeBrix.VideoPlayback.Containers;

    StreamableProfileReport report = StreamableProfile.EvaluateFile("theirs.webm");
    Console.WriteLine(report);          // the whole report, as cbvinfo prints it

11. A Mode1 WebM with no ffmpeg encoder and no ffmpeg muxer.

    VideoAuthoringRequest request = new VideoAuthoringRequest
    {
        SourcePath = "master.mov",          // WebMProfile is the default flavour
        OutputPath = "clip.webm",
        ChaptersPath = "chapters.ffmeta",   // its title= line becomes the title
    };

    request.Video.Encoder = AuthoringVideoEncoder.Av1Package;
    request.Audio.BitrateKilobitsPerSecond = 96;   // Opus, 48000 Hz, stereo
    request.Captions.Add(new AuthoringCaptionInput(
        "en.sdh.vtt", "en", "English SDH", CaptionTrackFlags.HearingImpaired));

    VideoAuthoringResult result = CbvAuthor.Write(request);
    Console.WriteLine(result.MatroskaMux);   // tracks, clusters, cue points
    foreach (AuthoringCommand pass in result.Commands) Console.WriteLine(pass);


MINIMUM VIABLE PROJECT TEMPLATE
===============================
A console tool that turns a folder of masters into a folder of .cbv files.

    <Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup>
        <OutputType>Exe</OutputType>
        <TargetFramework>net10.0</TargetFramework>
      </PropertyGroup>
      <ItemGroup>
        <PackageReference Include="CodeBrix.VideoPlayback.Authoring.MitLicenseForever" Version="*" />
      </ItemGroup>
    </Project>

    using CodeBrix.VideoPlayback.Authoring;
    using CodeBrix.VideoPlayback.Authoring.Presets;

    if (!CbvAuthor.TryVerifyTools(out string problem))
    {
        Console.Error.WriteLine(problem);
        return 1;
    }

    foreach (string master in Directory.GetFiles(args[0], "*.mov"))
    {
        VideoAuthoringRequest request = new VideoAuthoringRequest
        {
            Flavour = VideoAuthoringFlavour.Bespoke,
            SourcePath = master,
            OutputPath = Path.Combine(args[1], Path.GetFileNameWithoutExtension(master) + ".cbv"),
        };

        DeviceClassPresets.Desktop4K.ApplyTo(request);
        Console.WriteLine(CbvAuthor.Write(request));
    }

    return 0;


PERFORMANCE TIPS
================
  * THE SPEED PRESET IS THE BIG KNOB, and it is not linear. On SVT-AV1 the step
    from preset 4 to preset 6 is most of the wall clock on a 2160p rung and very
    little of the quality. Encode a ladder with the faster preset at the top.

  * PUT THE FRAME-RATE CAP IN THE FILTER CHAIN when there is a grade. In Filter
    mode the fps filter drops frames before lut3d runs; in Encoder mode the
    same filter sits after lut3d, so the lookup is computed for frames it then
    discards. The frames kept are the same either way.

  * COMPOSE THE GRADE ONCE. A chain of ten tables costs ffmpeg exactly one
    lookup, because this library folds it before ffmpeg ever sees it.

  * PUT TemporaryFolder ON THE SAME VOLUME AS THE OUTPUT for large bespoke
    files: the intermediates are the whole elementary stream, and the muxer
    reads them back.

  * ONE PROCESS AT A TIME PER FILE, SEVERAL FILES AT A TIME. SVT-AV1 already
    uses every core; running two encodes side by side rarely helps and can hurt.
    Author a ladder in sequence and let the encoder have the machine.

  * REUSE A DRY RUN. RenderCommands is free; call it in a test, record its
    output in your manifest, and you have a reproducible record of exactly what
    produced each asset.


COMMON PITFALLS TO AVOID
========================
  * DO NOT EXPECT THE FILE-FED ENTRY POINTS TO WORK WITHOUT FFMPEG. They drive
    the ffmpeg on the machine through the registered engine; where there is no
    ffmpeg, use the in-process encoders or the live writer. Playing needs
    CodeBrix.VideoPlayback and a decoder, not this package.

  * DO NOT HAND THE LIVE WRITER CAMERA TIMESTAMPS AND EXPECT THEM KEPT. The
    recording is constant-rate: frame N is at FrameRate.TimestampOf(N). Repeat or
    drop frames yourself to hold the rate.

  * DO NOT PUT A LIVE RECORDING'S TemporaryFolder ON A FOLDER A RESTART CLEARS.
    The intermediates are what a crashed recording is recovered from; by default
    they go beside the output.

  * DO NOT DISPOSE A LIVE WRITER YOU MEANT TO KEEP. Dispose without Finish
    abandons the recording and deletes its files. Call Finish first.

  * DO NOT IGNORE IsBehindRealTime. The live writer never drops a frame, so a
    recording that stays behind real time falls further and further behind the
    camera. Drop frames before WriteFrame, lower the frame size or raise
    Video.CpuUsed.

  * DO NOT EXPECT A SOURCE'S OWN SUBTITLES OR CHAPTERS TO COME THROUGH. They
    never do, in either flavour; captions come from Captions and chapters from
    ChaptersPath. The result's Notes name what the source had and say how to
    carry it - see WHAT IS TAKEN FROM THE SOURCE.

  * DO NOT FORGET THE DECODERS WHEN EXPORTING TO MP4. The export decodes with
    what the APPLICATION registered - CodeBrixVideoPlaybackDav1d.Register() for
    AV1, and CodeBrixAudioOpus.Register() for Mode1's Opus sound - this package
    never references a decoder package. Or set IncludeAudio = false for the picture
    alone. Decoding the sound needs NO audio device: the export asks the codec
    factories directly and never starts the shared audio output.

  * DO NOT EXPECT A COLOUR BACKDROP AFTER A VIDEO BACKDROP ENDS. The tail behind
    ours is 50% grey by rule.

  * DO NOT ASK AN EXPORT FOR .mov / .m4v / .webm. MP4 only; anything else is
    refused.

  * DO NOT ASSUME A REQUEST OBJECT IS REUSABLE ACROSS THREADS. It is a plain
    settings object with no locking. Build one per file.

  * DO NOT PUT A SUBRIP FILE IN A WEBM-PROFILE REQUEST. It is refused, with a
    message, rather than handed to ffmpeg to fail on. The bespoke flavour reads
    SubRip.

  * DO NOT EXPECT MULTILINGUAL CHAPTER TITLES OR AN SDH FLAG TO SURVIVE THE
    WEBM-PROFILE FLAVOUR WHEN FFMPEG WRITES IT. See THE TWO ASYMMETRIES. The
    result's Notes say so every time it happens; read them.

  * DO NOT ASK FOR VORBIS, OR FOR MORE THAN TWO CHANNELS, IN A WEBM-PROFILE FILE
    ENCODED IN PROCESS. Mode1 is WebM with Opus, and the in-process Opus encoder
    codes mono and stereo. Both are refused before anything runs; Vorbis is
    allowed with Container = Matroska.

  * DO NOT ASK FOR ANYTHING BUT FLAC IN A MASTER FILE, OR FOR FLAC ANYWHERE
    ELSE. A master file's sound is lossless by definition; the other two
    flavours promise Opus or Vorbis to every player. Both are refused before
    anything runs.

  * DO NOT EXPECT AUTO TO FIND ALPHA THE ENGINE CANNOT SEE. Video.Alpha = Auto
    trusts the engine's description of the source; set Include when you know
    better.

  * DO NOT EXPECT THE IN-PROCESS SHAPING TO BE BIT-IDENTICAL TO FFMPEG'S. On an
    engine without ffmpeg, FrameSize, FrameRate, Luts and AutoRotate are served
    in process: rotation and frame selection are exact, but scaled and graded
    samples can differ by a few levels at hard edges. Frame selection is the
    same on both paths, in both FrameRateModes.

  * DO NOT ASK FOR 10 BITS OUTSIDE A MASTER. Video.BitDepth = 10 is refused for
    the WebM-profile and bespoke flavours, and on an engine without
    HighBitDepthFrameSource.

  * DO NOT ASK FOR OPUS IN A BESPOKE FILE. It is refused outright, and not
    because of a switch: a bespoke ".cbv" has to play with the core package and a
    video decoder and nothing else. Use Vorbis, which is that flavour's default
    anyway, or author the WebM-profile flavour, where Opus is the default and is
    fully supported.

  * DO NOT SET A VORBIS BIT RATE OUTSIDE libvorbis's BAND FOR YOUR RATE AND
    CHANNEL COUNT. 48 kHz stereo opens from 45 to 500 kbit/s, 48 kHz mono from 32
    to 240; the whole measured table is under AuthoringAudioSettings above. There
    is a CEILING as well as a floor and it bites hardest at low sample rates -
    8 kHz stereo tops out at 84, so this library's own maximum of 512 is refused
    there. Outside the band the request is refused here, with the band named,
    rather than dying part-way through the encode. VorbisQuality has no band at
    all.

  * DO NOT SET A VORBIS BIT RATE AT ALL ABOVE 48 kHz, WITH ONE EXCEPTION.
    libvorbis's bit-rate mode does not open at 88.2, 96, 176.4 or 192 kHz for any
    channel count, and at 64 kHz it opens only for the coupled six-channel setup.
    Those requests are refused up front and told to use VorbisQuality, which does
    open everywhere. This is about the SAMPLE RATE, so there is no other bit rate
    to try.

  * DO NOT PASS AN ODD FRAME DIMENSION. It is refused at the point of
    construction, because 4:2:0 chroma has no home for the last sample.

  * DO NOT WRITE A LANGUAGE TAG WITH AN UNDERSCORE, AND DO NOT LEAVE A CAPTION
    TRACK WITHOUT ONE. "en_GB" is not BCP 47; "en-GB" is. Audio.Language when it
    is set, and every caption track's Language always, are checked for shape
    before anything runs, and a bad one is refused with VideoAuthoringException
    rather than reaching ffmpeg or the muxer.

  * DO NOT CALL Write TWICE WITH THE SAME OutputPath CONCURRENTLY. The temporary
    file names are derived from the output's name, so two runs writing the same
    file would fight over them.

  * DO NOT READ THE COMMAND LINE AS A PROMISE ABOUT THE TEMPORARY FILES. They
    are named deterministically so that a dry run and a real run agree, but they
    are deleted when the run ends, successfully or not.

  * DO NOT ASSUME THE FFMPEG ON A DEVELOPER'S MACHINE HAS SVT-AV1. The Windows
    "essentials" builds do not, and a request for the default encoder then fails.
    Check with CbvAuthor.TryVerifyTools(out problem, out warnings), set
    AllowAv1EncoderFallback = true to author with libaom-av1 instead (much
    slower), or install a build with libsvtav1. See AV1 WITHOUT SVT-AV1.

  * DO NOT COMPARE A REAL RUN'S Commands WITH A DRY RUN'S AND EXPECT THEM EQUAL
    WHEN THE AV1 FALLBACK IS ON. Where it rewrote a pass, result.Commands names
    libaom-av1 and RenderCommands still names libsvtav1.

  * REMEMBER THAT AN OFF-THE-SHELF FILE WILL NOT PASS THE PROFILE. A plain
    Matroska with its cues at the end fails one rule on purpose. Pair
    Container = Matroska with FailWhenProfileFails = false.


WHAT THIS PACKAGE DOES NOT DO
=============================
  * IT DOES NOT PLAY ANYTHING. It has no decoder of its own and no presenter -
    the MP4 export decodes only through what the application registered - and
    it never opens an audio device.

  * IT DOES NOT EDIT. No trimming, no joining, no overlays, no transitions. It
    encodes one source into one output. The video-processing wrapper underneath
    it does all of that, and is a public package in its own right.

  * IT DOES NOT WRITE MP4, H.264, HEVC OR AAC. The whole family is built around
    a royalty-free codec pair, and authoring a file the player cannot open would
    be a strange thing to help with.

  * IT DOES NOT RENDER CAPTIONS INTO THE PICTURE. Caption tracks ride along as
    text, which is what makes them selectable, translatable and searchable.

  * IT DOES NOT TONE-MAP HDR. A high-dynamic-range source is encoded as it is
    found; the playback family presents it as BT.709 with one logged warning.

  * IT DOES NOT CAPTURE. The live writer is handed frames and samples; talking to
    a camera or a microphone belongs to the application (or a capture library).

  * IT DOES NOT PROBE YOUR SOURCE FOR YOU. Where a decision needs the source's
    duration - progress reporting - you supply it. FFProbe.Analyse, from the
    video-processing package, is one call away.

  * IT DOES NOT WRITE MULTILINGUAL CHAPTER TITLES INTO A WEBM THROUGH FFMPEG.
    See THE TWO ASYMMETRIES; the in-process WebM-profile path does write them.


WORKING EXAMPLES ON GITHUB
==========================
  https://github.com/ellisnet/CodeBrix.VideoPlayback

  tools/CodeBrix.VideoPlayback.AssetAuthoring
      The reference consumer: it builds the repository's own sample-video corpus
      - twenty-four files in four container profiles from two source clips -
      entirely through this library, verifies every one of them, and writes a
      manifest recording the exact command lines. Read CorpusEncoder.cs to see a
      plan entry turned into a request.

  tests/CodeBrix.VideoPlayback.Authoring.Tests
      Every argument decision asserted as a string with no ffmpeg running, then
      the same requests run for real against clips generated on the spot, then
      the results PLAYED with a decoder registered.


QUICK REFERENCE CARD
====================
TASK                                  DO THIS
------------------------------------  ------------------------------------------
Author a WebM-profile .cbv            CbvAuthor.Write(request)
Keep a source's OWN captions/chapters extract them first, then hand them in as
                                      Captions / ChaptersPath (see WHAT IS TAKEN
                                      FROM THE SOURCE)
Author a bespoke .cbv                 request.Flavour = VideoAuthoringFlavour.Bespoke
Author a master .cbvmaster            request.Flavour = VideoAuthoringFlavour.Master
  (alpha + lossless FLAC)               OutputPath = "clip.cbvmaster"
Force alpha in, or leave it out       Video.Alpha = AuthoringAlphaMode.Include / Exclude
Raise the alpha plane's quality       Video.AlphaConstantRateFactor = 20
24-bit lossless sound                 Audio.FlacBitDepth = 24
A master that is silent by intent     Audio.Silent = true (master only)
Keep the colour under transparency    Video.FillTransparentPixels = false
See the command without running it    CbvAuthor.RenderCommands(request)
Check ffmpeg is installed             CbvAuthor.TryVerifyTools(out string problem)
Check its encoders as well            CbvAuthor.TryVerifyTools(out problem, out warnings)
Author AV1 on a build without SVT-AV1 request.AllowAv1EncoderFallback = true
Start from a device class             DeviceClassPresets.Pi1080p.ApplyTo(request)
Resize keeping the aspect ratio       Video.FrameSize = AuthoringFrameSize.LongSide(1920)
Resize to an exact frame              Video.FrameSize = AuthoringFrameSize.Exact(1920, 1080)
Pin the frame rate                    Video.FrameRate = 30
Drop frames before the grade          Video.FrameRateMode = AuthoringFrameRateMode.Filter
Make scrubbing quick                  Video.KeyframeIntervalFrames = 60
Use the reference encoder             Video.Encoder = AuthoringVideoEncoder.LibAomAv1
Author a bespoke .cbv in process      Video.Encoder = AuthoringVideoEncoder.Av1Package
Author a WebM (Mode1) with no ffmpeg  Video.Encoder = AuthoringVideoEncoder.Av1Package
  encoder and no ffmpeg muxer           (Flavour WebMProfile, the default)
See the in-process WebM mux summary   result.MatroskaMux
Bake one colour grade                 Video.Luts.Add(new AuthoringLutInput(path))
Bake a chain, dialled back            Video.Luts.Add(new AuthoringLutInput(path, 40))
Keep the table it was graded with     Video.ComposedLutPath = "grades/intro.cube"
Choose the audio codec                Audio.Codec = AuthoringAudioCodec.LibVorbis
Rate-control Vorbis by quality        Audio.VorbisQuality = 5
Leave the sound out                   Audio.Include = false
Add a caption track                   Captions.Add(new AuthoringCaptionInput(p, "en", n, flags))
Add chapters                          request.ChaptersPath = "chapters.ffmeta"
Refuse anything needing Opus          request.RequireNoExtraPlaybackPackages = true
Author a deliberate non-profile file  Container = Matroska; CuesToFront = false;
                                        FailWhenProfileFails = false
Report progress                       SourceDuration + ProgressCallback
                                        (master: ProgressCallback alone)
Stop a run in progress                request.CancellationToken = source.Token
See what could not be kept            result.Notes
See the profile report                result.Profile
Judge somebody else's file            StreamableProfile.EvaluateFile(path)
Export a .cbv/.cbvmaster/.webm to MP4 VideoExporter.Run(new VideoExportRequest
                                        { SourcePath, OutputPath = "x.mp4" })
See what an export would do           VideoExporter.DryRun(request)
HEVC instead of H.264                 request.Codec = VideoExportCodec.Hevc (engine HevcOutput)
Composite a master over a picture     request.Backdrop = ExportBackdrop.FromImage("bg.png")
Composite a master over a video       request.Backdrop = ExportBackdrop.FromVideo("bg.mp4")
Export the picture only               request.IncludeAudio = false
Record live frames + sound to a file  new LiveAuthoringWriter(new LiveAuthoringRequest
                                        { OutputPath, Width, Height, FrameRate });
                                        WriteFrame / WriteAudio; Finish()
  ... as a bespoke .cbv / a master      request.Flavour = Bespoke / Master
Know when live encoding falls behind  writer.Status.IsBehindRealTime, or
                                        request.RealTimeStatusChanged
Trade quality for live speed          request.Video.CpuUsed (0..9, 8 by default)
Complete a recording after a crash    LiveAuthoringWriter.Recover(recordingPath)
Find recordings left unfinished       LiveAuthoringWriter.FindUnfinishedRecordings(folder)
Abandon a recording                   writer.Dispose() without Finish()
================================================================================
