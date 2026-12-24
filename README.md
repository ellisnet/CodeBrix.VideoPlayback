# CodeBrix.VideoPlayback

Royalty-free video playback for .NET, with no native binaries, no drawing dependency and exactly one NuGet
dependency. It reads **WebM and Matroska** files carrying AV1 video with Opus or Vorbis audio and any number of
text caption tracks, and reads and writes **`.cbv`** - a bespoke container laid out so that the whole index and
every caption cue sit in front of the media data, which is what makes a shipped-with-the-app clip start
instantly and a seek cost one read. CodeBrix.VideoPlayback is provided as a set of .NET 10 libraries and their
associated NuGet packages: `CodeBrix.VideoPlayback.MitLicenseForever` (playback),
`CodeBrix.VideoPlayback.Skia.MitLicenseForever` (a presenter that draws the frames with SkiaSharp),
`CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever` (the same presenter for CodeBrix.GraphicsCore, with no
SkiaSharp anywhere) and
`CodeBrix.VideoPlayback.Authoring.MitLicenseForever` (a library that writes the files the
first one reads).

CodeBrix.VideoPlayback supports applications and assemblies that target Microsoft .NET version 10.0 and later.
Microsoft .NET version 10.0 is a Long-Term Supported (LTS) version of .NET, and was released on Nov 11, 2025; and will be actively supported by Microsoft until Nov 14, 2028.
Please update your C#/.NET code and projects to the latest LTS version of Microsoft .NET.

## Installation

```
dotnet add package CodeBrix.VideoPlayback.MitLicenseForever
dotnet add package CodeBrix.VideoPlayback.Skia.MitLicenseForever
dotnet add package CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever
dotnet add package CodeBrix.VideoPlayback.Authoring.MitLicenseForever
```

**Which one do I reference?** An application that PLAYS video takes `CodeBrix.VideoPlayback.MitLicenseForever`,
and adds a presenter package when it would rather have frames drawn for it than draw them itself:
`CodeBrix.VideoPlayback.Skia.MitLicenseForever` when it draws with SkiaSharp, or
`CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever` when it draws with CodeBrix.GraphicsCore. The two have
the same members and one application can use both. Code that WRITES video takes
`CodeBrix.VideoPlayback.Authoring.MitLicenseForever`: its file-fed entry points drive the FFmpeg installed on
the machine, and its live writer records frames and sound an application hands it with nothing installed and
nothing registered. The four are published together at one version.

Note that the NuGet package IDs and the namespaces are different - there is no package named plain
`CodeBrix.VideoPlayback`:

* NuGet package ID `CodeBrix.VideoPlayback.MitLicenseForever` - assembly and primary namespace
  `CodeBrix.VideoPlayback` - i.e. `using CodeBrix.VideoPlayback;`
* NuGet package ID `CodeBrix.VideoPlayback.Skia.MitLicenseForever` - assembly and primary namespace
  `CodeBrix.VideoPlayback.Skia`
* NuGet package ID `CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever` - assembly and primary namespace
  `CodeBrix.VideoPlayback.GraphicsCore`
* NuGet package ID `CodeBrix.VideoPlayback.Authoring.MitLicenseForever` - assembly and primary namespace
  `CodeBrix.VideoPlayback.Authoring`

XML documentation (IntelliSense) ships alongside every assembly.

Each package pulls in what it needs automatically; no version pinning is needed in the consuming project:

* `CodeBrix.VideoPlayback.MitLicenseForever` pulls in `CodeBrix.Audio.Core.MitLicenseForever`, the managed
  audio library with Vorbis built in. That is the whole list - no native binary, no drawing dependency. To hear
  the sound, an application adds the audio package that carries the native engine for its platform -
  `CodeBrix.Audio.MitLicenseForever` on Windows, Linux and macOS, `CodeBrix.Audio.Android.ApacheLicenseForever`
  on Android. No package in this repository chooses it for you.
* `CodeBrix.VideoPlayback.Skia.MitLicenseForever` pulls in the playback package and `SkiaSharp`. It
  deliberately does NOT bring a SkiaSharp native-asset package: a consuming application adds the
  `SkiaSharp.NativeAssets` package for each platform it ships on, and so chooses its own native binary. It
  does not bring an audio engine either - the application adds the audio package for its platform, exactly
  as with the playback package alone.
