================================================================================
AGENT-README: CodeBrix.VideoPlayback
A Guide for AI Coding Agents — CONSUMING the CodeBrix.VideoPlayback.MitLicenseForever NuGet package
================================================================================

OVERVIEW
========
CodeBrix.VideoPlayback plays video in .NET without a royalty-bearing codec, a
copyleft binary, or an MP4-family dependency anywhere in the shipped
application.

It reads two container families:

  * WebM and Matroska (.webm, .mkv) carrying AV1 video with Opus or Vorbis
    audio and any number of text caption tracks;
  * ".cbv" - a bespoke container this package writes and reads, laid out so that
    the whole index and every caption cue sit in front of the media data;
  * ".cbvmaster" - the same bespoke container in its MASTER form ("CodeBrix
    Video Mode3"): an optional ALPHA-PLANE track beside the picture, so the video
    has real transparency, and lossless FLAC sound. See "Master files" below.

It gives you the machinery around a codec, and no CODED codec: a demultiplexer, a
playback session with a transport and a clock, a zero-copy frame-buffer pool, a
one-slot frame mailbox, a managed SIMD YUV-to-BGRA converter, and an authoring
muxer. One video decoder is built in - the uncompressed one, for V_UNCOMPRESSED
tracks; a CODED format's decoder arrives as a separate package and registers
itself. Audio plays through CodeBrix.Audio.

It also carries everything a PRESENTER is made of, short of the drawing itself:
the render-path enums, the letterbox arithmetic, the composition context handed
to an overlay layer, the composed-effect chain, and the colour shader's source
text. A presenter package - CodeBrix.VideoPlayback.Skia, or one built on some
other drawing library - supplies a canvas and nothing else.

What that buys you: this package has NO native binaries, NO drawing dependency,
and exactly one NuGet dependency. It runs anywhere .NET 10 runs.

Target framework: .NET 10 or later. License: MIT.

    application ─► VideoPlaybackSession ─► VideoFramePresenter ─► your view
                          │                        (newest frame)
                          ├─ container reader (WebM/Matroska or .cbv)
                          ├─ IVideoDecoder    (built in for "raw"; from a
                          │                    decoder package for a coded one)
                          └─ PacketAudioPlayer (CodeBrix.Audio)

WHAT YOU MUST REGISTER. A file whose codec has no decoder fails with a message
naming the package to add. Nothing is guessed at and nothing is reflected on.

  video "raw"      works out of the box - the uncompressed decoder ships in this
                   package and is registered for you, so a V_UNCOMPRESSED track
                   plays with nothing installed (it stays a test and diagnostics
                   codec, not a distribution format)
  video "av01"     needs CodeBrix.VideoPlayback.Dav1d.BsdLicenseForever
                   referenced and CodeBrixVideoPlaybackDav1d.Register() called
                   (any other IVideoDecoderFactory serving "av01" works too, via
                   VideoDecoders.Register(...))
  audio "vorbis"   works out of the box - CodeBrix.Audio.Core has it built in
  audio "opus"     needs CodeBrix.Audio.Opus referenced and
                   CodeBrixAudioOpus.Register() called
  audio "flac"     a master file's lossless sound: needs a CodeBrix.Audio.Core
                   whose shared output serves FLAC packets (its
                   FlacPacketCodecFactory). Until the application's Core has it,
                   AudioDecoders.IsCodecSupported("flac") is false and such a
                   file opens only with PlayAudio = false

ASKING IN ADVANCE, WITHOUT OPENING ANYTHING. Both questions can be asked before
a file is opened, and neither starts a decoder, a device or a thread:

    VideoDecoders.IsCodecSupported("av01")     // the process-wide video registry
    AudioDecoders.IsCodecSupported("opus")     // the shared audio output

That is what a file browser or a preflight check wants, and it is what makes a
headless run honest: the audio question no longer needs a sound card to answer.


INSTALLATION
============
    dotnet add package CodeBrix.VideoPlayback.MitLicenseForever

Or in a project file:

    <PackageReference Include="CodeBrix.VideoPlayback.MitLicenseForever" Version="*" />

Its only dependency is CodeBrix.Audio.Core.MitLicenseForever - the managed
audio library, with Vorbis built in - which is pulled in for you. That package
ships no native audio engine, so by itself nothing is heard. Add, as your
application needs them:

  * CodeBrix.Audio.MitLicenseForever, to hear the sound on Linux, Windows or
    macOS - the desktop package that carries the native engine - or
    CodeBrix.Audio.Android.ApacheLicenseForever on Android (see "THE
    APPLICATION CHOOSES ITS AUDIO ENGINE" below);
  * CodeBrix.VideoPlayback.Dav1d.BsdLicenseForever, to play AV1 video - the
    dav1d binding with its self-built native libraries for Windows, macOS, Linux
    and Android, a separate package because it is BSD-2-Clause and carries
    natives;
  * CodeBrix.Audio.Opus.BsdLicenseForever, to play Opus audio;
  * CodeBrix.VideoPlayback.Skia.MitLicenseForever, if you would rather have
    frames drawn for you than draw them yourself. It is built around one class,
    SkiaVideoPresenter (with IVideoLayer for overlays), which composes the
    newest frame on an off-screen surface - on the graphics device through a
    single shader, or on the processor through the converter above - lets you
    draw over it, and blits it into whatever canvas your application owns. Its
    own consumer guide is src/CodeBrix.VideoPlayback.Skia/AGENT-README.txt in
    the repository, and AGENT-README.txt at the root of its package;
  * or CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever, the same presenter
    for an application that draws with CodeBrix.GraphicsCore (Skia's Graphite
    renderer on WebGPU) and wants no SkiaSharp. Its class is
    GraphicsCoreVideoPresenter, with the same members. Its own consumer guide is
    src/CodeBrix.VideoPlayback.GraphicsCore/AGENT-README.txt.

Nothing else. There is no native binary in this package and no platform-specific
build.

THE APPLICATION CHOOSES ITS AUDIO ENGINE. Neither this package nor either
presenter package references an audio engine; all of them reference only
CodeBrix.Audio.Core, which decodes but cannot make a sound. The application adds
the audio package for the platform it ships on:

    Windows, Linux, macOS   CodeBrix.Audio.MitLicenseForever
    Android                 CodeBrix.Audio.Android.ApacheLicenseForever

This is the same requirement the platform video-player add-ins already state.
A desktop application that referenced only the Skia package used to receive the
desktop audio natives through it; it no longer does, and until it adds
CodeBrix.Audio.MitLicenseForever itself its sessions are silent or fail when the
audio device is opened.

AND ONE PACKAGE THAT WRITES VIDEO.
CodeBrix.VideoPlayback.Authoring.MitLicenseForever WRITES the files this one
reads: one call turns a source video plus its caption and chapter text into a
".cbv", in either flavour, by driving the ffmpeg installed on the machine (its
file-fed entry points expect that ffmpeg, and a registered video-processing
engine, to be there). Its consumer guide is
src/CodeBrix.VideoPlayback.Authoring/AGENT-README.txt.
It also EXPORTS those files back out to standard MP4 (VideoExporter, namespace
CodeBrix.VideoPlayback.Authoring.Export) - see EXPORTING CODEBRIX VIDEO TO MP4 there.
Its live writer (LiveAuthoringWriter, namespace
CodeBrix.VideoPlayback.Authoring.Live) needs neither: an application that
RECORDS hands it frames and sound as they arrive, and it writes any of the three
flavours with no ffmpeg and no engine - see THE LIVE WRITER there.

ALL THESE PACKAGES ARE PUBLISHED TOGETHER, AT ONE VERSION. The core, the two
presenters and the authoring library carry the same date-stamped version block and
are packed in one run, so the presenters and the authoring library each depend on
the core at exactly the number they were built beside. Take them at matching
versions.


KEY NAMESPACES / USINGS
=======================
    using CodeBrix.VideoPlayback;               // VideoPlaybackSession, VideoPlaybackOptions,
                                                //   VideoPlaybackException
    using CodeBrix.VideoPlayback.Playback;      // VideoPlaybackState, VideoSeekMode, the event args
    using CodeBrix.VideoPlayback.Presentation;  // VideoFramePresenter
    using CodeBrix.VideoPlayback.Frames;        // VideoFrame, VideoFramePlane, the buffer pool
    using CodeBrix.VideoPlayback.Decoding;      // VideoDecoders, IVideoDecoder, colour metadata
    using CodeBrix.VideoPlayback.Color;         // VideoFrameConverter, BgraFrameBufferPool,
                                                //   ColorGrading, IColorGradingProvider, IColorGrade
    using CodeBrix.VideoPlayback.Color.Luts;    // Lut3D, LutInterpolation
    using CodeBrix.VideoPlayback.Captions;      // CaptionTrack, CaptionCue, CaptionFiles
    using CodeBrix.VideoPlayback.Chapters;      // Chapter, FfMetadataChapters
    using CodeBrix.VideoPlayback.Sources;       // IMediaSource and the five ways to open one
    using CodeBrix.VideoPlayback.Containers;    // MediaTrackInfo, MediaPacket, IMediaContainerReader,
                                                //   MediaContainers, StreamableProfile, LanguageTags
    using CodeBrix.VideoPlayback.Containers.Cbv;       // CbvReader, CbvMuxer, CbvAuthoring
    using CodeBrix.VideoPlayback.Containers.Matroska;  // MatroskaReader, MatroskaMuxer
    using CodeBrix.VideoPlayback.Containers.Ebml;      // EbmlReader, EbmlCrc32
    using CodeBrix.VideoPlayback.Containers.Ogg;       // OggAudioStream / OggAudioWriter,
                                                       //   OggReader / OggStreamWriter, OggChecksum
    using CodeBrix.VideoPlayback.Containers.Ivf;       // IvfReader / IvfWriter (authoring)
    using CodeBrix.VideoPlayback.Codecs;        // Av1Bitstream, RawVideoFormat,
                                                //   RawVideoDecoder(Factory) - the built-in codec
    using CodeBrix.VideoPlayback.Effects;       // IVideoFrameEffect, LutEffect, EffectComposer
    using CodeBrix.VideoPlayback.Rendering;     // VideoStretch, VideoRenderPath, VideoRectangle,
                                                //   VideoCompositionContext, VideoStretchMath,
                                                //   GpuUploadFence, the shader source
    using CodeBrix.VideoPlayback.Processing;    // PlaneScaler / FrameScaler, PlaneRotator /
                                                //   FrameRotator, FrameRateResampler,
                                                //   PlanarLutGrader, ReadOnlyPlanarFrame / PlanarFrame

Playing a file needs the first four. Everything else is there when you want it.


CORE API REFERENCE
==================

VideoPlaybackSession (CodeBrix.VideoPlayback) - the player
---------------------------------------------------------
    new VideoPlaybackSession()
    new VideoPlaybackSession(VideoPlaybackOptions options)

    void Open(string pathOrUrl)
    void Open(string pathOrUrl, FileSourceMode mode)
    void Open(Stream stream, string name = null, bool leaveOpen = false)
    void Open(PreloadedClip clip)
    void Open(IMediaSource mediaSource, bool leaveOpen = false)

    void Play()                 void Pause()      void Stop()
    void Seek(TimeSpan position)
    void Close()                void Dispose()

    TimeSpan Position { get; }          TimeSpan Duration { get; }
    bool IsPlaying { get; }             bool IsOpen { get; }
    bool IsLooping { get; set; }
    float Volume { get; set; }          bool IsMuted { get; set; }
    VideoPlaybackState State { get; }
    VideoPlaybackOptions Options { get; }

    IReadOnlyList<MediaTrackInfo> Tracks { get; }
    MediaTrackInfo VideoTrack { get; }   MediaTrackInfo AudioTrack { get; }
    VideoStreamInfo VideoStreamInfo { get; }
    IReadOnlyList<string> Notices { get; }

    VideoFramePresenter Presenter { get; }
    IVideoFrameBufferPool BufferPool { get; }

    IReadOnlyList<CaptionTrack> CaptionTracks { get; }
    CaptionTrack SelectedCaptionTrack { get; set; }     // null = captions off
    bool ShowForcedCaptions { get; set; }               // default true
    IReadOnlyList<CaptionCue> ActiveCues { get; }

    IReadOnlyList<Chapter> Chapters { get; }
    Chapter CurrentChapter { get; }
    void SeekToChapter(int index)
    bool NextChapter()        bool PreviousChapter()
    string TitleFor(Chapter chapter, IReadOnlyList<string> preferredLanguages)

    void RegisterDecoderFactory(IVideoDecoderFactory factory)   // this session only

    event EventHandler MediaOpened
    event EventHandler<VideoPositionChangedEventArgs> PositionChanged
    event EventHandler PlaybackEnded
    event EventHandler<MediaFailedEventArgs> MediaFailed
    event EventHandler<VideoFrameReadyEventArgs> FrameReady
    event EventHandler CaptionCuesChanged
    event EventHandler<ChapterChangedEventArgs> ChapterChanged

VideoPlaybackOptions - the knobs, all with working defaults
-----------------------------------------------------------
    VideoSeekMode SeekMode              Exact (default) | KeyFrameOnly
    int VideoQueueCapacity              32
    int AudioQueueCapacity              128
    long MaxTrackParkingBytes           32 MB per track
    TimeSpan PositionUpdateInterval     100 ms
    TimeSpan LateFrameTolerance         40 ms
    int ConsecutiveLateFramesBeforeSkip 4
    bool PlayAudio                      true
    int AudioSampleRate                 48000  (0 = leave the shared output alone)
    bool DecodeAheadWhilePaused         true
    VideoDecoderOptions DecoderOptions  Threads, MaxFrameDelay, FrameSizeLimit,
                                        ApplyFilmGrain (the pool is filled in for you)

VideoFramePresenter (…Presentation) - the hand-off to whatever draws
--------------------------------------------------------------------
    bool TryTakeLatest(out VideoFrame frame)   // you now own the frame; dispose it
    void Post(VideoFrame frame)                // the presenter takes its own reference
    // for a view that prepares pictures on a thread of its own, where a newer frame may overtake one that is ready:
    bool TryTakeAhead(out VideoFrame frame, out long clearedBefore)   // counted as nothing yet; you own the frame
    void NotifyPresented(VideoFrame frame)     // say one of these two, once, for each frame taken ahead
    void NotifySuperseded()
    long ClearCount { get; }                   // above clearedBefore: a seek or another file, do not show the frame
    bool HasFrame { get; }
    TimeSpan LastPresentedTimestamp { get; }
    event EventHandler Invalidated
    VideoFramePresenterStatistics GetStatistics()   // Posted/Presented/Superseded/Late
    void NotifyLateFrameDropped(int count = 1)
    void Clear()   void ResetStatistics()   void Dispose()

VideoFrame (…Frames) - one decoded picture, reference-counted
--------------------------------------------------------------
    VideoFramePlane Y, U, V           // IntPtr Data, int Stride, Width, Height,
                                      //   BytesPerSample; GetRowBytes(row)
    VideoFramePlane A                 // the alpha plane, or Empty - see below
    bool HasAlpha, IsAlphaPremultiplied
    void AttachAlpha(VideoFrame alphaFrame, bool premultiplied = false)
                                      // takes over the caller's reference
    VideoFrameBuffer Buffer
    int Width, Height, DisplayWidth, DisplayHeight
    VideoPixelLayout Layout           // Gray | I420 | I422 | I444
    int BitDepth, MaxSampleValue, ChromaShiftX, ChromaShiftY
    TimeSpan Timestamp                long PresentationTimestamp, FrameNumber
    bool IsKeyFrame
    VideoColorInfo Color              HdrMetadata Hdr        VideoFrameInfo Info
    int ReferenceCount { get; }
    VideoFrame Retain()               // +1; the SAME object, dispose it in turn
    void Dispose()                    // -1; at zero the buffer goes back to the pool
    static VideoFrame Create(VideoFrameBuffer buffer, in VideoFrameInfo info,
                             IVideoFrameBufferPool pool)

IVideoFrameBufferPool (…Frames) - where frames live
---------------------------------------------------
    VideoFrameBuffer Rent(VideoFrameBufferDescriptor descriptor)
    void Return(VideoFrameBuffer buffer)          // ANY thread; honours a fence in Tag
    VideoFrame TakeFrame()                        // default: allocates one
    void ReturnFrame(VideoFrame frame)            // default: keeps none; ANY thread

The session owns a PinnedFrameBufferPool and hands it to every decoder, so most
applications never implement this. Implement it only to supply memory of your own
- a graphics upload buffer, say - and honour the layout promises on
VideoFrameBuffer when you do: 64-byte-aligned planes, strides a multiple of 64,
both dimensions rounded up to 128 samples, 64 bytes of slack after each plane,
the chroma planes sharing a stride, and 10-bit and 12-bit samples as
little-endian 16-bit words justified towards the least significant bit.

The last two members recycle the small VideoFrame OBJECT that describes a buffer,
as distinct from the buffer itself. They have DEFAULT implementations - allocate
one, keep none - so an existing implementation compiles and behaves exactly as it
did. Override them if you care that playback allocates nothing per frame: there
is one frame object per decoded picture, about 128 bytes, and at sixty frames a
second that is a steady trickle of short-lived garbage the buffers were pooled
precisely to avoid. What you get back through ReturnFrame is already cleared, and
each object comes back at most once, so a plain free list is enough.

VideoFrameConverter (…Color) - planar YUV to BGRA on the CPU
------------------------------------------------------------
    static int GetBgraStride(int width)
    static int GetBgraBufferSize(int width, int height)
    static void ToBgra32(VideoFrame frame, Span<byte> destination, int destinationStride)
    static void ToBgra32(in VideoFramePlane y, in VideoFramePlane u, in VideoFramePlane v,
                         int width, int height, VideoPixelLayout layout, int bitDepth,
                         in VideoColorInfo color, Span<byte> destination, int destinationStride)
    static bool IsHardwareAccelerated { get; }

    BgraFrameBufferPool: Rent(width, height) / Return(buffer) / Allocations / Pooled
    BgraFrameBuffer: IntPtr Data, int Width/Height/Stride, Span<byte> AsSpan(), GetRow(row)

Colour lookup tables (…Color.Luts) and colour grading (…Color)
--------------------------------------------------------------
This library APPLIES colour tables; it does not read or write table files. A
finished table goes straight in:

    Lut3D  - a cube of colours. Size 2..129, Values (red fastest), Sample(...),
             CreateIdentity(size), DomainMinimum/DomainMaximum, HasDefaultDomain
    LutInterpolation.Tetrahedral (the default, and FFmpeg's) | Trilinear
             A presenter exposes the same enum as EffectInterpolation, where it
             governs the folding, the shader's read of the composed atlas and
             the processor path alike.

".cube" FILES are read by a colour-grading provider the application registers,
once, when it starts. Nothing is registered by default:

    IColorGradingProvider  string Name { get; }
                           IColorGrade ReadCubeFile(string path)
                           IColorGrade ReadCube(Stream stream, string fallbackName)
    IColorGrade            string Name { get; }
                           void Apply(Span<float> colors, double applyAtPercent,
                                      LutInterpolation interpolation)
    ColorGrading           static Provider (null when none), Register(provider)
                           (replaces an earlier one), Clear()

    // PackageReference: CodeBrix.VideoPlayback.Authoring.MitLicenseForever
    using CodeBrix.VideoPlayback.Authoring;
    CodeBrixVideoPlaybackAuthoring.RegisterColorGrading();        // at start-up

    presenter.Effects.Add(LutEffect.FromCubeFile("teal.cube", 60));

Without a provider LutEffect.FromCubeFile throws InvalidOperationException saying
exactly that; the picture is never silently left ungraded. Playing video, applying
a Lut3D and writing your own IVideoFrameEffect need no provider.

How a chain folds, in one line:

    colour = colour + ((effect(colour) - colour) * (percent / 100))

walked over the nodes of the chain's grid, each table sampled at ITS OWN size and
over ITS OWN domain. Order matters. An effect at 0 is skipped.

To make, fold and WRITE ".cube" files use CodeBrix.Imaging, namespace
CodeBrix.Imaging.ViewTransforms.Luts (CubeLutFile, LutLayer, LutComposer, Lut1D and
its own Lut3D); the Authoring package brings it. The provider above uses the same
code, so a grade previewed and the same grade baked are the same colours.

Sources (…Sources) - five ways in
----------------------------------
    MediaSources.Open(pathOrUrl, FileSourceMode.Streaming | MemoryMapped | Preloaded)
    new FileMediaSource(path)              streams from disk, seeks with the file system
    new MemoryMappedMediaSource(path)      free seeks, the operating system pages it
    PreloadedClip.FromFile(path)           whole file in a pooled buffer; .OpenSource()
    HttpMediaSource.Create(uri)            byte ranges when the server has them,
                                           progressive download when it does not
    new StreamMediaSource(stream)          any stream; seekable ones can seek
    new MemoryMediaSource(bytes)           bytes you already have

Decoder registration (…Decoding)
---------------------------------
    VideoDecoders.Register(IVideoDecoderFactory factory)     // process-wide, idempotent
    VideoDecoders.Unregister(factory)                        // returns true if it was there
    VideoDecoders.IsCodecSupported("av01")
    VideoDecoders.RegisteredFactories                        // highest priority first
    VideoDecoders.BuiltInRawVideoFactory                     // the built-in one, by name
    session.RegisterDecoderFactory(factory)                  // this session only, tried first
    VideoCodecIds.Av1 / Opus / Vorbis / Flac / WebVtt / SubRip / Ass / Raw

The registry starts with the built-in uncompressed factory (RawVideoDecoderFactory,
priority 0, serving "raw" and nothing else) already in it, so
IsCodecSupported("raw") is true before your first line runs. Register() is for
CODED formats arriving in their own package. To decorate or replace the built-in
one, register your own for "raw": on a session, which is always tried first, or
process-wide at a priority above 0 - at the same priority the built-in one was
there first and wins the tie. VideoDecoders.Clear(), which only a test has any
reason to call, leaves the built-in factory in place.

BuiltInRawVideoFactory NAMES that instance, so you need not hunt for it in
RegisteredFactories and guess which entry it is. It is an ordinary entry: pass it
to Unregister to take uncompressed video out of a process that must not have it,
and Clear puts that same object back. It is the same instance every time, so
ReferenceEquals against it is the reliable way to ask "is that the built-in one?".

    AudioDecoders.IsCodecSupported("opus")                   // asks, starts NOTHING
    AudioDecoders.SupportedCodecIds                          // asks, starts NOTHING

Audio decoders are not registered here - they live on CodeBrix.Audio's shared
output, where Vorbis is built in and Opus arrives with CodeBrixAudioOpus.Register().
AudioDecoders only ASKS, and asking opens no audio device, so a session built with
PlayAudio = false, a thumbnail extractor or a machine with no sound hardware can
still say "this file needs the Opus package". Building a decoder - which is what
happens when a session really is going to play sound - DOES open the device, so
never use that as the question.

Containers, for reading a file without playing it
--------------------------------------------------
    new MatroskaReader(IMediaSource source, bool leaveSourceOpen = false)
    new CbvReader(IMediaSource source, bool leaveSourceOpen = false)
    Both implement IMediaContainerReader:
        FormatName, Duration, CanSeek, Tracks, CaptionTracks, Chapters, Notices
        bool TryReadPacket(out MediaPacket packet)
        bool IsTrackExhausted(int trackId)
        TimeSpan? GetTrackEndTimestamp(int trackId)
        TimeSpan Seek(TimeSpan position, int keyFrameTrackId)

    IsTrackExhausted answers true only when the reader can PROVE that a track
    has no packets left. CbvReader knows from its index, exactly and before it
    has read anything, so it can tell you the sound has finished while the
    picture is still running. MatroskaReader can only be certain once it has
    read the whole file, because nothing in Matroska records where a track stops
    - cues index key frames, usually of the video track alone. False therefore
    means "not proven", never "there is definitely more".

    MediaContainers.Open(string pathOrUrl)                  the reader the header calls for
    MediaContainers.Open(IMediaSource source, bool leaveSourceOpen = false)

    Open sniffs the first four bytes and hands back the right reader - CbvReader
    for a file beginning "CBVF", MatroskaReader for one beginning with EBML's
    1A 45 DF A3. The EXTENSION is never consulted, which is exactly why the two
    ".cbv" flavours can share one name. A file that is neither is refused with a
    message quoting the bytes it actually began with. To ask the question
    yourself: MatroskaReader.IsMatroska(firstFourBytes), CbvReader.IsCbv(...).

The streamable profile - what makes a .cbv a .cbv
--------------------------------------------------
    StreamableProfile.EvaluateFile(string path)             open, walk, judge
    StreamableProfile.Evaluate(IMediaContainerReader reader, int outOfOrderPacketCount)
    StreamableProfile.CountOutOfOrderPackets(IMediaContainerReader reader)

    StreamableProfileReport
        IReadOnlyList<StreamableProfileRule> Rules
        int Failed        int Warnings       bool Passes
        string Verdict                       IEnumerable<...> FailedRules()
        ToString()        the whole report, as the cbvinfo tool prints it

    StreamableProfileRule
        string Rule       string Detail      StreamableProfileOutcome Outcome
        bool Passed       string Tag         ToString()   "[pass] rule - detail"

    The rules: AV1 video; Opus or Vorbis audio (FLAC in a master file, and
    nowhere else); WebVTT captions; the seek index
    in FRONT of the media data; every element a known size; a stated duration;
    timestamps that ascend within every track; and - as a RECOMMENDATION rather
    than a requirement, so it warns rather than fails - 8-bit 4:2:0 samples.
    Three of them are asked differently of a Matroska document and of a bespoke
    file, because the two containers state the same facts in different places.

    A warning never costs a file its pass. Nothing is decoded, so this runs with
    no codec package installed at all. This is the one implementation of those
    rules: the cbvinfo tool prints from it, and the authoring library checks
    every file it writes with it.

Authoring a .cbv file
----------------------
    CbvAuthoring.Write(new CbvAuthoringRequest { OutputPath, VideoIvfPath,
        AudioOggPath, ChaptersPath, Captions, AudioLanguage, VideoName, AudioName })
    CbvMuxer.Create(path) - AddVideoTrack / AddAudioTrack / AddCaptionTrack /
        AddChapters / WriteChunk / Complete, for building one packet at a time
    CaptionFiles.ReadFile(path, id, language, name, flags)   // .vtt and .srt
    FfMetadataChapters.ReadFile(path)                        // FFmpeg's chapter format
        (SORTS the chapters by start time and renumbers them from 0, whatever
        order the file lists them in - silently; equal starts keep file order)

    That is the muxer: it takes files an ENCODER already produced. To drive the
    encoder as well - one call from a source video to a finished ".cbv" in
    either flavour, with frame sizes, rate control, device-class presets and a
    baked colour grade - add CodeBrix.VideoPlayback.Authoring.MitLicenseForever
    (its file-fed entry points need ffmpeg on the machine that authors).

    ONE ASYMMETRY WORTH KNOWING WHILE READING FILES. A chapter can carry a title
    per language, and the bespoke flavour stores every one of them. A
    WebM-profile file authored by ffmpeg cannot: its Matroska muxer writes a
    single untagged chapter title, so such a file has exactly one title per
    chapter whatever the chapter source said. TitleFor(chapter,
    preferredLanguages) falls back to it, so an application need not care - but
    a chapter list that refuses to translate is explained by the file, not by a
    bug here. MatroskaMuxer, this library's own WebM writer, keeps every title's
    translation as a ChapterDisplay of its own. The hearing-impaired caption flag
    has a similar shape: ffmpeg says it in a WebM file only through the codec
    identifier D_WEBVTT/CAPTIONS; MatroskaMuxer writes that identifier AND the
    FlagHearingImpaired element, and this library's reader takes either as the
    flag.

Authoring a WebM or Matroska file - the managed muxer
------------------------------------------------------
    MatroskaMuxer.Write(new MatroskaAuthoringRequest { OutputPath, DocType,
        VideoIvfPath, VideoName, VideoLanguage, AudioOggPath | PacketAudio,
        AudioName, AudioLanguage, Captions, ChaptersPath, Title,
        CuesToFront = true, EvaluateProfile })     -> MatroskaAuthoringResult
    MatroskaDocType.WebM (default) | Matroska
    new MatroskaCaptionInput(path, language, name, CaptionTrackFlags)   // .vtt / .srt
    new MatroskaPacketAudioInput(codecId, codecPrivate, sampleRate, channels)
        { Packets = MatroskaAudioPacket(data, timestamp, duration),
          TrailingTrimSamples }                   // "opus" or "vorbis"
    MatroskaAuthoringResult: Path, SizeInBytes, DocType, Duration, Tracks
        (MatroskaAuthoredTrack: Number, Kind, CodecId, Name, Language,
        BlockCount), ChapterCount, CuePointCount, ClusterCount,
        CuesPrecedeClusters, Notices, ProfileReport, PassesProfile, FindTrack(kind)
    MatroskaMuxer.ApplicationName, MaximumClusterMilliseconds (5000),
        MaximumClusterBytes (5 MiB), OpusSeekPreRollNanoseconds (80 ms)

    This is how a CodeBrix Video Mode1 file - the WebM-profile flavour - is
    written WITHOUT FFmpeg: an IVF file of AV1 (from any encoder, or from
    IvfWriter), an Ogg Opus or Ogg Vorbis file or a list of audio packets, and
    the same caption and chapter files the bespoke muxer takes. Pure managed
    code, nothing installed, so it runs anywhere the library runs - a phone
    included. The defaults produce a Mode1 file: document type "webm", the index
    in front of the clusters, a file that passes StreamableProfile.

    WHAT IT WRITES. One Segment of known size: a SeekHead naming every other
    top-level element, Info (1 ms timestamp scale, Title, MuxingApp and
    WritingApp "CodeBrix.VideoPlayback", Duration), Tracks, Chapters (when there
    are any), Cues, then the clusters - or the Cues after the clusters with
    CuesToFront = false. Every element has a known size; there is no Void
    padding and no Tags element. Same inputs, same bytes: no random UIDs, no
    dates. The Title is request.Title; when that is null it is the chapter
    file's own file-level "title=" line (the one above its first [CHAPTER]),
    which is what FFmpeg makes of a chapter file it takes its metadata from. An
    empty Title writes none.

    TRACKS. Video "V_AV1": the av1C configuration record built from the stream's
    own sequence header, PixelWidth/Height, DefaultDuration from the IVF
    timestamps, and a Colour element (bit depth, chroma subsampling and siting,
    range, and matrix / transfer / primaries when the stream states them).
    Temporal delimiters and padding units are taken out of every block, as the
    AV1 mapping asks. Opus "A_OPUS": the OpusHead as CodecPrivate, CodecDelay =
    the pre-skip, SeekPreRoll = 80 ms, block timestamps on the stream's own
    timeline (the first packet at zero, the pre-skip still in), and the stream's
    end trim as DiscardPadding on the last block. Vorbis "A_VORBIS": the three
    setup headers Xiph-laced. Captions "D_WEBVTT/SUBTITLES" - or
    "D_WEBVTT/CAPTIONS" with FlagHearingImpaired for a hearing-impaired track -
    each cue a BlockGroup whose Block is "identifier LF settings LF text" with a
    BlockDuration, which is byte for byte what FFmpeg writes. A .srt file goes in
    as WebVTT with its text unchanged and no identifier or settings.

    CHAPTERS. One edition; one ChapterAtom per chapter with its start and end
    (an open end is closed at the next chapter's start, or the media's end), and
    one ChapterDisplay PER TITLE LANGUAGE - "title-fr=" in the .ffmeta becomes a
    second display with ChapLanguage "fre", so a file this muxer writes keeps
    every chapter title's translation (FFmpeg's writer drops them). The untagged
    title is written last, because a reader that keeps one display per chapter
    keeps the last one.

    LANGUAGES. Tags are BCP 47 on the way in and three-letter codes on the wire
    ("en" -> "eng", "fr" -> "fre"). A tag a three-letter code cannot say all of
    ("fr-CA") is also written in full as a BCP 47 element in a "matroska"
    document; a "webm" document has no such element, so the region is dropped
    and a line in result.Notices says so.

    CLUSTERS AND CUES. A cluster starts at every video key frame (the audio in
    front of the very first frame shares that frame's cluster), and at whatever
    block comes next once a cluster spans 5 seconds or holds 5 MiB. One CuePoint
    per video key frame - per cluster in a file with no video - plus a
    CueTrackPositions with CueDuration for every caption block, as FFmpeg writes.

WHAT THE MUXER REFUSES, with a message naming the file and the value: an IVF that
is not AV1, one with no frames, no sequence header in its first frame, a first
frame that is not a key frame, or timestamps that do not rise; packet audio that
is not Opus or Vorbis, an OpusHead whose channel count disagrees with the input,
packets out of order; a caption cue that starts at or after the end of the media,
or lasts less than a millisecond; chapters that overlap, share a start, end
before they start, or start at or after the end of the media; audio given twice;
no media at all; a missing input file (FileNotFoundException). A refused request
leaves NOTHING at the output path. The first pass writes its clusters to
"<OutputPath>.pass1.tmp" beside the output, which is always deleted.

Master files (.cbvmaster) - alpha and lossless sound
----------------------------------------------------
A master file is the bespoke container at format version 1. It may carry, beside
the picture, an ALPHA-PLANE track: the picture's alpha channel as a monochrome
video stream - luma only, FULL range (0 transparent, the largest sample opaque),
the same size and bit depth as the picture, and in LOCK STEP with it (the same
frame count, timestamps and key-frame positions). The colours are STRAIGHT unless
the track says otherwise. Its sound, when it has any, is FLAC. A master file
without an alpha track plays like a Mode2 file with lossless sound. A file may
instead be flagged SILENT (header flag bit 2, also version 1): silent BY INTENT,
with no audio track at all. A file with no audio track and no flag is silent BY
ABSENCE; treat the two alike (neither has sound to play) - the flag only records
that the author meant it. Silent plus any audio input is refused.

    CbvFormat.Version (0) / MasterVersion (1) / HighestReadableVersion
    CbvFormat.MasterFileExtension ".cbvmaster"   (a hint: readers sniff content)
    CbvTrackFlags.AlphaPlane, CbvTrackFlags.PremultipliedAlpha
    MediaTrackInfo.VideoRole        VideoTrackRole.Picture | AlphaPlane
    MediaTrackInfo.IsAlphaPlane, IsAlphaPremultiplied
    CbvReader.AlphaPlaneTrack       null when the file has none
    CbvReader.Version               0, or 1 for a master file
    CbvMuxer.FormatVersion          what the file being written will be stamped
    CbvHeaderFlags.Silent           bit 2; makes the file version 1
    CbvMuxer.Silent                 set before Complete; refuses an audio track
    CbvReader.IsSilent              true only for the flag (not for absence)

    VideoPlaybackSession.HasAlpha   true when the open file has an alpha plane
    VideoPlaybackSession.AlphaTrack the alpha-plane track, or null
    VideoPlaybackSession.IsSilent   true for a flagged bespoke file; false for
                                    Matroska/WebM and for silence by absence

    CbvAuthoringRequest.AlphaIvfPath   a second IVF: the alpha plane
    CbvAuthoringRequest.Silent         true = flag the file silent (no audio)
    CbvAuthoringRequest.PacketAudio    new CbvPacketAudioInput(codecId,
                                       codecPrivate, sampleRate, channels)
                                       { Packets = CbvAudioPacket(data, time, dur) }
                                       or { PacketSource = an IEnumerable that
                                       yields them on demand } - read TWICE
                                       (timing, then data), same packets both
                                       times; never both
    CbvAuthoringResult.AlphaTrackId, AlphaFrameCount, FormatVersion

MEMORY WHILE WRITING. CbvAuthoring.Write reads its inputs twice - once for every
chunk's timing, once more front to back while the muxer takes the chunks in
presentation order - so it holds one chunk at a time, however long the
recording. Audio supplied through PacketSource is read the same way; packets put
in Packets are, by their nature, already in memory.

WHAT THE PLAYER DOES WITH IT. The session runs a second decoder over the alpha
track (the same AV1 decoder package - dav1d decodes monochrome streams), pairs
each alpha frame with the picture frame of the same timestamp, and attaches it,
so every frame reaching session.Presenter has HasAlpha true and an A plane.
A seek lands both tracks on the same key frame. The processor converter then
writes PREMULTIPLIED BGRA with real opacity - each colour channel becomes
(c * a + 127) / 255, the opacity goes into the A byte - and a presenter shows it
over whatever the host drew behind it (CodeBrix.VideoPlayback.Skia does exactly
that on both of its render paths). A frame without an alpha plane converts
opaque, exactly as before.

    VideoFrameConverter.ToBgra32(frame, ...)   premultiplies when frame.HasAlpha
    VideoFrameConverter.PremultiplyByAlpha(alphaPlane, bitDepth, width, height,
        destination, stride, alreadyPremultiplied = false)
                                               the alpha step on its own, for a
                                               presenter that grades in between
    YuvShaderSource.Build(bool withAlpha) / Build(LutInterpolation, bool withAlpha)
                                               each also takes a YuvSampleStorage last
    YuvShaderSource.AlphaChild "aPlane"; uniforms alphaScale, alphaPremultiplied

WHAT THE MUXER REFUSES, with a message saying exactly what differs: an alpha
track declared before its picture, a second alpha track, a second picture beside
one, an alpha track of another size or bit depth, one that is not Gray, one that
is not full range, PremultipliedAlpha without AlphaPlane - and, when the file is
completed, any frame-count, timestamp or key-frame mismatch between the two. A
refused file writes NOTHING to its output. The reader checks lock step again from
the index and refuses a file that breaks it.

THE FLAC TRACK. Codec id "flac". Its codec-private data is a FLAC stream header
in Matroska's A_FLAC shape - "fLaC", then the metadata blocks with STREAMINFO
first - and each chunk is exactly ONE complete FLAC frame, sync code through
CRC-16. The muxer checks the header and that STREAMINFO agrees with the track's
sample rate and channel count. Nothing here decodes FLAC; the Matroska reader
maps A_FLAC tracks to the same codec id.

Taking a bespoke file APART - the container writers
----------------------------------------------------
The bespoke container is a TWO-WAY STREET. CbvAuthoring.Write muxes an IVF file
and an Ogg file INTO a ".cbv"; these write the same two shapes back OUT, from the
packets CbvReader hands you, with nothing re-encoded and no new dependency. That
is what a consumer needs to convert a ".cbv" to something else, to hand a track
to ffmpeg, or to take one file apart and build another.

    new IvfWriter(Stream output, string fourCharacterCode, int width, int height,
                  bool leaveOutputOpen = false)
    new IvfWriter(Stream output, string fourCharacterCode, int width, int height,
                  uint timeBaseNumerator, uint timeBaseDenominator,
                  bool leaveOutputOpen = false)
    IvfWriter.CreateAv1(string path, int width, int height)
    IvfWriter.CreateAv1(string path, int width, int height,
                        uint timeBaseNumerator, uint timeBaseDenominator)
        void WriteFrame(ReadOnlySpan<byte> data, TimeSpan timestamp)
        void WriteFrame(ReadOnlySpan<byte> data, long timestamp)   in time-base units
        void Complete()          back-patches the frame count; the stream must seek
        uint FrameCount          string FourCharacterCode   int Width / Height
        uint TimeBaseNumerator / TimeBaseDenominator
        const string Av1FourCharacterCode = "AV01"
        const uint TickTimeBaseDenominator = 10_000_000

    By default it states the time base 1/10,000,000 - one unit is one .NET tick
    - so a frame's timestamp IS its Ticks value and IvfReader gives it back
    unchanged. Given a time base of its own - one FRAME, the way an encoder's IVF
    output states it (1001/30000 for 29.97) - frames are written by index with
    the long overload (a TimeSpan is rounded to the nearest unit). That is the
    shape to hand CbvAuthoring.Write, which reads an IVF's time base as the
    track's frame duration.
    Complete() writes the frame count over the header, so an abandoned file
    declares zero frames rather than looking finished. Dispose does not complete.

    OggAudioWriter.CreateVorbis(path | Stream, ReadOnlySpan<byte> codecPrivate,
                                int sampleRate, bool leaveOutputOpen = false)
    OggAudioWriter.CreateOpus(path | Stream, ReadOnlySpan<byte> codecPrivate,
                              int preSkipSamples = 0, bool leaveOutputOpen = false)
        void WritePacket(ReadOnlySpan<byte> data, TimeSpan endTimestamp)
        void Complete()          writes the last page with the end-of-stream flag
        void Complete(long finalGranulePosition)     ...and states where it ends
        string CodecId           int GranuleSampleRate      long PacketsWritten
        const uint DefaultSerialNumber

    Feed it a container's own codecPrivate: the three Xiph headers for Vorbis,
    the OpusHead for Opus. The OpusTags comment header is SYNTHESISED, because no
    container stores one and an Ogg Opus file is invalid without it. endTimestamp
    is where the packet ENDS - for a packet from OggAudioStream, Timestamp +
    Duration - and the granule positions are computed from it: samples at the
    track's rate for Vorbis, samples at 48 kHz offset by the pre-skip for Opus.
    They never move backwards.

    A SOURCE'S TRAILING TRIM IS THE ONE THING TIMESTAMPS CANNOT SAY, so state it:
    Complete(finalGranulePosition). An encoder's tail padding lives in nothing but
    the final page's granule, which it makes SMALLER than decoding every packet
    would produce, and a granule worked out from a packet's end timestamp is by
    definition the untrimmed number - so plain Complete() declares no end trim.
    For audio read with OggAudioStream, the value that reproduces the source
    exactly is the sum of the packets' SampleCount less its TrailingTrimSamples.
    State that and the round trip loses nothing at all; the priming travels in the
    OpusHead and never needed help. THE RULE: not negative (-1 is the page
    header's "no packet ends here", not a position), never greater than the
    granule the packets' own timestamps reach - that would declare audio the file
    does not carry - and never below one an already-written page carries, because
    granule positions do not go backwards. SMALLER is the whole point and is
    allowed by any amount. A refused value writes nothing, so the file can still
    be completed with one that passes.

    new OggStreamWriter(Stream output, uint serialNumber, bool leaveOutputOpen = false)
        void WritePacket(ReadOnlySpan<byte> data, long granulePosition)
        void FlushPage()   void Complete()   void Complete(long finalGranulePosition)
        long PagesWritten   uint SerialNumber

    The framing layer under it, and the mirror of OggReader: packets in, pages
    out, with the segment table, the sequence numbers, the continuation flag and
    the checksums looked after. Use it directly only to interleave several
    logical streams into one file.

    OggAudioStream.SplitXiphCodecPrivate(codecPrivate, out identification,
                                         out comment, out setup)

    The exact inverse of OggAudioStream.BuildXiphCodecPrivate, which a container
    reader used to pack those three headers into one block. It is published so
    nobody has to re-derive the 0xFF-run length decoding, which looks simple and
    goes subtly wrong when a header is an exact multiple of 255 bytes long. A
    malformed block is refused with a message saying which way it is malformed.

    OggChecksum.Compute(ReadOnlySpan<byte> page)

    THE OGG PAGE CHECKSUM IS NOT THE SAME CRC-32 AS EbmlCrc32, and the two never
    agree. EBML - and zlib, zip, PNG and Matroska with it - uses the REFLECTED
    polynomial 0xEDB88320 with 0xFFFFFFFF at both ends. Ogg uses polynomial
    0x04C11DB7 the other way round, an initial value of ZERO, and no final
    exclusive-or. Feed a page to the wrong one and you get a plausible number
    that never matches, on every page, for ever. Both are public so that neither
    has to be guessed at. Zero the page's own four checksum bytes before
    computing, then store the answer there little-endian.


The effect chain (…Effects) - what a presenter grades with
----------------------------------------------------------
A chain of colour effects is folded ONCE, when the chain changes, into a single
three-dimensional lookup table. Ten effects then cost what one costs: a graphics
presenter samples that table once per pixel, and the processor path reads it the
same way, so the two paths grade identically. None of it needs a presenter, a
graphics context, a frame or a window.

    IVideoFrameEffect      string Name { get; }
                           void Compose(EffectComposer composer)

    LutEffect              new LutEffect(Lut3D lut [, string name [, double percent]])
                           new LutEffect(IColorGrade grade, double percent = 100)
                           static LutEffect FromCubeFile(string path [, double percent])
                               (needs a registered provider - see ColorGrading)
                           ApplyAtPercent, Lut3D or Grade (the other is null)

    EffectComposer         const int DefaultSize = 33
                           new EffectComposer(int size = DefaultSize)
                           static Lut3D Compose(IEnumerable<IVideoFrameEffect> effects,
                                                int size = DefaultSize)
                           Size, NodeCount, Interpolation
                           Reset(), ApplyLut(lut, percent),
                           ApplyGrade(grade, percent),
                           Apply(VideoColorTransform transform),
                           GetNode(r, g, b, out red, out green, out blue), ToLut3D()

    VideoColorTransform    delegate void (ref float red, ref float green, ref float blue)

  An effect is anything expressible as "this colour becomes that colour".
  Anything that needs to see a pixel's NEIGHBOURS - a blur, a sharpen, a warp -
  is not an effect; it is an overlay layer, and a presenter gives it a canvas.

    Lut3D graded = EffectComposer.Compose(new IVideoFrameEffect[]
    {
        LutEffect.FromCubeFile("film-stock.cube", 70),
        LutEffect.FromCubeFile("cool-shadows.cube"),
    });

Presenting (…Rendering) - the pieces a presenter is built from
--------------------------------------------------------------
Everything here is drawing-library-free on purpose, so that CodeBrix.VideoPlayback.Skia,
CodeBrix.VideoPlayback.GraphicsCore and any other presenter share one definition
rather than copying it.

    VideoRenderPath        GpuAuto (default) | GpuNoFallback | Cpu - what you WANT
    VideoRenderBackend     Gpu | Cpu - what is actually RUNNING
    VideoRenderPathChangedEventArgs   Backend, Reason
    VideoStretch           None | Fill | Uniform | UniformToFill

    VideoRectangle         a rectangle in floating-point pixels, and no more
                           new VideoRectangle(left, top, right, bottom)
                           Create(left, top, width, height) / Create(width, height)
                           Left, Top, Right, Bottom, Width, Height, MidX, MidY,
                           IsEmpty, Empty, equality, ToString

    VideoStretchMath       static VideoRectangle ComputeDestination(
                               VideoRectangle destination,
                               int contentWidth, int contentHeight,
                               VideoStretch stretch)
                           The letterbox arithmetic, on its own - the same answer
                           a host view needs for "where on screen is this pixel".

    VideoCompositionContext   what an overlay layer is told: VideoRect (a
                           VideoRectangle), FrameWidth/Height, DisplayWidth/Height,
                           Timestamp, FrameNumber, Backend, EffectsActive

    VideoCompositionStatistics   FramesComposed, FramesDrawn, SurfaceAllocations,
                           EffectCompositions

    GpuUploadFence         IVideoFrameFence: IsSignaled, Signal(). A presenter puts
                           one in a frame buffer's Tag before a texture upload and
                           signals it once the graphics commands are submitted, so
                           the pool cannot recycle memory a driver is still reading.

    LutAtlas               the composed grid as the two-dimensional strip a shader
                           samples: BytesPerPixel, GetWidth(size), GetHeight(size),
                           Write(EffectComposer, Span<byte>, stride)

    CpuLutApplier          Apply(Lut3D, BgraFrameBuffer, LutInterpolation) - the
                           per-pixel road, read exactly as the shader reads it

    YuvShaderUniforms      Create(in VideoColorInfo, bitDepth, layout, monochrome)
                           the matrix rows, offsets and chroma-siting numbers a
                           colour shader is handed - a pure function of the frame

    YuvShaderSource        Build() / Build(LutInterpolation) / NeedsFilteredAtlas(...)
    YuvSampleStorage       SingleChannel (default) | TwoByteChannels - how a presenter
                           stored a plane's samples in its texture. TwoByteChannels is a
                           10- or 12-bit plane uploaded as it is into a two-channel 8-bit
                           texture, for a drawing library with no 16-bit single-channel
                           one; Build(withAlpha, storage) and Build(interpolation,
                           withAlpha, storage) join the two bytes in the shader. The
                           uniforms are the same either way.
                           Build(bool withAlpha) / Build(LutInterpolation, bool withAlpha)
                           - the alpha variants read AlphaChild and return
                           premultiplied colour with real opacity
                           LumaChild, ChromaBlueChild, ChromaRedChild, LookupChild
                           The shader's SOURCE TEXT, in SkSL. It is content, not a
                           dependency: this package compiles nothing and references
                           no drawing library. A presenter takes the string, compiles
                           it with whatever library it is built on, and binds the
                           four children named above.


FRAME PROCESSING (managed scaler / rotator / frame-rate / LUT) (…Processing)
---------------------------------------------------------------------------
Four managed primitives for engines that have no FFmpeg (Android, a frame-buffer
device): resize, turn, change the frame rate, apply a colour grade. All of them
work on PLANES - spans plus geometry - so they serve a decoded VideoFrame, an
authoring frame and an export backdrop alike without referencing any of those
types. On a desktop with FFmpeg, the FFmpeg path stays the default; these are
the path for everything else, and the tests measure them against FFmpeg.

Sample conventions everywhere: 8-bit samples are one byte; 10- and 12-bit are
two bytes, little-endian, value in the LOW bits; strides are in BYTES; 4:2:0 /
4:2:2 chroma is half size ROUNDED UP; RGBA is 8-bit interleaved R,G,B,A. Source
and destination must never overlap - use a second buffer. Only the visible
samples of each destination row are written.

    ProcessingFrameLayout  Gray | I420 | I422 | I444 (same numbers as
                           VideoPixelLayout) | Rgba

    ReadOnlyPlanarFrame    ref struct - a SOURCE frame over the caller's memory
    PlanarFrame            ref struct - a DESTINATION frame; AsReadOnly()
                           CreateI420 / CreateI422 / CreateI444(width, height,
                               bitDepth, y, yStride, u, uStride, v, vStride
                               [, alpha, alphaStride])
                           CreateGray(width, height, bitDepth, y, yStride
                               [, alpha, alphaStride])
                           CreateRgba(width, height, rgba, stride)
                           Layout, Width, Height, BitDepth (8/10/12),
                           BytesPerSample, MaxSampleValue, ChromaShiftX/Y,
                           ChromaWidth/Height, Plane0/1/2 + Stride0/1/2,
                           Alpha + AlphaStride, HasAlphaPlane
                           The factories validate every plane against the
                           geometry and name the plane that is too small.

    ScalingFilter          Bilinear | Lanczos3
    PlaneScaler            new PlaneScaler(srcW, srcH, dstW, dstH, filter)
                               - holds the weight tables for ONE geometry;
                               reuse it for a stream of frames
                           Scale(source, srcStride, destination, dstStride,
                                 bytesPerSample (1|2), channels (1|4),
                                 maxSampleValue)
                           static Scale(source, srcW, srcH, srcStride,
                                 destination, dstW, dstH, dstStride,
                                 bytesPerSample, channels, filter, maxSampleValue)
                           static ScalingFilter ChooseDefault(srcW, srcH, dstW, dstH)
                               - Lanczos3 when EITHER axis shrinks, else Bilinear
                           IsIdentity - same geometry = byte-identical row copy
    FrameScaler            new FrameScaler(layout, srcW, srcH, dstW, dstH, filter)
                           Scale(in ReadOnlyPlanarFrame, in PlanarFrame)
                           static Scale(in source, in destination, filter)
                           static ScaleWithDefaultFilter(in source, in destination)
                           Scales luma, both chroma planes (with their own
                           rounded-up half geometry) and the alpha plane.

    RotationAngle          None | Clockwise90 | Rotate180 | Clockwise270
                           (value = clockwise degrees)
    PlaneRotator           Rotate(source, w, h, srcStride, destination,
                                  dstStride, bytesPerSample, channels, angle,
                                  flipHorizontal = false, flipVertical = false)
                           GetRotatedSize(w, h, angle, out rw, out rh)
                           FromDisplayMatrixRotation(double degrees) - the
                               engine's counter-clockwise display-matrix angle
                               to the clockwise turn that makes it upright
                               (-90 -> Clockwise90)
                           Flips first, then the rotation. Exact: samples move,
                           values never change.
    FrameRotator           Rotate(in source, in destination, angle,
                                  flipHorizontal = false, flipVertical = false)
                           CanRotate(layout, width, height, angle)

    FrameRateResampler     new FrameRateResampler(num, den [, srcNum, srcDen])
                           FrameRateDecision Push(TimeSpan timestamp)
                           FrameRateDecision Push(long pts, long tbNum, long tbDen)
                           FrameRateDecision Complete() / Complete(TimeSpan end)
                               / Complete(long end, tbNum, tbDen)
                           TimeSpan GetOutputTimestamp(long n)  (n * den / num)
                           long GetOutputIndex(TimeSpan)
                           static FrameRateDecision[] Plan(timestamps, end,
                               num, den [, srcNum, srcDen])
                           NextOutputIndex, SourceFramesPushed, Reset()
    FrameRateDecision      HasFrame, SourceIndex, SourceTimestamp,
                           FirstOutputIndex, OutputCount (0 = dropped,
                           2+ = duplicated), IsDropped, IsDuplicated

    PlanarLutGrader        new PlanarLutGrader(Lut3D lut,
                               LutInterpolation interpolation = Tetrahedral)
                           Apply(in source, in destination,
                                 VideoMatrixCoefficients matrix,
                                 VideoColorRange range)
                           static Apply(lut, in source, in destination,
                                 matrix, range, interpolation = Tetrahedral)

  The four in one breath:

    // Resize a 10-bit 4:2:0 frame for a 720p export.
    var scaler = new FrameScaler(ProcessingFrameLayout.I420, 1920, 1080,
                                 1280, 720, ScalingFilter.Lanczos3);
    scaler.Scale(
        ReadOnlyPlanarFrame.CreateI420(1920, 1080, 10, y, 3840, u, 1920, v, 1920),
        PlanarFrame.CreateI420(1280, 720, 10, outY, 2560, outU, 1280, outV, 1280));

    // Turn a phone clip upright.
    RotationAngle turn = PlaneRotator.FromDisplayMatrixRotation(-90);   // Clockwise90
    FrameRotator.Rotate(source, destination, turn);

    // 29.97 -> 30: one decision per source frame, one frame late.
    var fps = new FrameRateResampler(30, 1);
    FrameRateDecision d = fps.Push(pts, 1001, 30000);   // decides the PREVIOUS frame
    for (long i = 0; i < d.OutputCount; i++)
        Emit(previousFrame, fps.GetOutputTimestamp(d.FirstOutputIndex + i));
    // ... and at the end: d = fps.Complete(endPts, 1001, 30000);

    // Grade a frame with a table, staying in YUV.
    var grader = new PlanarLutGrader(lut);              // a Lut3D
    grader.Apply(source, destination, VideoMatrixCoefficients.Bt709,
                 VideoColorRange.Limited);

  The rules each one keeps:

    Scaler     separable two-pass, centre-aligned, edges clamped; kernels widen
               by the factor when shrinking (as FFmpeg's do); results clamped to
               [0, maxSampleValue]; RGBA channels scaled independently, NOT
               premultiplied (as FFmpeg) - premultiply around the call if hard
               transparent edges matter.
    Rotator    quarter turns of 4:2:0 need EVEN width and height (refused with an
               ArgumentException naming the odd dimension); quarter turns of
               4:2:2 are NotSupportedException (they would be 4:4:0); half turns
               and flips always work.
    Frame rate drop/duplicate only - no blending. Slot = round(timestamp * rate)
               (halves away from zero); the later of two frames in one slot wins;
               a frame fills every slot up to the next frame's slot. Output n is
               at n * den / num exactly. Push the stream's own pts + time base
               for exactness - a TimeSpan tick can tip an exact half.
    LUT grader YUV -> RGB (BT.709 or BT.601, studio or full range, 8/10/12-bit,
               the converter's own constants) -> Lut3D.Sample -> back to the SAME
               layout, matrix, range and depth. 4:2:0 / 4:2:2 chroma: bilinear
               (centre-sited) upsample for the grade, box-average of the grade's
               CHANGE back down, added to the original chroma - an identity table
               returns the frame exactly. Gray is refused (a 3-D table needs
               colour); an Unspecified matrix is an ArgumentException; other
               matrices are NotSupportedException. RGBA is graded directly, alpha
               kept.


COMPLETE EXAMPLES
=================

1. Play a file and repaint a view when a frame arrives.

    using System;
    using CodeBrix.VideoPlayback;
    using CodeBrix.VideoPlayback.Frames;

    VideoPlaybackSession session = new VideoPlaybackSession();
    session.MediaOpened += (s, e) => Console.WriteLine($"{session.Duration} of video");
    session.MediaFailed += (s, e) => Console.WriteLine(e.Message);
    session.FrameReady += (s, e) => myView.Invalidate();   // mark dirty; draw later

    session.Open("clip.cbv");
    session.Play();

    // ... on the thread that draws, inside your paint handler:
    if (session.Presenter.TryTakeLatest(out VideoFrame frame))
    {
        using (frame)
        {
            // frame.Y / frame.U / frame.V are the planes; see example 2.
        }
    }

2. Turn the newest frame into BGRA pixels you can blit.

    using System;
    using CodeBrix.VideoPlayback.Color;
    using CodeBrix.VideoPlayback.Frames;

    BgraFrameBufferPool pixels = new BgraFrameBufferPool();

    if (session.Presenter.TryTakeLatest(out VideoFrame frame))
    {
        using (frame)
        {
            BgraFrameBuffer surface = pixels.Rent(frame.Width, frame.Height);
            try
            {
                VideoFrameConverter.ToBgra32(frame, surface.AsSpan(), surface.Stride);
                // surface.Data is a 64-byte-aligned pointer to Width * Height BGRA pixels.
            }
            finally
            {
                pixels.Return(surface);
            }
        }
    }

3. Register a decoder package and play AV1.

    using CodeBrix.VideoPlayback;
    using CodeBrix.VideoPlayback.Dav1d;   // from CodeBrix.VideoPlayback.Dav1d.BsdLicenseForever

    // At start-up, once. Gated and idempotent; registers the dav1d factory for "av01".
    CodeBrixVideoPlaybackDav1d.Register();

    VideoPlaybackSession session = new VideoPlaybackSession();
    session.Open("https://example.invalid/clip.webm");
    session.Play();

4. Play Opus audio.

    using CodeBrix.Audio.Opus;   // from CodeBrix.Audio.Opus.BsdLicenseForever
    using CodeBrix.Audio.Wave;
    using CodeBrix.VideoPlayback;

    SharedAudioOutput.Configure(48000);   // before the first sound of any kind
    CodeBrixAudioOpus.Register();

    VideoPlaybackSession session = new VideoPlaybackSession();
    session.Open("clip.webm");
    session.Play();

5. A clip that ships with the application, loaded once and played over and over.

    using CodeBrix.VideoPlayback;
    using CodeBrix.VideoPlayback.Sources;

    PreloadedClip logo = PreloadedClip.FromFile("assets/logo.cbv");   // at start-up

    VideoPlaybackSession session = new VideoPlaybackSession();
    session.Open(logo);          // no file-system work at all
    session.IsLooping = true;
    session.Play();

6. Scrub, and choose how precise the landing has to be.

    using System;
    using CodeBrix.VideoPlayback;
    using CodeBrix.VideoPlayback.Playback;

    VideoPlaybackOptions options = new VideoPlaybackOptions
    {
        SeekMode = VideoSeekMode.Exact,          // KeyFrameOnly is instant but coarse
        PositionUpdateInterval = TimeSpan.FromMilliseconds(50),
    };

    VideoPlaybackSession session = new VideoPlaybackSession(options);
    session.PositionChanged += (s, e) => scrubber.Value = e.Position.TotalSeconds;
    session.Open("clip.mkv");
    session.Seek(TimeSpan.FromMinutes(3));

7. Show captions.

    using System;
    using CodeBrix.VideoPlayback;
    using CodeBrix.VideoPlayback.Captions;

    foreach (CaptionTrack track in session.CaptionTracks)
    {
        Console.WriteLine($"{track.Language} {track.Name} {track.Flags}");
    }

    session.SelectedCaptionTrack = session.CaptionTracks[0];   // null switches them off

    session.CaptionCuesChanged += (s, e) =>
    {
        foreach (CaptionCue cue in session.ActiveCues)
        {
            Console.WriteLine(cue.Text);       // cue.Settings holds the raw placement string
        }
    };

8. Walk the chapters.

    using System;
    using CodeBrix.VideoPlayback;
    using CodeBrix.VideoPlayback.Chapters;

    string[] preferred = new[] { "fr", "en" };

    foreach (Chapter chapter in session.Chapters)
    {
        Console.WriteLine($"{chapter.Start} {session.TitleFor(chapter, preferred)}");
    }

    session.ChapterChanged += (s, e) => Console.WriteLine($"now in {e.Chapter?.Index}");
    session.SeekToChapter(2);
    session.NextChapter();

9. Author a .cbv file from an encoder's output.

    using CodeBrix.VideoPlayback.Captions;
    using CodeBrix.VideoPlayback.Containers.Cbv;

    CbvAuthoringRequest request = new CbvAuthoringRequest
    {
        OutputPath = "clip.cbv",
        VideoIvfPath = "video.ivf",     // an AV1 elementary stream
        AudioOggPath = "audio.ogg",     // Ogg VORBIS - see the note below
        ChaptersPath = "chapters.ffmeta",
        AudioLanguage = "en",
    };

    request.Captions.Add(new CbvCaptionInput(
        "captions.en.vtt", "en", "English", CaptionTrackFlags.Default));

    CbvAuthoringResult result = CbvAuthoring.Write(request);

  THE SOUND IN A BESPOKE ".cbv" IS VORBIS. That flavour exists so that the file
  plays with CodeBrix.VideoPlayback - whose one dependency, CodeBrix.Audio.Core,
  has Vorbis built in - plus a video decoder package, and NOTHING else (sound
  output on the desktop still needs CodeBrix.Audio). Opus needs the
  application to reference CodeBrix.Audio.Opus and call CodeBrixAudioOpus.Register(),
  which is one package more than the flavour promises, so no authoring surface puts
  it there: the authoring library refuses a bespoke request whose audio would be
  Opus, and the cbvmux tool refuses an Ogg Opus input. Opus is fully supported, and
  is the DEFAULT, in the WEBM-PROFILE flavour, which is what a file served over the
  web should be.

  This low-level muxer is deliberately permissive about it, and that is not an
  oversight: it is the piece the container's own tests drive to build files no
  authoring surface would write.

10. Author a WebM (Mode1) file from an encoder's output, with no FFmpeg.

    using CodeBrix.VideoPlayback.Captions;
    using CodeBrix.VideoPlayback.Containers.Matroska;

    MatroskaAuthoringRequest request = new MatroskaAuthoringRequest
    {
        OutputPath = "clip.webm",
        VideoIvfPath = "video.ivf",       // AV1
        AudioOggPath = "audio.ogg",       // Ogg Opus (the Mode1 default) or Vorbis
        ChaptersPath = "chapters.ffmeta",
        AudioLanguage = "en",
        Title = "My clip",
        EvaluateProfile = true,           // judge the finished file
    };

    request.Captions.Add(new MatroskaCaptionInput(
        "captions.en.vtt", "en", "English", CaptionTrackFlags.Default));

    MatroskaAuthoringResult result = MatroskaMuxer.Write(request);
    if (!result.PassesProfile) Console.WriteLine(result.ProfileReport);
    foreach (string notice in result.Notices) Console.WriteLine(notice);

  An encoder that hands its audio over in memory supplies PacketAudio instead of
  AudioOggPath: new MatroskaPacketAudioInput("opus", opusHead, 48000, channels)
  with one MatroskaAudioPacket per packet, timed on the stream's own timeline
  (the first packet at zero, the pre-skip still in - the muxer states it as
  CodecDelay) and TrailingTrimSamples for the padding at the very end.

11. Read a file's structure without playing it.

    using System;
    using CodeBrix.VideoPlayback.Containers;
    using CodeBrix.VideoPlayback.Containers.Matroska;
    using CodeBrix.VideoPlayback.Sources;

    using MatroskaReader reader = new MatroskaReader(new FileMediaSource("clip.webm"));

    Console.WriteLine($"{reader.DocType} {reader.Duration}");
    foreach (MediaTrackInfo track in reader.Tracks) Console.WriteLine(track);

    while (reader.TryReadPacket(out MediaPacket packet))
    {
        // packet.Data is borrowed until the next call - copy it to keep it.
    }


MINIMUM VIABLE PROJECT TEMPLATE
===============================
Project file:

    <Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup>
        <OutputType>Exe</OutputType>
        <TargetFramework>net10.0</TargetFramework>
      </PropertyGroup>
      <ItemGroup>
        <PackageReference Include="CodeBrix.VideoPlayback.MitLicenseForever" Version="*" />
      </ItemGroup>
    </Project>

Program.cs - plays a file to the end and reports what it saw. It needs no video
decoder because it never asks for one: it reads the container and the audio only.

    using System;
    using System.Threading;
    using CodeBrix.VideoPlayback;
    using CodeBrix.VideoPlayback.Containers;
    using CodeBrix.VideoPlayback.Containers.Matroska;
    using CodeBrix.VideoPlayback.Sources;

    using MatroskaReader reader = new MatroskaReader(new FileMediaSource(args[0]));

    Console.WriteLine($"{reader.FormatName}, {reader.Duration}");
    foreach (MediaTrackInfo track in reader.Tracks) Console.WriteLine($"  {track}");
    foreach (string notice in reader.Notices) Console.WriteLine($"  note: {notice}");

    int packets = 0;
    while (reader.TryReadPacket(out MediaPacket _)) packets++;
    Console.WriteLine($"{packets} packets");

To play it as well, register a video decoder package and swap the body for
example 1.


PERFORMANCE TIPS
================
- THE ENCODER'S TAIL PADDING IS TRIMMED FOR YOU, AND YOU NEED DO NOTHING. Every
  encoder pads the end of what it encodes, and the CONTAINER records how much: a
  .cbv track header states it once, Matroska states it as a DiscardPadding on
  the track's last block. The session passes both to CodeBrix.Audio - the block
  value on the packet itself, and the track-level value through
  PacketAudioPlayer.SetTrailingTrim - so those frames are held back and never
  reach the mixer. A file whose container states no padding is played whole,
  which is also correct.

- CALL SharedAudioOutput.Configure(48000) AT START-UP. Media carries 48 kHz, it
  is the only rate Opus decodes at, and when the device runs at the media's rate
  no rate conversion happens at all. An application that has already played a
  44.1 kHz sound effect has started the shared output at 44.1 kHz, and every
  video after that runs through an interpolator.

- TAKE THE FRAME ON THE DRAWING THREAD, NOT IN THE EVENT. FrameReady fires on
  the decoding thread. Mark the view dirty there and call
  Presenter.TryTakeLatest inside your paint handler - that way you always draw
  the newest frame instead of whichever one was current when the event fired,
  and you never block decoding.

- DISPOSE EVERY FRAME YOU TAKE, EXACTLY ONCE. A frame you hold is a buffer the
  pool cannot reuse. Holding two or three is normal; holding a hundred is a
  leak.

- CHOOSE THE SOURCE MODE FOR THE JOB. A long film: FileSourceMode.Streaming, or
  MemoryMapped if it is seeked about a lot. A short clip played repeatedly:
  PreloadedClip, loaded once at start-up. Over a network: HttpMediaSource - and
  prefer files whose index is at the FRONT, because those open in one request.

- REUSE THE BGRA BUFFER. BgraFrameBufferPool exists so that converting a frame
  allocates nothing after the first one. Rent, convert, blit, return.

- WATCH THE COUNTERS RATHER THAN GUESSING. PinnedFrameBufferPool.GetStatistics()
  should show Allocations flat after the first few frames; a rising count means
  the frame size is changing or frames are being held. The presenter's
  Superseded count rising is the display being slower than the video, which is
  fine; its Late count rising is the DECODER falling behind, which is not.

- 8-BIT 4:2:0 IS THE FAST PATH through the CPU converter. 10-bit and 12-bit
  content is converted correctly but costs more and is reduced to 8-bit output.

- MaxTrackParkingBytes IS NOT A BUFFER YOU NEED TO TUNE. Nothing is parked while
  a file interleaves its tracks normally. It only matters for a file whose tracks
  are badly out of step - a long stretch of picture with no sound in it, say -
  where it is what lets the demultiplexer keep reading instead of stopping. If a
  file ever hits the budget you get a Notice naming this option.

- A BIGGER VideoQueueCapacity buys smoother playback from a slow or distant
  source; a smaller one shortens the delay between a seek and a picture.


COMMON PITFALLS TO AVOID
========================
- FORGETTING TO REGISTER A DECODER FOR A CODED FORMAT. Uncompressed video is the
  only codec this package ships, and it needs nothing. An AV1 file opened with
  nothing registered throws with the exact words "video codec 'av01' has no
  registered decoder" and the name of the package to add. That is the message,
  not a bug.

- FORGETTING THE AUDIO ENGINE PACKAGE. No package in this repository brings one
  - not this one, not the Skia presenter. Add CodeBrix.Audio.MitLicenseForever
  on Windows, Linux and macOS, or CodeBrix.Audio.Android.ApacheLicenseForever
  on Android. Without it the picture plays and the sound does not: the session
  is silent or throws when it opens the audio device. A desktop application
  that relied on the Skia package to bring the desktop natives must now add
  them itself.

- EXPECTING A MASTER FILE'S SOUND TO PLAY ON ANY CodeBrix.Audio.Core. FLAC
  packets need a Core whose shared output serves "flac". Until then the session
  refuses the file with a message naming the update - or open it with
  PlayAudio = false, and the picture and its alpha play silently.

- DRAWING AN ALPHA FRAME AS IF IT WERE OPAQUE. A master file's frames are
  PREMULTIPLIED BGRA with real opacity. Blend them as premultiplied colour, over
  whatever is meant to show through; writing them over an uncleared buffer, or
  treating them as straight colour, darkens every soft edge.

- FORGETTING CodeBrixAudioOpus.Register() FOR OPUS. Vorbis is built into
  CodeBrix.Audio.Core and needs nothing; Opus is a separate package because its
  licence is different. Same shape of message.

- USING A FRAME AFTER DISPOSING IT. A frame is reference-counted, and at zero its
  buffer goes straight back to the pool for a decoder to overwrite. If you hand a
  frame to something that outlives your scope, give it Retain() and let it
  dispose that.

- KEEPING A MediaPacket's BYTES. MediaPacket.Data points into the reader's own
  buffer and is valid only until the next TryReadPacket call. Copy it if you want
  to keep it.

- EXPECTING TO SEEK A PROGRESSIVE DOWNLOAD. A server with no byte-range support
  gives you one forward-only read. Seek throws NotSupportedException saying so,
  and IMediaSource.CanSeek told you in advance.

- EXPECTING TO SEEK A FILE WITH NO INDEX. A Matroska file without Cues cannot be
  seeked either; IMediaContainerReader.CanSeek is the check.

- READING Position FROM SEVERAL PLACES AND EXPECTING THEM TO AGREE EXACTLY. When
  there is an audio track, Position is the audio clock - what a listener is
  actually hearing - and it advances in the mixer's own steps, not smoothly.

- SETTING YOUR OWN CLOCK AFTER A SEEK "BECAUSE Position LAGS". It does not. The
  moment Seek returns, Position reads exactly the moment asked for (Exact mode)
  or the key frame landed on (KeyFrameOnly mode), paused or playing, and it
  never reads lower than that until the next seek: the session holds it while
  the audio re-positions and hands back to the audio clock only once that clock
  has caught up. PositionChanged is raised whenever the position changes - while
  playing, and once after any seek, paused or not - so a scrubber bound to it
  ends up on the sought position without help.

- ASSUMING THE FIRST FRAME IS AT ZERO AFTER A SEEK IN KeyFrameOnly MODE. It lands
  on the key frame at or before the moment you asked for, which can be a second
  earlier. Use VideoSeekMode.Exact when the frame matters.

- CALLING Open TWICE WITHOUT Close. Open closes whatever was open first, which
  stops its threads; that is fine, but it is not instantaneous, so do not do it
  in a tight loop.

- TREATING A "notice" AS AN ERROR. Notices list things that were stepped over on
  purpose - a bitmap subtitle track, rotation metadata - and the file still
  plays. VideoPlaybackSession.Notices adds the session's own to the reader's.

- EXPECTING PlaybackEnded WHEN THE PICTURE STOPS. It fires at the LATER of the
  two ends. A clip whose sound runs a second past its last frame keeps that
  frame on screen and plays the sound out; a clip whose picture outlasts its
  sound carries on to the end of the picture. Both are ordinary shapes and both
  end exactly once.

- HDR CONTENT IS NOT TONE-MAPPED. A high-dynamic-range stream decodes correctly
  and is converted as if it were BT.709, which looks flat. VideoColorInfo.
  IsHighDynamicRange tells you when that is happening.


- PASSING A STRIDE IN SAMPLES TO THE PROCESSING PRIMITIVES. Every stride in
  CodeBrix.VideoPlayback.Processing is in BYTES - a 10-bit plane 1920 wide has
  a stride of at least 3840.

- BUILDING A PlaneScaler / FrameScaler PER FRAME. The instance IS the weight
  table; build it once per geometry and keep it.

- EXPECTING FrameRateResampler.Push TO ANSWER FOR THE FRAME JUST PUSHED. A
  frame's fate depends on the NEXT timestamp, so Push answers for the previous
  one and Complete() answers for the last.

- GRADING A FRAME WITH VideoMatrixCoefficients.Unspecified. The grader will not
  guess; resolve the frame's colour info first (VideoColorInfo.Resolve) and
  pass the matrix it names.

WHAT THIS PACKAGE DOES NOT DO
=============================
- IT DOES NOT DECODE CODED VIDEO. The decoder seam is the product. The only
  codec here is the uncompressed one - a diagnostics and test codec, built in so
  that everything else works with nothing installed. A decoder package supplies
  AV1 or anything else worth compressing.
- IT DOES NOT DRAW. There is no drawing surface, no bitmap type, no dependency on
  any drawing library. It hands you planes and, if you want them, BGRA pixels -
  and everything a presenter needs EXCEPT the canvas: the render-path enums, the
  letterbox arithmetic, the effect chain, the shader's source text. A presenter
  package supplies the canvas.
- No MP4 / ISOBMFF, no H.264, no HEVC, no AAC.
- No hardware or GPU decoding.
- No HDR tone-mapping.
- No playback rate other than 1.0.
- No streaming protocol beyond plain HTTP and HTTPS - no HLS, no DASH, no RTSP.
- No DRM of any kind.
- No caption RENDERING. It carries caption tracks, cues, settings and flags
  faithfully; drawing them is a presenter's job - and a short layer in
  CodeBrix.VideoPlayback.Skia.
- No rotation metadata for foreign files, no AV1 alpha, no nested or ordered
  chapters, no multiple chapter editions.
- No writing of WebM or Matroska beyond what MatroskaMuxer writes: AV1 video,
  Opus or Vorbis audio, WebVTT captions and one chapter edition, unlaced, in
  one Segment. No other codecs, no attachments, no tags, no live (unsized)
  output, no appending to an existing file.
- No encoding of any kind.


WORKING EXAMPLES ON GITHUB
==========================
https://github.com/ellisnet/CodeBrix.VideoPlayback

  tools/CodeBrix.VideoPlayback.Tools/
      cbvinfo, cbvdecode, cbvmux and lutbake - four headless verbs, and the
      clearest worked examples of reading a container, driving a decoder by
      hand, authoring a .cbv file, and baking a chain of .cube tables into the
      one file the authoring pipeline hands to FFmpeg.
  tests/CodeBrix.VideoPlayback.Tests/
      the whole surface exercised against a golden corpus, with no codec package
      installed - the built-in uncompressed decoder carries all of it.
  src/CodeBrix.VideoPlayback/Codecs/RawVideoDecoder.cs
      that decoder: the shortest complete example of what implementing
      IVideoDecoder and IVideoDecoderFactory takes.
  tests/assets/
      the corpus itself, with the script that regenerates it.
  CBV-FORMAT.txt
      the bespoke container's layout, byte by byte.


QUICK REFERENCE CARD
====================
I want to...                          Do this
------------------------------------  ------------------------------------------
play a file                           session.Open(path); session.Play();
play from a URL                       session.Open("https://...")
play a clip repeatedly                PreloadedClip.FromFile(...) once, then
                                      session.Open(clip) each time
loop it                               session.IsLooping = true
draw the picture                      session.Presenter.TryTakeLatest(out frame)
get BGRA pixels                       VideoFrameConverter.ToBgra32(frame, span, stride)
know when to repaint                  session.FrameReady
know where playback is                session.Position (the audio clock, when there is audio)
scrub                                 session.Seek(TimeSpan)
seek instantly, less precisely        options.SeekMode = VideoSeekMode.KeyFrameOnly
list the tracks                       session.Tracks
show captions                         session.SelectedCaptionTrack = ...; session.ActiveCues
list chapters                         session.Chapters; session.TitleFor(chapter, languages)
jump a chapter                        session.NextChapter() / SeekToChapter(i)
play uncompressed video               nothing - it is built in
play AV1                              VideoDecoders.Register(<decoder package factory>)
play Opus                             CodeBrixAudioOpus.Register()
ask whether a codec is playable       VideoDecoders.IsCodecSupported("av01")
  (without opening anything)          AudioDecoders.IsCodecSupported("opus")
avoid rate conversion                 SharedAudioOutput.Configure(48000) at start-up
inspect a file without playing        MediaContainers.Open(path)
judge a file against the profile      StreamableProfile.EvaluateFile(path)
mux a .cbv from encoder output        CbvAuthoring.Write(request)
mux a WebM (Mode1) file, no FFmpeg    MatroskaMuxer.Write(request)
  with the index at the end instead   request.CuesToFront = false
know whether a file has transparency  session.HasAlpha / reader.AlphaPlaneTrack
read a frame's opacity                frame.A (straight, full range) when frame.HasAlpha
get premultiplied BGRA with alpha     VideoFrameConverter.ToBgra32(frame, span, stride)
mux a master file with alpha + FLAC   request.AlphaIvfPath, request.PacketAudio
author a .cbv from a source video     add CodeBrix.VideoPlayback.Authoring
  (needs ffmpeg on the machine)       and call CbvAuthor.Write(request)
take a .cbv APART again               IvfWriter.CreateAv1(...) for the picture,
  (no re-encoding, no new package)    OggAudioWriter.CreateVorbis(...) for the sound
carry a source's end trim into        OggAudioWriter.Complete(finalGranulePosition)
  the Ogg you write
split a Vorbis codecPrivate           OggAudioStream.SplitXiphCodecPrivate(...)
checksum an Ogg page                  OggChecksum.Compute(page)  -- NOT EbmlCrc32
name the built-in raw decoder         VideoDecoders.BuiltInRawVideoFactory
play with a .cube look                add CodeBrix.VideoPlayback.Authoring, call
                                        CodeBrixVideoPlaybackAuthoring
                                          .RegisterColorGrading() once, then
                                        LutEffect.FromCubeFile(path, percent)
fold, write or make .cube files       CodeBrix.Imaging.ViewTransforms.Luts
                                        (the Authoring package brings it)
fold a chain of effects into one      EffectComposer.Compose(effects)
  table, with no presenter
resize a frame without FFmpeg         new FrameScaler(layout, sw, sh, dw, dh,
                                        PlaneScaler.ChooseDefault(...)).Scale(src, dst)
resize one plane                      PlaneScaler.Scale(src, sw, sh, sstride, dst,
                                        dw, dh, dstride, bytes, channels, filter, max)
turn a picture upright                FrameRotator.Rotate(src, dst,
                                        PlaneRotator.FromDisplayMatrixRotation(deg))
change the frame rate (drop/dup)      new FrameRateResampler(num, den); Push(...)
                                        per frame, Complete(...) at the end
apply a Lut3D table to a YUV frame    new PlanarLutGrader(lut).Apply(src, dst,
                                        matrix, range)
work out where a picture goes         VideoStretchMath.ComputeDestination(...)
find out why it failed                catch VideoPlaybackException, or session.MediaFailed

Signatures worth memorising:

    void  VideoPlaybackSession.Open(string pathOrUrl)
    void  VideoPlaybackSession.Seek(TimeSpan position)
    bool  VideoFramePresenter.TryTakeLatest(out VideoFrame frame)
    VideoFrame VideoFrame.Retain()
    void  VideoFrameConverter.ToBgra32(VideoFrame frame, Span<byte> destination, int stride)
    void  ColorGrading.Register(IColorGradingProvider provider)
    LutEffect LutEffect.FromCubeFile(string path, double applyAtPercent)
    void  VideoDecoders.Register(IVideoDecoderFactory factory)
    bool  AudioDecoders.IsCodecSupported(string codecId)
    CbvAuthoringResult CbvAuthoring.Write(CbvAuthoringRequest request)
    MatroskaAuthoringResult MatroskaMuxer.Write(MatroskaAuthoringRequest request)
    bool  IMediaContainerReader.TryReadPacket(out MediaPacket packet)
    bool  IMediaContainerReader.IsTrackExhausted(int trackId)
    void  FrameScaler.Scale(in ReadOnlyPlanarFrame source, in PlanarFrame destination)
    void  FrameRotator.Rotate(in ReadOnlyPlanarFrame source, in PlanarFrame destination,
                              RotationAngle angle, bool flipHorizontal = false,
                              bool flipVertical = false)
    FrameRateDecision FrameRateResampler.Push(long timestamp, long timeBaseNumerator,
                                              long timeBaseDenominator)
    void  PlanarLutGrader.Apply(in ReadOnlyPlanarFrame source, in PlanarFrame destination,
                                VideoMatrixCoefficients matrix, VideoColorRange range)

Nine rules:

  1. Register the decoder packages your CODED files need - uncompressed video and
     Vorbis audio are built in; failures name what is missing.
  2. Call SharedAudioOutput.Configure(48000) before the first sound.
  3. Take the frame on the drawing thread; the event only says "repaint".
  4. Dispose every frame exactly once; Retain() to share one.
  5. Copy a MediaPacket's bytes if you keep them past the next read.
  6. Check CanSeek before offering a scrubber.
  7. Watch the pool's Allocations and the presenter's Late count, not the frame rate.
  8. A "notice" is information, not a failure.
  9. To ASK whether a codec can be played, use IsCodecSupported - never build a
     decoder to find out, because building an audio one opens the device.
================================================================================