* `CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever` pulls in the playback package and
  `CodeBrix.GraphicsCore.ApacheLicenseForever`, and never SkiaSharp. The application adds the
  CodeBrix.GraphicsCore platform package for each platform it ships on, such as
  `CodeBrix.GraphicsCore.LinuxX64.ApacheLicenseForever`, and the audio package, as above.
* `CodeBrix.VideoPlayback.Authoring.MitLicenseForever` pulls in the playback package,
  `CodeBrix.VideoProcessing.Core.MitLicenseForever` - the engine-neutral contract it works through - and the
  AV1, FLAC, Vorbis and Opus encoder packages its in-process passes write with. It does not bring a
  video-processing engine: the application adds `CodeBrix.VideoProcessing.MitLicenseForever` on the desktop
  (the engine that locates and launches the FFmpeg installed on the machine) or
  `CodeBrix.VideoProcessing.Android.MitLicenseForever` on Android, and registers it once at start-up -
  `CodeBrixVideoProcessing.Register()` or `CodeBrixVideoProcessingAndroid.Register()`. Without a registered
  engine, authoring from a file refuses; the live writer needs no engine at all.

Add, as your application needs them:

* `CodeBrix.VideoPlayback.Dav1d.BsdLicenseForever` - to play AV1 video. It binds the dav1d AV1 decoder and
  carries native binaries, which is why it is a separate package.
* `CodeBrix.Audio.Opus.BsdLicenseForever` - to play Opus audio.

## CodeBrix.VideoPlayback supports:

* A playback session with a transport, a clock, A/V sync, seeking, looping, captions and chapters
* Reading WebM and Matroska files carrying AV1 video with Opus or Vorbis audio, plus any number of text
  caption tracks
* Writing WebM and Matroska files in managed code - AV1 video, Opus or Vorbis audio, WebVTT captions and
  chapters, with the index in front of the media - so a CodeBrix Video Mode1 file can be authored where
  FFmpeg does not exist
* Reading and writing `.cbv`, the bespoke container, with its index and every caption cue in front of the
  media data
* Reading and writing `.cbvmaster`, the bespoke container's master form: an optional alpha-plane track beside
  the picture, for video with real transparency, lossless FLAC sound, and a flag marking a file silent by
  intent
* Playing transparent video: the alpha plane is decoded beside the picture, kept frame for frame in step with
  it, and handed on as premultiplied colour with real opacity
* Playing from files, streams, memory, memory-mapped files and HTTP
* A frame-buffer pool whose layout lets a decoder write straight into the memory a presenter uploads from -
  no copy in between, and nothing allocated per frame once playback is warm
* A frame presenter: a one-slot mailbox that always holds the newest frame, so the drawing side never waits
  and never shows a stale picture
* A managed SIMD converter from planar YUV to BGRA, for when there is no graphics device to do it
* Managed frame processing for engines without FFmpeg: a bilinear and Lanczos scaler, quarter-turn
  rotation and flips, drop/duplicate frame-rate conversion, and 3D LUT grading of YUV frames at 8, 10
  and 12 bits - all working on plain planes, all measured against FFmpeg
* Colour lookup tables applied during playback, with layered chains composed into one resultant table; the
  Authoring package adds reading `.cube` files
* Container readers for EBML, Matroska/WebM and `.cbv`, and writers for Matroska/WebM, `.cbv`, IVF and Ogg
* A codec-neutral decoder seam that decoder packages register themselves into
* A streamable-profile checker that says whether a file really is laid out the way a `.cbv` promises

## CodeBrix.VideoPlayback.Skia supports:

* One class, `SkiaVideoPresenter`, that composes the newest frame on an off-screen surface and blits the
  result into whatever canvas your application owns
* A graphics-device path: one SkSL shader doing the colour conversion and a whole chain of colour effects in
  a single pass
* A processor path through the core's converter, and a choice of which you get - `GpuAuto`,
  `GpuNoFallback` or `Cpu`
* Letterboxing: `Uniform`, `UniformToFill`, `Fill` or `None`
* Drawing over the video - a `Composing` event that hands you the canvas, and `IVideoLayer` overlay layers
* Colour effects, including lookup-table chains, and the resultant table they compose to
* Capturing the composed frame as an `SKImage`
* Transparent video on both paths: premultiplied colour with real opacity, drawn over whatever is behind it
* 10- and 12-bit video at full precision on the graphics device, with no conversion on the processor
* Composition statistics and frame counters
* Plain SkiaSharp only: no view package, no native asset, no windowing toolkit

## CodeBrix.VideoPlayback.GraphicsCore supports:

* Everything in the list above, through one class with the same members, `GraphicsCoreVideoPresenter`, drawing
  into `CodeBrix.GraphicsCore.Skia` canvases
* A graphics-device path on Skia's Graphite renderer and WebGPU: the presenter needs only the application's
  `SKGraphiteContext`
* A choice of where frames are composed: by default inside your paint, on a recorder your application lends,
  or on a thread of the presenter's own, which leaves the user-interface thread with drawing one finished
  picture (`ComposeOffThread`)
* Windows, macOS and Linux, with no SkiaSharp dependency

## CodeBrix.VideoPlayback.Authoring supports:

* One call that turns a source video, plus its caption files and a chapter file, into a `.cbv` - in either
  flavour: one FFmpeg pass for the WebM-profile one, two passes and this repository's own muxer for the
  bespoke one
* Frame sizes by source, exact size, long side or short side, with rate control and encoder settings
* A master flavour, `.cbvmaster`, encoded in process from frames the registered video-processing engine
  decodes - on any engine, with no FFmpeg encoder involved: the source's alpha channel as a second,
  monochrome AV1 track whose key frames are forced onto the picture's, fully transparent pixels filled with
  the colour of the nearest visible one, and lossless FLAC sound - or, with `Audio.Silent`, no sound at all
  and the file flagged silent
* Ten-bit masters: `Video.BitDepth = 10` encodes the picture and its alpha plane at 10 bits on any engine that
  delivers 10-bit frames, and they play back at 10 bits
* The bespoke flavour encoded in process too, on request or when FFmpeg is not available: AV1 and Vorbis
  from the in-process encoders, with the same captions, chapters and container
* The WebM-profile flavour - CodeBrix Video Mode1 - encoded and muxed in process too, on request or when
  FFmpeg is not available: AV1 and Opus from the in-process encoders and the file written by this
  repository's own WebM muxer, with WebVTT captions, chapters in every title language, the index in front
  and the streamable-profile check, so a Mode1 file can be authored where FFmpeg does not exist
* Scaling, frame-rate conversion, colour grading and rotation for in-process runs: an FFmpeg prepare pass on
  the desktop, and the same steps in managed code on an engine without FFmpeg
* Device-class presets, applied to a request in one call
* A colour grade baked from a chain of `.cube` tables with the same arithmetic playback previews them with
* A dry run that renders every command line - and every in-process pass's settings - without running
  anything
* A streamable-profile report over the finished file
* Exporting any CodeBrix video - `.cbv`, `.cbvmaster` or a WebM-profile file - to a standard MP4 (H.264, or
  HEVC where the engine has it, with AAC sound), compositing a transparent master over a colour, an image or
  another video - with no audio device needed
* A live writer: frames and sound pushed in as they arrive - from a webcam and its microphone, say - written
  straight to a file in any of the three flavours, with no engine registered and no FFmpeg: AV1 in the
  encoder's real-time usage by default, a report of whether encoding keeps up with real time (and a callback
  when it falls behind or catches up), never a dropped frame, and intermediates that a crashed recording is
  recovered from
* Refusing, before any process starts, what would not play or would not encode: Opus in a bespoke file,
  anything but FLAC in a master file, SubRip in a WebM-profile file, Vorbis or surround Opus in a WebM file
  encoded in process, a Vorbis bit rate outside the encoder's band, a malformed language tag

## Decoders

One video decoder ships in the box: the uncompressed one, for Matroska's `V_UNCOMPRESSED` tracks and the
`.cbv` files built from them. It is registered for you, so that container, session, clock, seek, pool and
presenter all work with no codec package installed at all - it is a diagnostics and test codec, not a
distribution format.

A decoder for a CODED format arrives as a separate package and registers itself; audio plays through
[CodeBrix.Audio](https://github.com/ellisnet/CodeBrix.Audio), which has Vorbis built in. A file whose codec has
no decoder fails with a message naming the package to add.

## The two `.cbv` flavours

A WebM-profile file is an ordinary WebM document - or a Matroska one, if you ask for that - with its cues
moved to the front, so anything that reads WebM can read it too, and Opus is its default sound.

A bespoke `.cbv` is this repository's own container, and it exists so that a file plays with the playback
package and a video decoder and NOTHING else - so its sound is Vorbis, which the one audio dependency has
built in. A bespoke file never carries Opus, and a request that asks for one is refused rather than written.

## Sample Code

### Play a file

```csharp
using CodeBrix.VideoPlayback;
using CodeBrix.VideoPlayback.Frames;

VideoPlaybackSession session = new VideoPlaybackSession();
session.FrameReady += (s, e) => myView.Invalidate();
session.Open("clip.cbv");
session.Play();

// ...on the thread that draws:
if (session.Presenter.TryTakeLatest(out VideoFrame frame))
{
    using (frame)
    {
        // frame.Y / frame.U / frame.V are the planes, with their colour metadata.
    }
}
```

### Have the frames drawn for you

```csharp
using CodeBrix.VideoPlayback;
using CodeBrix.VideoPlayback.Rendering;
using CodeBrix.VideoPlayback.Skia;
using SkiaSharp;

VideoPlaybackSession session = new VideoPlaybackSession();
SkiaVideoPresenter presenter = new SkiaVideoPresenter();

presenter.Attach(session.Presenter);
presenter.Invalidated += (s, e) => myView.Invalidate();   // mark dirty; do NOT draw here

session.Open("clip.cbv");
session.Play();

// ...in whatever your host framework calls to paint:
void Paint(SKCanvas canvas, SKRect bounds)
{
    canvas.Clear(SKColors.Black);
    presenter.Draw(canvas, bounds, VideoStretch.Uniform);
}
```

The same with CodeBrix.GraphicsCore, where `SKCanvas` is `CodeBrix.GraphicsCore.Skia.SKCanvas` - only the
class and the kind of graphics context change:

```csharp
using CodeBrix.VideoPlayback.GraphicsCore;

GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter(graphiteContext);
```

### Author a `.cbv`

```csharp
using CodeBrix.VideoPlayback.Authoring;
using CodeBrix.VideoPlayback.Authoring.Presets;

VideoAuthoringRequest request = new VideoAuthoringRequest
{
    Flavour = VideoAuthoringFlavour.Bespoke,
    SourcePath = "master.mov",
    OutputPath = "intro.cbv",
};

DeviceClassPresets.Pi1080p.ApplyTo(request);

VideoAuthoringResult result = CbvAuthor.Write(request);
Console.WriteLine(result);          // path, size, flavour, profile verdict
```

The same request renders its command lines without running anything, which is what a build script records:

```csharp
using CodeBrix.VideoPlayback.Authoring.Commands;

foreach (AuthoringCommand command in CbvAuthor.RenderCommands(request))
{
    Console.WriteLine(command);
}
```

### Record live frames to a file

```csharp
using CodeBrix.VideoPlayback.Authoring;
using CodeBrix.VideoPlayback.Authoring.Live;
using CodeBrix.VideoProcessing.Core.Media;

LiveAuthoringRequest live = new LiveAuthoringRequest
{
    Flavour = VideoAuthoringFlavour.WebMProfile,   // AV1 + Opus; Bespoke and Master work the same way
    OutputPath = "recording.webm",
    Width = 1280,
    Height = 720,
    FrameRate = new FrameRate(30, 1),
};
live.Audio.Channels = 1;
live.RealTimeStatusChanged = status => Console.WriteLine(status);

using LiveAuthoringWriter writer = new LiveAuthoringWriter(live);
writer.WriteFrame(frame);       // each I420 frame, as it arrives
writer.WriteAudio(samples);     // interleaved float samples, as they arrive
LiveAuthoringResult recorded = writer.Finish();

// After a crash, the recording's intermediates are still there:
foreach (string unfinished in LiveAuthoringWriter.FindUnfinishedRecordings("."))
{
    LiveAuthoringWriter.Recover(unfinished);
}
```

### Export to MP4

```csharp
using CodeBrix.VideoPlayback.Authoring.Export;

VideoExportResult exported = VideoExporter.Run(new VideoExportRequest
{
    SourcePath = "intro.cbvmaster",
    OutputPath = "intro.mp4",
    Backdrop = ExportBackdrop.FromImage("stage.png"),
});
```

### Look inside a file

```
dotnet run --project tools/CodeBrix.VideoPlayback.Tools -- cbvinfo clip.webm
dotnet run --project tools/CodeBrix.VideoPlayback.Tools -- cbvdecode --headless clip.cbv
```

`cbvinfo` prints the tracks, the index, the captions and the chapters, and checks the file against the
streamable profile rules. `cbvdecode` decodes every frame to a hash and a timing summary with no display and
no sound device - which is how a build is verified on a small board or a build agent.

## Documentation

Every one of these NuGet packages includes `AGENT-README.txt`, a complete API reference and usage guide
written for AI coding agents - point your agent at the file inside the package it is writing code against:

* `CodeBrix.VideoPlayback.MitLicenseForever` - the playback library's guide: the session, the pool, the
  presenter mailbox, the converter, the containers, ten worked examples, performance notes and the pitfalls.
* `CodeBrix.VideoPlayback.Skia.MitLicenseForever` - the presenter's guide: the two render paths, the
  composition surface, the effect chain, and ten more worked examples.
* `CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever` - the same guide for the CodeBrix.GraphicsCore
  presenter: supplying a Graphite context, the draw loop, and what differs from the SkiaSharp one.
* `CodeBrix.VideoPlayback.Authoring.MitLicenseForever` - the authoring library's guide: the two flavours,
  every encoder setting, the device-class table, the colour-grade hook, the two things a WebM-profile
  file cannot carry, and the live writer - its real-time report and its crash recovery.

Sound is played by the sibling `CodeBrix.Audio.Core.MitLicenseForever` / `CodeBrix.Audio.MitLicenseForever` packages; read their shared `AGENT-README.txt`
for the audio side.

In the repository there is also
[CBV-FORMAT.txt](https://github.com/ellisnet/CodeBrix.VideoPlayback/blob/main/CBV-FORMAT.txt), the bespoke
container byte by byte;
[EXTRAS-README.txt](https://github.com/ellisnet/CodeBrix.VideoPlayback/blob/main/EXTRAS-README.txt), the
headless tools, the samples and the test corpora;
[MAINTAINER-README.txt](https://github.com/ellisnet/CodeBrix.VideoPlayback/blob/main/MAINTAINER-README.txt),
the design notes and how to build, test and package it; and
[README-INDEX.txt](https://github.com/ellisnet/CodeBrix.VideoPlayback/blob/main/README-INDEX.txt), the map of
all of them.

Additional sample code and usage examples are available in the `CodeBrix.VideoPlayback.Tests` project:
https://github.com/ellisnet/CodeBrix.VideoPlayback/tree/main/tests/CodeBrix.VideoPlayback.Tests

The presenters and the authoring library have suites of their own beside it, `CodeBrix.VideoPlayback.Skia.Tests`,
`CodeBrix.VideoPlayback.GraphicsCore.Tests` and `CodeBrix.VideoPlayback.Authoring.Tests`.

One video player built twice, once on each presenter, so that the two can be run side by side and compared, is in
[samples/SimpleCbxVideoPlayer](https://github.com/ellisnet/CodeBrix.VideoPlayback/tree/main/samples/SimpleCbxVideoPlayer).

An Android device proof that authors all three modes, exports them to MP4 and plays them back on a phone, with no ffmpeg, is in
[samples/VideoAuthoringAndroidProof](https://github.com/ellisnet/CodeBrix.VideoPlayback/tree/main/samples/VideoAuthoringAndroidProof).

## License

CodeBrix.VideoPlayback is licensed under the MIT License, all of its packages - see the
[LICENSE](https://github.com/ellisnet/CodeBrix.VideoPlayback/blob/main/LICENSE) file.

For licensing and provenance information about the open source code included in
this package, see [THIRD-PARTY-NOTICES.txt](https://github.com/ellisnet/CodeBrix.VideoPlayback/blob/main/THIRD-PARTY-NOTICES.txt).
