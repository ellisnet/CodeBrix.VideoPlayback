================================================================================
MAINTAINER-README: CodeBrix.VideoPlayback
Notes for people and agents MAINTAINING this repository - not for package
consumers
================================================================================

If you are CONSUMING the NuGet package, read AGENT-README.txt instead. Nothing
in this file is needed to use the package.


PURPOSE AND SCOPE
=================
This repository produces these NuGet packages:

  CodeBrix.VideoPlayback.MitLicenseForever
      License:       MIT
      Consumer doc:  AGENT-README.txt (repo root)
      Dependency:    CodeBrix.Audio.Core.MitLicenseForever, and nothing else

  CodeBrix.VideoPlayback.Skia.MitLicenseForever
      License:       MIT
      Consumer doc:  src/CodeBrix.VideoPlayback.Skia/AGENT-README.txt
      Dependencies:  CodeBrix.VideoPlayback.MitLicenseForever (same version),
                     CodeBrix.Audio.Core.MitLicenseForever (the core's pin) and
                     plain SkiaSharp, and nothing else

  CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever
      License:       MIT
      Consumer doc:  src/CodeBrix.VideoPlayback.GraphicsCore/AGENT-README.txt
      Dependencies:  CodeBrix.VideoPlayback.MitLicenseForever (same version),
                     CodeBrix.Audio.Core.MitLicenseForever (the core's pin) and
                     CodeBrix.GraphicsCore.ApacheLicenseForever, and nothing
                     else - SkiaSharp least of all

  CodeBrix.VideoPlayback.Authoring.MitLicenseForever
      License:       MIT
      Consumer doc:  src/CodeBrix.VideoPlayback.Authoring/AGENT-README.txt
      Dependencies:  CodeBrix.VideoPlayback.MitLicenseForever (same version),
                     CodeBrix.VideoProcessing.Core and CodeBrix.VideoProcessing
                     (the engine contract and the ffmpeg engine), the encoder
                     packages CodeBrix.VideoEncoding.Av1, CodeBrix.Audio.FlacWriter,
                     CodeBrix.Audio.Vorbis and CodeBrix.Audio.Opus, and
                     CodeBrix.Imaging (backdrop images for export) - and nothing else

The first is the Skia-free core of a video-playback family: containers, a
playback session, a frame-buffer pool, a frame presenter, a CPU colour converter
and an authoring muxer. It contains no CODED video decoder and no drawing
surface, on purpose - only the uncompressed decoder, which is built in so that
everything else works with no codec package installed.

The second draws what the first decodes, and is THE ONE SANCTIONED EXCEPTION to
the family's "no Skia outside the platform library" rule. It is a separate
package precisely so that the rule holds everywhere else: an application that
draws frames itself, or on a platform Skia does not reach, takes the core alone.

The third is the second's TWIN on another drawing library: CodeBrix.GraphicsCore,
which is Skia's Graphite renderer on WebGPU and has no connection to SkiaSharp.
Same members, same behaviour, a class name and a context type apart. See THE
GRAPHICSCORE PRESENTER below.

The fourth WRITES what the first reads. It drives the ffmpeg installed on the
authoring machine - composing the command lines itself (Internal/FFmpegVocabulary.cs)
and running them through the REGISTERED engine's external-tools facet in
CodeBrix.VideoProcessing.Core, the only video-processing package it references -
and produces ".cbv" files in
both flavours - the WebM-profile one in a single ffmpeg pass, the bespoke one in
two passes plus the core's own muxer. The master flavour (".cbvmaster"), and the
bespoke and WebM-profile flavours when they are asked for (or have to fall back
to) the in-process encoder, instead decode through the registered
CodeBrix.VideoProcessing.Core engine and encode IN PROCESS with the AV1, FLAC,
Vorbis and Opus encoder packages - the WebM-profile file then written by the
core's managed WebM muxer. Nothing an application needs to PLAY video depends
on it; whether an application ships it is the application developer's call. It is published here rather than in the video-processing
repository because the muxer and the container knowledge live here (plan decision
21: no .cbv creation code in CodeBrix.VideoProcessing).

THE MP4 EXPORT (Authoring, namespace ...Authoring.Export). VideoExporter reads a
.cbv / .cbvmaster / Mode1 WebM with the core's container readers and decodes it
with what the application REGISTERED - VideoDecoders for the picture and alpha
plane, the same call VideoPlaybackSession makes, its "no decoder" wording
included - so Authoring still references no decoder package.
  Audio decoding is DEVICE-FREE (Export/ExportDecoding.cs). The obvious call,
  SharedAudioOutput.CreatePacketDecoder, STARTS THE SHARED OUTPUT AND OPENS THE
  AUDIO DEVICE by CodeBrix.Audio.Core's design (its registry lives on the running
  engine) - and an export must run where there is no sound device at all: a
  headless build agent, a background service, a board with no audio. So the
  export mirrors the engine's own lookup instead: candidates = the built-in
  public VorbisPacketCodecFactory and FlacPacketCodecFactory (CodeBrix.Audio.Codecs,
  made directly) + SharedAudioOutput.RegisteredPacketCodecFactories (reading it
  starts nothing; CodeBrixAudioOpus.Register() puts the Opus factory there);
  filtered by SupportedCodecIds case-insensitively, ordered by Priority
  descending (stable, so equals keep that order), the first non-null
  CreateDecoder wins; none -> VideoAuthoringException naming the Register() call.
  ExportAudioLookupTests covers the rule with fake factories;
  ExportWithoutAudioDeviceTests (a non-parallel collection, because it calls
  SharedAudioOutput.Shutdown() first - MasterAuthoringTests plays a session with
  sound) exports a Vorbis and a FLAC source and asserts IsRunning stays false.
  A backdrop video's sound goes through the engine (engine.OpenAudio) - no device
  either.
  The test project registers Dav1d process-wide but NOT Opus, because
  AuthoringPlaybackTests assert the Opus package is not registered in that
  process. The Opus export test therefore offers OpusPacketCodecFactory to the
  SAME lookup for its own flow only, through an internal AsyncLocal seam
  (ExportDecoding.FlowPacketCodecFactories, appended after the registered
  factories); the shared registry cannot unregister, so a process-wide
  registration would leak into every other test.
  The MP4 is written by InProcessAuthoring.ResolveEngine()'s engine through the
  Core writer contract (IStandardVideoWriter; the writer stamps frame N at
  FrameRate.TimestampOf(N), so timing is fitted first with FrameRateResampler -
  drop/duplicate).
  Composite: picture -> opaque BGRA through VideoFrameConverter.ToBgra32 (the
  frame's matrix/range, deep samples dithered), then straight-alpha "over" the
  backdrop (premultiplied pictures add to the uncovered share), handed to the
  writer as RGBA (engine RgbaInput). A backdrop's own transparency is flattened
  over 50% grey first (ExportPixels.FlattenOverGrey) - an MP4 has no alpha.
  Opaque I420 sources skip all that: copied (10/12-bit rounded to 8, with a
  note) and written as I420 tagged with the frame's resolved matrix and range.
  Length rule (Jeremy's): output = max(ours, backdrop video); backdrop alone after
  ours ends; ours over 50% GREY (not the colour setting) after the backdrop ends.
  Audio rule: ours unless the master is Silent or has no audio track (ruling
  28a), then the backdrop VIDEO's sound via engine.OpenAudio; silence after the
  chosen sound; sound longer than the picture is cut at the picture's end (with
  a note); no audio track when there is none. Ours is held back by one packet's
  worth so a Matroska end trim (known only on the last block) can be applied.
  Dependency: CodeBrix.Imaging.ApacheLicenseForever (our own package, ruling 25)
  decodes an image backdrop to RGBA; ExportBackdrop.FromImageRgba lets a caller
  with its own decoder skip it. No THIRD-PARTY-NOTICES entry: it is a CodeBrix
  package and carries its own notices.

All package projects carry the SAME date-stamped version block, so one pack run
stamps them with one version and the dependency the presenters and the authoring
library each declare on the core is that same number. THEY ARE PUBLISHED
TOGETHER, as one event, at one version - core, .Skia, .GraphicsCore and
.Authoring.

Planned siblings, elsewhere:

  an AV1 decoder package                          a separate repository, with a
      different licence and native binaries. It implements this library's
      IVideoDecoderFactory / IVideoDecoder and registers itself.
  a platform video-player element                 a separate repository, built on
      the Skia presenter.


HARD RULES FOR THIS REPOSITORY
==============================
1. THE CORE REFERENCES CodeBrix.Audio.Core.MitLicenseForever AND NOTHING ELSE.
   Not the desktop CodeBrix.Audio.MitLicenseForever package - that one carries
   the native audio engine, and ONLY the application takes it (on Android the
   application takes CodeBrix.Audio.Android instead) - not the core, not the
   presenter - not the Opus package, not a codec package, not SkiaSharp, not any
   drawing library.
   The test project may reference the Opus package - and does, to prove the Opus
   path works once an application registers it - but the library must not.
1a. THE SKIA PRESENTER REFERENCES THE CORE, CodeBrix.Audio.Core (AT THE CORE'S PIN)
   AND PLAIN SkiaSharp, AND NOTHING ELSE. It has no source that touches audio;
   the Audio.Core reference only keeps the pin explicit. Never the desktop
   CodeBrix.Audio package: that would hand the desktop natives to an Android
   application.
   Never SkiaSharp.Views.*, never a windowing toolkit, and NEVER a
   SkiaSharp.NativeAssets.* package: the application picks the native asset that
   suits the platforms it ships on, and a library that picks one for it breaks
   every other platform. The Skia test project and the sample DO reference
   SkiaSharp.NativeAssets.Linux, because they are things that run here.
1e. THE GRAPHICSCORE PRESENTER REFERENCES THE CORE, CodeBrix.Audio.Core (AT THE
   CORE'S PIN) AND CodeBrix.GraphicsCore, AND NOTHING ELSE. Never SkiaSharp,
   never the .Skia project, and never a CodeBrix.GraphicsCore PLATFORM package
   (the ones with the natives): the application picks those. Its test project
   takes the Linux x64 one, because it runs here. The check is one grep and it
   must come back empty:
       grep -rln 'SkiaSharp' src/CodeBrix.VideoPlayback.GraphicsCore \
           tests/CodeBrix.VideoPlayback.GraphicsCore.Tests \
           --include=*.cs --include=*.csproj | grep -v GraphicsCore.csproj
   (The .csproj names it twice, in its description and in the comment that says
   never to add it.)
1d. AND ONLY WHAT NEEDS SkiaSharp LIVES IN THE PRESENTER PACKAGE. A type that
   compiles without naming a Skia type belongs in the core, whatever it is for -
   see THE CORE / .Skia RE-SPLIT. The check is one grep and it must come back
   empty:
       grep -rn 'SkiaSharp\|\bSK[A-Z]' src/CodeBrix.VideoPlayback \
           --include=*.cs --include=*.csproj
1b. THE AUTHORING LIBRARY REFERENCES THE CORE, CodeBrix.VideoProcessing.Core
   (NOT the ffmpeg package CodeBrix.VideoProcessing - see THE EXTERNAL-TOOLS
   FACET, AND THE ONE FILE THAT SPEAKS FFMPEG), CodeBrix.Imaging (the MP4
   export's image backdrop) and four ENCODER packages -
   CodeBrix.VideoEncoding.Av1, CodeBrix.Audio.FlacWriter,
   CodeBrix.Audio.Vorbis and CodeBrix.Audio.Opus (for its ENCODER only: the
   in-process WebM-profile flavour's sound; nothing in the library ever calls
   CodeBrixAudioOpus.Register() or decodes with it) - AND NOTHING ELSE. Never
   SkiaSharp, never a decoder package, never the presenter, never an
   Android-only package (the application registers the Android engine; the
   library only consumes the contract): it writes files, it does not play them
   or draw them. Its TEST project references the Dav1d decoder and the Opus
   package, because proving that an authored file is a video means playing it -
   but the library itself never does.
1c. THE PLAYBACK PACKAGES NEVER DEPEND ON THE AUTHORING LIBRARY. Nothing in
   src/ except the authoring project references it, so an application that only
   plays video never carries it. Whether an application ships the authoring
   library is the application developer's call: its file-fed entry points
   launch the ffmpeg installed on the machine; its live writer launches nothing.
2. NO CODED CODEC. There is no coded-video decoding in src/, and no native
   binary. The one decoder that ships is the uncompressed one -
   Codecs/RawVideoDecoder.cs and Codecs/RawVideoDecoderFactory.cs, beside the
   FORMAT (RawVideoFormat) it reads - and it is seeded into VideoDecoders so an
   application needs no registration call for it. It is managed, tiny and
   licence-free; anything that decompresses arrives in its own package.
3. NRT IS OFF. No `?` on a reference type anywhere, and no `!` operator. Nullable
   value types are fine.
4. XML DOC COMMENTS ON EVERY PUBLIC MEMBER. CS1591 is fixed at source, never
   suppressed, and no <NoWarn> is ever added. Release must build with zero
   warnings.
5. CLEAN-ROOM CONTAINERS. The EBML, Matroska, Ogg, IVF and AV1 readers are
   written from published specifications only. No code from any other
   implementation has been read or copied. See THIRD-PARTY-NOTICES.txt, which
   says so and must stay true.
6. NOTHING PER FRAME IN THE STEADY STATE. The demultiplexer, the packet queues,
   the frame pool, the presenter and the converter all allocate nothing once
   playback is warm, and there are tests that fail if that stops being true.


BUILDING
========
    dotnet build CodeBrix.VideoPlayback.slnx -c Release

The solution holds the libraries, a test project for each of them, the console
tools and the consumer-shape sample. `global.json` selects the
Microsoft.Testing.Platform runner and pins NO SDK version, matching the rest of
the family - the machine's newest installed SDK is the one that builds.

The core library sets AllowUnsafeBlocks because the converter, the plane uploads
and the uncompressed decoder all write through plane pointers; the presenter
library sets it for the same reason. The tools project and the consumer-shape
sample keep the switch although they no longer link the decoder's source in,
because it costs nothing and a diagnostic verb may need it again.


TESTING
=======
    dotnet test CodeBrix.VideoPlayback.slnx -c Release

THE TEST RUNNER IS Microsoft.Testing.Platform, selected by `global.json` at the
repository root. That file does nothing else - it pins no SDK version - and it
must stay committed: without it `dotnet test` falls back to the older VSTest
bridge. No test project references a coverage collector, so a
run collects no coverage and needs no extra package to succeed.

These suites are opt-in, and skipped by default:

    CODEBRIX_AUDIO_RUN_PLAYBACK_TESTS=1      opens the audio device and makes a
                                             noise (VideoPlaybackSessionAudioTests)
    CODEBRIX_VIDEOPLAYBACK_RUN_BENCHMARKS=1  runs the colour-conversion benchmark

Run one class at a time with `--filter-class "CodeBrix.VideoPlayback.Tests.<Name>"`.
Passing several class names separated by a bar reports "zero tests ran" on this
SDK; run them one at a time or run the whole suite.

THE "Process-wide registries" COLLECTION. The classes that share it never
run at the same time: VideoDecodersTests (which REGISTERS process-wide video
factories serving 'av01' and clears the registry), VideoPlaybackFailureTests and
AudioDecoderProbeTests (which READ those registries and need them empty), and
VideoPlaybackSessionAudioTests (which starts the shared audio output and registers
the Opus packet codec for the rest of the process). Without that, an av01 file
opened by a refusal test could find one of the fake factories and open
successfully, and the refusal being tested never happens - a real intermittent
failure, seen and fixed here, not a theoretical one.

One consequence, and it is honest rather than hidden: in the opt-in run, whichever
of the Opus-refusal tests happens to be scheduled after the audible tests SKIPS,
because once CodeBrixAudioOpus.Register() has run the missing-decoder path cannot
be reached in that process. Both of those tests run in full in the default,
device-free run.

THE TEST PROJECT'S OPUS PIN. tests/CodeBrix.VideoPlayback.Tests references
CodeBrix.Audio.Opus.BsdLicenseForever so the Opus path can be proved once an
application registers it; the LIBRARY never does. KEEPING THAT PIN AT THE NEWEST
PUBLISHED OPUS IS THE STANDING RULE: it is bumped whenever a newer package is
published, and it has been bumped more than once on that rule alone. A bump is
expected to change nothing these tests can observe. Packet-loss concealment is
the case in point - the Opus package says whether it can conceal a loss, and
nothing in THIS library ever reports one (see REPORTED PACKET LOSS above), so
that path becomes observable only the day a streaming source lands.

THE TEST PROJECT'S FULL AUDIO REFERENCE. tests/CodeBrix.VideoPlayback.Tests also
references CodeBrix.Audio.MitLicenseForever, at the version the core pins for
CodeBrix.Audio.Core. The core references only the Core package, which ships no
native engine; the opt-in tests that open the audio device need the package that
does, and without it every one of them fails to load the native library. The
LIBRARY never takes that reference. The authoring test project does not need it:
its sessions are built with PlayAudio false and open no device.

The suite depends on the golden corpus under tests/assets. When it is missing,
the tests that need it SKIP rather than fail - see EXTRAS-README.txt for how to
regenerate it.

The Skia suite is a second test project, tests/CodeBrix.VideoPlayback.Skia.Tests.
It references SkiaSharp.NativeAssets.Linux so that Skia actually runs here, and
its graphics-path tests use a headless surfaceless-EGL context (see P9 below).
Where no such context can be had they skip themselves and name the reason; the
shader itself is still measured against the core converter on Skia's raster
backend, which works everywhere.

The GraphicsCore suite, tests/CodeBrix.VideoPlayback.GraphicsCore.Tests, mirrors
it and adds what only Graphite has: the order in which recordings are submitted. It references
CodeBrix.GraphicsCore.LinuxX64 and CodeBrix.GraphicsCore.WindowsX64 for the
natives; on a platform whose package is missing, every test that touches Skia
fails to load CodeBrixSkia. Its device tests need a WebGPU adapter, not a
display, and skip themselves without one.

THE "ALLOCATES NOTHING" TESTS ARE MEASURED MORE THAN ONCE, and there is a reason.
These tests assert that a warm loop allocates EXACTLY zero managed bytes - the frame
pool, the frame object, the presenter mailbox, the colour converter, the whole
decode path, and each presenter's draw loop. The measurement is
GC.GetAllocatedBytesForCurrentThread, which counts everything the THREAD did,
including the runtime's own work - and TIERED COMPILATION charges the measuring
thread a few kilobytes when it promotes the loop body, which a warm-up makes
unlikely rather than impossible. The suite therefore failed roughly one full run
in eight, on a busy machine, in a different test each time ("Expected value to be
0L, but found 3256L"). Found and fixed 2026-08-29.

The fix is tests/CodeBrix.VideoPlayback.Tests/SteadyStateAllocation.cs (LINKED
into the Skia test project, one copy of the reasoning): it runs the loop a fixed
five times and keeps the SMALLEST measurement. A tier-up spoils one pass; a real
per-frame allocation spoils every pass, so the smallest is still non-zero and the
test still fails. The assertion is exactly as strict as it was - zero, not
"small" - and the pass count is fixed so that the tests which also assert a rent
count or a frame count can state it.

THE AUTHORING SUITE is a test project of its own,
tests/CodeBrix.VideoPlayback.Authoring.Tests, and it is in three layers:

  * ARGUMENT TESTS, which assert the exact ffmpeg command text a request renders
    and the refusals a bad request earns. They run in milliseconds, touch no
    file and need no ffmpeg at all - which is the whole point of the dry run.
  * END-TO-END TESTS, which author real files from clips generated on the spot
    from ffmpeg's own synthetic sources, then read them back with this
    repository's readers. They SKIP, naming what was looked for, when ffmpeg is
    absent.
  * PLAYBACK TESTS, which open what was authored with the published Dav1d
    decoder registered and decode through to a frame count and a set of frame
    hashes. This project is the only one in the repository that references a
    decoder package. The six CodeBrix-Mode2 corpus files are played here too,
    and skip themselves when the corpus has not been generated.

That project also references tools/CodeBrix.VideoPlayback.AssetAuthoring, for one
test: that the authoring library still renders EXACTLY the command lines the
committed sample-video manifest records. That test is what lets the eighteen
FFmpeg-muxed corpus files stand unregenerated - see THE SAMPLE-VIDEO CORPUS
below.

AV1EncoderFallbackTests SKIPS ON PURPOSE ON MOST MACHINES. Its end-to-end tests
reproduce an FFmpeg build with NO libsvtav1 - the missing-encoder message, the
up-front tool-check warning, and AllowAv1EncoderFallback authoring with
libaom-av1 - so each one calls Assert.SkipWhen(AuthoringEncoders.HasSvtAv1Encoder)
and skips wherever SVT-AV1 is present, which is the usual Linux distribution
and Homebrew build. They RUN on a Windows "essentials" build. The fallback ones
also skip without libaom-av1. The wording tests in the same class run no FFmpeg
and run everywhere. One of its tests (ZZZ_...) flips the process-wide
GlobalFFOptions.AllowAv1EncoderFallback and restores it in a finally block; that
is safe only because every test that depends on the switch is in that ONE class,
whose tests never run concurrently. Keep it that way.


PACKAGING / PUBLISHING
======================
Jeremy packs and publishes. The csproj carries the family's canonical
date-stamped version block, PackageId CodeBrix.VideoPlayback.MitLicenseForever,
PackageLicenseExpression MIT, and pack lines putting README.md, AGENT-README.txt,
icon-codebrix-128.png, THIRD-PARTY-NOTICES.txt and LICENSE at the package root.

Verify a pack with:

    dotnet pack src/CodeBrix.VideoPlayback/CodeBrix.VideoPlayback.csproj -c Release -o <folder>
    unzip -l <folder>/CodeBrix.VideoPlayback.MitLicenseForever.<version>.nupkg

The package must carry exactly one dependency, CodeBrix.Audio.Core.MitLicenseForever.
A second dependency appearing is a defect, not a decision.

The presenter packs the same way, with its own AGENT-README from
src/CodeBrix.VideoPlayback.Skia/ landing at the package ROOT:

    dotnet pack src/CodeBrix.VideoPlayback.Skia/CodeBrix.VideoPlayback.Skia.csproj -c Release -o <folder>
    unzip -l <folder>/CodeBrix.VideoPlayback.Skia.MitLicenseForever.<version>.nupkg

It must carry exactly three dependencies: CodeBrix.VideoPlayback.MitLicenseForever
at the version being packed, CodeBrix.Audio.Core.MitLicenseForever and SkiaSharp.
A SkiaSharp.NativeAssets.* entry appearing there is a defect - see hard rule 1a. The core must appear as a
DEPENDENCY and not as a bundled assembly; there is one lib/net10.0 folder in each
package and it holds one assembly.

The GraphicsCore presenter packs the same way again, from
src/CodeBrix.VideoPlayback.GraphicsCore/. Its three dependencies are
CodeBrix.VideoPlayback.MitLicenseForever at the version being packed,
CodeBrix.Audio.Core.MitLicenseForever and CodeBrix.GraphicsCore.ApacheLicenseForever.
A SkiaSharp entry, or a CodeBrix.GraphicsCore platform package, is a defect - see
hard rule 1e.

The authoring library packs the same way, with its own AGENT-README from
src/CodeBrix.VideoPlayback.Authoring/ landing at the package ROOT:

    dotnet pack src/CodeBrix.VideoPlayback.Authoring/CodeBrix.VideoPlayback.Authoring.csproj -c Release -o <folder>
    unzip -l <folder>/CodeBrix.VideoPlayback.Authoring.MitLicenseForever.<version>.nupkg

Its dependencies are CodeBrix.VideoPlayback.MitLicenseForever at the version
being packed and the packages hard rule 1b names. Anything else is a defect.

Pack them all in ONE run so they agree on a version:

    dotnet pack CodeBrix.VideoPlayback.slnx -c Release -o <folder>

PUBLISH ALL OF THEM TOGETHER. The presenters and the authoring library each declare
the core at the exact version they were packed beside, so publishing one without
the others leaves a package on nuget.org whose dependency does not exist. The
release event is: pack the solution once, verify the dependency set of each
package, push them all.


PROVENANCE / VENDORED SOURCES
=============================
Nothing is vendored. Every line here was written for this repository from the
published specifications:

  RFC 8794    EBML
  RFC 9559    Matroska
  RFC 3533    Ogg framing
  RFC 7845    Ogg Opus (the identification header and pre-skip)
  the WebM Container Guidelines
  the AV1 bitstream specification (the sequence header and unit framing only)
  the AV1 codec ISO Media File Format binding (the av1C configuration record)
  the AV1-in-Matroska, Opus-in-Matroska and Vorbis-in-Matroska mappings
  ISO/IEC 23091-2 (the colour primaries, transfer and matrix code points)

See THIRD-PARTY-NOTICES.txt.


DESIGN NOTES
============

The buffer pool contract
------------------------
PinnedFrameBufferPool hands out 64-byte-aligned unmanaged memory with strides a
multiple of 64 bytes, dimensions rounded up to a multiple of 128 samples, 64
bytes of slack after each plane, the two chroma planes sharing a stride, and
10-bit and 12-bit samples as little-endian 16-bit words justified towards the
least significant bit.

That is not an arbitrary choice. It is the contract a frame-threaded software
video decoder asks of a host allocator, and it is simultaneously what a graphics
upload wants to read. Meeting it means a decoder can write STRAIGHT into the
memory a presenter will upload from, with no copy anywhere between the two - and
that no reformatting step can ever creep in.

Unmanaged rather than a pinned managed array, deliberately: the memory must stay
at one address while a native decoder writes into it and a driver reads out of
it, and a block the garbage collector never sees cannot fragment the heap the
way a long-lived pinned array does. Allocation is NativeMemory.AlignedAlloc with
a 64-byte alignment; release is NativeMemory.AlignedFree.

Generations. Buffers are pooled by frame shape. When the shape changes, the pool
increments its generation, frees the buffers of the old shape as they come back,
and settles again. A frame still on screen across the change stays valid, because
the buffer it holds is only freed when its last reference drops.

Reference counting and fences
-----------------------------
A VideoFrame is reference-counted because more than one part of the system
genuinely holds one at the same time: a video decoder keeps decoded pictures
alive as prediction references for LATER frames while a presenter is still
reading the same picture. One owner cannot express that.

Create() takes the first reference; Retain() adds one and returns THE SAME
object; Dispose() removes one; at zero the buffer goes back to the pool and the
frame OBJECT is recycled too, so a decode loop allocates nothing at all.

The frame free list belongs to the POOL, not to the process. It was static once,
and that was wrong twice over: two sessions handed each other's recycled frame
objects about, and a test that disposed a frame and then checked that reading it
throws could have that frame taken off the shared list by another test between
the two statements - which it did, about once in twenty runs. Per-pool ownership
removes both, and removes a process-wide lock from the hot path as well.

The recycling goes through the POOL CONTRACT rather than through a type test.
IVideoFrameBufferPool carries TakeFrame() and ReturnFrame(), Create() and
Dispose() call them, and PinnedFrameBufferPool overrides both onto the internal
free list it already had. Both are DEFAULT interface methods - allocate one, keep
none - so no existing implementation had to change.

That indirection is not decoration. Create() used to ask "is this pool a
PinnedFrameBufferPool?", and for the only real decoder in the family the answer
is NO, permanently: a decoder that hands its frames to an application must
interpose a pool of its own between the frame and the session's pool, because
Dispose() on that pool is the only signal it gets that the application has
finished with a picture - and it has to turn that signal into a native release
rather than a return. So the one pool that recycled frame objects was never the
one a frame was created with, and every decoded picture allocated an object.
Measured through the dav1d binding: 128 bytes a frame before, zero after.
A frame created with a null pool still simply allocates.

Fences exist because a graphics device does its work later than the code that
asked for it. A presenter puts an IVideoFrameFence (or a Func<bool>) in
VideoFrameBuffer.Tag before it starts an upload; the pool refuses to reuse a
buffer whose fence has not signalled, parks it, and re-examines every parked
buffer on each rent and return, and on PumpFences(). A buffer with no fence in
its tag returns immediately, which is what the CPU path does.

Session threading
-----------------
Two threads of the session's own, plus the audio engine's.

  demux thread   reads the container and copies packets into two bounded rings
  decode thread  drives IVideoDecoder and posts frames to the presenter
  clock thread   raises PositionChanged, updates the active cues and the current
                 chapter, and decides when playback has ended
  audio thread   the engine's own; it PULLS packets out of the audio ring through
                 IAudioPacketSource, and must never block

The rings (Internal/PacketRing) reuse their slot buffers forever, so demuxing
allocates nothing. One short lock covers a whole enqueue including the payload
copy - a few kilobytes a few hundred times a second, which costs nothing and
removes every question about what a Clear does to a packet a consumer is holding.
Clear KEEPS the in-flight packet and drops the rest, and every packet also
carries a seek generation the consumer checks, so a stale packet is skipped
rather than decoded.

Close() stops the threads BEFORE taking the lock that the demux thread uses. The
other order deadlocks, and did once.

The clock
---------
When there is an audio track, the clock IS PacketAudioPlayer.Position - the
position of the audio actually handed to the mixer - because that is what a
listener hears and everything else has to follow it. With no audio it is a
Stopwatch based at the last seek.

One correction is applied. PacketAudioPlayer discards the codec's own priming
(Opus's pre-skip) at Open and lets those discarded samples advance Position,
because they are media time. Presentation time is therefore Position minus the
priming duration until the first seek; after a seek the player re-bases to the
timestamp we hand it and the correction is zero. The session tracks that in
audioClockCorrection. For Opus it is about 6.5 milliseconds - below any A/V sync
threshold, but free to get right.

Clock policy: a frame later than LateFrameTolerance is dropped rather than shown
at the wrong time, and counted in the presenter's Late statistic (which is a
different number from Superseded - see the type's own documentation). After
ConsecutiveLateFramesBeforeSkip late frames in a row, the decode thread discards
packets until the next key frame and flushes, rather than trying to catch up
frame by frame.

Seeking
-------
Seek asks the container reader to land on the key frame at or before the target,
clears both rings, bumps the seek generation, and sets the reported position
immediately so a scrubber does not lag. In Exact mode the decode thread then
throws frames away until it reaches the target and presents that one at once,
even while paused - which is what makes scrubbing show the right picture. In
KeyFrameOnly mode the landing point is the target.

THE SEEK HOLD - WHY Position IS EXACT AFTER A SEEK. The audio player can only be
re-based when the first audio packet from the new position has been read, on the
demultiplexing thread, after Seek has returned; until then its clock still reads
the OLD position. Once re-based it reads that packet's timestamp - a little
before the target, or a little after when the first audio packet after the
landing point is later than the target - and reaches the target only when the
pre-roll has been decoded and discarded, which happens on the audio thread and
therefore never while paused. That is PacketAudioPlayer's documented behaviour,
not a defect in it. Before this was bridged, a paused seek reported the old
position on return, then the re-base timestamp, and PositionChanged could echo a
pre-seek value into a scrubber.

So Seek sets a HOLD (the target, or the key frame landed on) before it bumps the
generation, and GetClock returns the hold until the audio player has been
re-based for THAT seek (audioRebasedGeneration), the session is playing, and the
audio clock has reached the hold - so it never steps backwards when the audio
takes over. The fallback clock needs no hold: Seek sets its base exactly. Three
supporting rules:
  * the first audio packet after a seek is re-based AND enqueued under
    readerGate, the lock Seek takes. Outside it, a packet read just before a seek
    could consume the seek's re-base and date the audio clock to the old position,
    and could land in the queue after the seek cleared it - the audio packet
    source has no generation check.
  * a seek to where the sound has already ended reads no audio packet at all, so
    the audio player is never re-based (and, if it had ended before, will not say
    so again). PublishTrackExhaustion hands the clock to the stopwatch at the
    held position when the audio track is exhausted with the re-base still
    pending for the current generation.
  * a player whose sound ended has stopped its voice; when the session is
    playing, the re-base also plays it again. Without that, a seek back into the
    sound - and every loop of a clip with sound - left the clock frozen.
The clock thread reads the generation either side of GetClock and drops a value
read across a seek, and reports once after every seek even if the value matches
the last one reported. TESTS: VideoPlaybackSessionTests (device-free, the
fallback clock) and VideoPlaybackSessionAudioTests (opt-in, the audio clock).

Audio trimming and pre-roll
---------------------------
Matroska's CodecDelay is the codec's own priming and is handled by
PacketAudioPlayer through the decoder's PreSkipSamples; the session does not
apply it twice.

On a seek, the session calls PacketAudioPlayer.Seek(firstPacketTimestamp,
preRoll) at the moment it enqueues the FIRST audio packet of the new generation,
with preRoll = target - firstPacketTimestamp. That decodes and discards the audio
between the landing point and the target, which is both the correct trim and the
pre-roll a lapped codec needs. Opus wants about 80 milliseconds; when the landing
point is closer than that, it gets less, and the first few milliseconds are
imperfect. Measured elsewhere in the family: 80 ms of pre-roll leaves about 7 per
cent relative error on a pure sweep, 240 ms leaves none. A player that wants a
seek to be inaudible should land further back.

TRAILING TRIM: THE ENCODER'S TAIL PADDING, AND WHO CUTS IT.
The audio package grew both of the shapes this library asked for, and the session
now uses both. There is no workaround here any more: the padding is trimmed out of
the AUDIO, by the audio engine, rather than being hidden by stopping the clock.

  BESPOKE .cbv - EXACT, AND KNOWN BEFORE A PACKET IS READ.
  The track header carries trailing_trim_samples, in samples per channel at the
  track's rate. CreateAudioPlayer converts it to frames at the DECODER's rate
  (VideoPlaybackSession.ResolveTrailingTrimFrames - the same number for every
  codec we read, but they are different questions) and calls
  PacketAudioPlayer.SetTrailingTrimFrames before Open. The frames form is the
  exact instrument: it applies from the first sample, so the whole trim is
  honoured however large it is.

  MATROSKA - PER BLOCK, THEN ARMED WHEN THE LAST BLOCK IS KNOWN.
  Nothing in a Matroska track header says where the sound stops; the padding is a
  DiscardPadding on the last block of the track. Two routes carry it, and both are
  used:
    * every audio packet's padding travels on the packet, through the
      AudioPacket(data, timestamp, discardPadding) constructor in
      SessionAudioPacketSource. The audio player holds back the LARGER of the
      track-level trim and the padding of the most recent packet, so the value on
      the last block is the one still raised when the stream ends. This route is
      BEST-EFFORT: a value is only learned when its packet arrives, so it can hold
      back only what is still in the player's hand plus what that packet decodes
      to. A padding bigger than one packet is therefore not fully honoured by this
      route alone.
    * so the same value is ALSO set as the track-level trim, which is exact.
      ArmTrailingTrimFromLastAudioPacket does it from PublishTrackExhaustion, at
      the moment the reader proves the track is finished and before the end of
      stream is published - the demultiplexer is normally a whole queue ahead of
      the audio thread, so the trim is in place well before the tail is decoded.
      It is only ever RAISED, never lowered, so a .cbv's exact header value is
      never clobbered by a stray block padding.
  A seek puts it back: the demultiplexing loop notices the generation change,
  forgets the padding it had seen and re-applies the container's own trim, because
  the end of the track has moved and a padding read off the block that used to be
  the last one says nothing about the new one.

  THE DURATION STOP IS STILL THERE, AS THE OUTER BOUND, and it is correct: it
  covers the PICTURE as well as the sound, and it is what stops a file whose media
  runs past what it declared. It is no longer the trimming mechanism, and
  HasReachedEnd says so in a comment.

  ALLOCATION. The per-packet route allocates nothing - AudioPacket is a struct
  built from values PacketRing already holds. SetTrailingTrimFrames allocates the
  audio package's hold-back ring once, on the calling thread (Open's, or the
  demultiplexing thread's), never on the audio thread. The steady state is
  unchanged.

  TESTS. Device-free: AudioTrailingTrimTests (the .cbv header round-trip, the
  frames conversion including a mismatched decoder rate, the Matroska last-block
  fact, the packet source carrying the padding, and a trimmed clip still playing to
  its Duration). Audible, opt-in: VideoPlaybackSessionAudioTests - a .cbv whose
  header states 4800 frames (100 ms) reaching the player before anything is heard,
  a trim longer than the whole sound track still reaching the end, and
  raw-opus.mkv's 13.5 ms last-block padding becoming the track's trim.

ASKING WHETHER AN AUDIO CODEC CAN BE PLAYED, WITHOUT OPENING A DEVICE.
SharedAudioOutput.CreatePacketDecoder starts the shared output - the codec registry
lives on the running engine - so it must never be used as a QUESTION. The audio
package's SharedAudioOutput.IsPacketCodecSupported answers without starting
anything, and CodeBrix.VideoPlayback.Decoding.AudioDecoders is the thin forwarder
this library exposes so a consumer does not have to reach past it into the audio
package.

  CreateAudioPlayer asks it FIRST and throws the contractual missing-decoder
  message before Configure or CreatePacketDecoder is reached, so the whole refusal
  path is device-free. The try/catch around CreatePacketDecoder stays as a
  backstop: the probe answers for the seam, and a factory can still decline one
  particular track's codec-private data.

  cbvinfo prints "decoder available: yes/no (via the shared audio output)" for
  every audio track, which is why that tool still runs on a machine with no sound
  card.

  Phase B1's G2 caveat - "a device-free test of the missing-Opus-decoder message
  cannot exist" - is WITHDRAWN. AudioDecoderProbeTests contains exactly that test,
  and it watches SharedAudioOutput.IsRunning across the call to prove no device was
  opened.

REPORTED PACKET LOSS: A SEAM, NOT A FEATURE, TODAY.
A file source cannot lose a packet - a byte range either reads or throws - so
nothing in this library ever produces AudioPacket.Loss, and the audio player never
sees one from here. The seam is documented because a future source CAN see a gap: a
live stream, or a lossy transport behind a custom IMediaSource. Such a source
reports the gap's LENGTH with AudioPacket.Loss(TimeSpan) or Loss(int frames), the
decoder conceals it when its IPacketSoundDecoder.SupportsLossConcealment says it
can, and the player fills whatever the decoder cannot with silence - so the gap
always comes out the length it really was and the audio after it keeps its
position. What must NOT be reported as a loss is an underrun: a moment when the
demultiplexer has not kept up is TryReadPacket returning false with EndOfStream
still false, which consumes none of the timeline. SessionAudioPacketSource's own
documentation says both.

  CHECKED, NOT ASSUMED: nothing in the session's audio path would mishandle a loss
  packet if one ever appeared. AudioPacket is a readonly struct that carries the
  loss members itself, PacketRing stores a zero-length payload without complaint,
  and SessionAudioPacketSource only ever constructs the ordinary three-argument
  form. AudioTrailingTrimTests pins all of that
  (The_audio_packet_source_never_reports_a_loss and
  A_loss_packet_from_a_future_source_would_travel_the_queue_intact).

HTTP behaviour
--------------
HttpMediaSource probes with a one-byte Range request. A 206 answer, or an
Accept-Ranges header, means ranges are available: the source then seeks freely,
serves small reads out of a 256 KB read-ahead window, and turns a single large
read into a single request - which is what makes a file whose index is at the END
open in one extra request rather than a download. Otherwise it falls back to one
progressive response body, reports CanSeek false, and throws a message saying so
if anybody seeks. RequestCount is exposed so a test can prove the window works.

The .cbv format
---------------
CBV-FORMAT.txt at the repository root is the authority, and its last section
lists every deviation from the draft layout in the program plan and why. In
short: byte-packed with no padding, an index and every caption cue in front of
the media data, a per-track entry length so an unknown track kind can be stepped
over, colour metadata on video tracks (without which an uncompressed track cannot
be interpreted at all), and two CRC-32 checksums with their coverage stated
exactly.

Two CRC-32 variants are in play and they are NOT the same one. Matroska and the
.cbv header use CRC-32/ISO-HDLC (reflected, 0xEDB88320, inverted at both ends);
Ogg uses the direct form (0x04C11DB7, no inversion). Feeding a page to the wrong
one produces a plausible number that never matches.

Timestamps in Ogg audio
-----------------------
Opus states a packet's duration in its first byte, so Opus timestamps are exact.
Vorbis does not: a packet's length depends on a mode number that can only be read
after the setup header's codebooks have been decoded, which is a decoder's job.
So Vorbis packets are timed from the page granule positions, which ARE exact, and
share their page's duration equally within the page. Page boundaries are exact;
the intra-page error is bounded by one page. It affects only where a seek lands,
never the audio, because the audio clock counts samples the mixer actually
received.


PER-TRACK EXHAUSTION, AND THE DEADLOCK IT PREVENTS
==================================================
E1. THE DEADLOCK, AS IT WAS. A clip whose sound ends before its picture does -
    a silent tail, music shorter than the footage - used to stop the player
    dead. Every link in the chain was individually correct:

      the audio player's Position stops advancing once its queue has drained
        -> the clock, which follows the audio player, freezes
        -> the decode thread holds a frame it may not present yet
        -> the video packet queue stops draining and fills
        -> the demultiplexer blocks trying to enqueue into it
        -> the end of the FILE is never reached
        -> the audio source is never told that no more packets are coming
        -> the audio player never reports its end
        -> the clock never moves off it.

    Position froze, State stayed Playing, and PlaybackEnded never fired.

E2. THE CONTRACT. IMediaContainerReader gained two members:

        bool IsTrackExhausted(int trackId)
        TimeSpan? GetTrackEndTimestamp(int trackId)

    IsTrackExhausted may return true ONLY when the reader can prove no further
    packet for that track exists between where it stands and the end of the
    media. False means "not proven", which covers both "there is more" and "I
    cannot tell yet". A track the file does not declare reads as exhausted, and
    a reader repositioned by Seek answers for its NEW position. A false negative
    costs latency; a false positive truncates somebody's media, so every reader
    here is written that way round.

E3. WHAT EACH READER CAN ACTUALLY PROVE.

    CbvReader        EXACT, AND EARLY. The index at the front of the file names
                     the track of every chunk in it, so the reader works out
                     where each track's last chunk sits while it is opening the
                     file and then answers from the read cursor alone - a second
                     and a half before the end of the file, for the clip above.
                     GetTrackEndTimestamp is exact for every track. A file with
                     no index yields this reader no packets at all, so every
                     track of one reads as exhausted immediately, which is true.

    MatroskaReader   EXACT ONLY AT THE END OF THE FILE, for every track at once.
                     Nothing in Matroska records where a track stops. Cues are
                     the obvious candidate and do not answer the question: a cue
                     point marks a KEY FRAME, so the last cue for a track is
                     followed by however many non-key frames the encoder chose,
                     and in practice a WebM file's cues index the video track
                     alone and say nothing about the audio. Cues CAN refute
                     exhaustion - a cue beyond the read position proves a track
                     continues - but refuting is not proving, and treating "past
                     the last cue and quiet since" as an ending would truncate
                     ordinary files. So it waits until it is certain.
                     GetTrackEndTimestamp is null until then.

E4. WHAT THE SESSION DOES WITH IT. The demultiplexer asks the reader after every
    read. The audio source is told EndOfStream as soon as the AUDIO track is
    exhausted, and the decode thread learns the VIDEO track is exhausted and
    drains - both independently of the container as a whole. Neither signal is
    published until that track's parking is empty, because the reader knowing a
    track is finished is not the same as this session having handed over
    everything it had for it; publishing early would cut the tail off.

    PlaybackEnded now fires at the LATER of the two ends. The video side is
    finished when the reader has no more video, the queue and parking are empty
    and the decoder has been drained; the audio side when the packet player says
    so. A picture that outlasts its sound plays to its own end with the
    stopwatch clock taking over at the sound's end; a sound that outlasts its
    picture is heard out with the last frame still on screen.

E5. THE DEMULTIPLEXER CANNOT STARVE A TRACK ANY MORE. Two changes:

    (a) The old pre-check refused to read at all while EITHER queue was full, so
        a full audio queue stopped video being demultiplexed and vice versa.
        That was its own defect and it is gone: each track is judged separately.

    (b) A packet whose queue has no room is PARKED - held aside, in order - and
        the demultiplexer carries on reading. Parked packets always go back into
        the queue before any newer packet of the same track, so a track's
        sequence is exactly what the file stored. Parking is bounded by
        VideoPlaybackOptions.MaxTrackParkingBytes, 32 MB per track by default,
        and the demultiplexer waits only when a track can take nothing at all -
        queue full AND parking at budget. Hitting the budget adds a Notice
        naming the option rather than failing silently.

    WHY A BOUNDED PARKING LIST RATHER THAN A ONE-PACKET SLOT: one slot buys one
    packet, and the skew that matters here is a whole track's tail - fifty
    packets in the corpus's own no-cues file. Why not bounded waits with
    re-check: the wait is not the problem, the not-reading is; a demultiplexer
    that is asleep learns nothing, and for Matroska the only way to learn that a
    track has ended is to reach the end of the file. Nothing is parked at all
    while a file interleaves its tracks normally, so this costs nothing.

E6. WHICH MECHANISM CARRIES WHICH FILE - measured, by turning each off:

                                   exhaustion ON        exhaustion OFF
      parking ON (32 MB)           both complete        both complete
      parking OFF (budget 0)       .cbv completes,      BOTH HANG at 1.015 s
                                   .mkv HANGS           (the original defect)

    The two are independent and both are needed: the index carries the bespoke
    container, and the parking carries Matroska, which has no index to carry it.

E7. WHAT IS STILL TRUE. A Matroska file whose one-track skew exceeds the parking
    budget will still make the demultiplexer wait, and with it the discovery
    that another track has ended. 32 MB is roughly two minutes of 1080p video at
    a few megabits a second, which is far more skew than any ordinary file has;
    the Notice says when it has been hit and which option to raise. A container
    that could answer IsTrackExhausted early would not need the budget at all,
    which is exactly what the bespoke format does.


THE PRESENTER: TWO RENDER PATHS, ONE SHADER, ONE OFF-SCREEN SURFACE
===================================================================
P1. THE COMPOSITION SURFACE IS THE FRAME'S CODED SIZE, and the display aspect
    ratio is applied at the BLIT. That keeps the shader's coordinates at exact
    luma texel centres - a 1:1 mapping, no resampling of the source - which is
    what lets the shader be compared with the CPU converter pixel for pixel. A
    layer therefore draws in video pixels and is scaled and letterboxed along
    with the picture, which is almost always what a layer wants.

P2. THE PROCESSOR PATH HAS NO COPY IN IT. The composition surface is created
    with SKSurface.Create(info, pixels, rowBytes) over a BgraFrameBuffer rented
    from the core's pool, and the converter writes STRAIGHT INTO those pixels.
    Layers then draw onto the same memory through the surface's canvas, and Draw
    blits with SKSurface.Draw - no snapshot, no image object, nothing allocated.
    Verified on SkiaSharp 4.159.0: a raster-direct surface's Snapshot() COPIES rather than
    sharing, so a snapshot taken while the buffer is later overwritten does not
    change under the caller and no copy-on-write ever moves the surface off our
    memory. Both facts are load-bearing; re-check them if the Skia pin moves.

P2a. AND WRITING BEHIND SKIA'S BACK HAS A PRICE, PAID WITH ONE LINE. Skia CACHES
    the image a surface's Snapshot() handed back and only throws that cache away
    when something draws through the surface's canvas. The converter does not
    draw - that is the whole point of P2 - so Skia never learned the pixels had
    changed, and CaptureComposedFrame() and CurrentImage handed back the FIRST
    composed frame for the life of the presenter on the processor path with no
    overlay layers. (A layer or a Composing handler hid it, because their drawing
    invalidated the cache.) Found 2026-08-30 while building Recompose(), which
    could not otherwise show its own work; fixed by calling
    surface.Canvas.Discard() before the converter writes - which says exactly
    what is about to happen, every pixel replaced and nothing preserved, and
    costs nothing on a surface that does not own its pixels. The regression test
    is SkiaVideoPresenterTests.Every_frame_composed_on_the_processor_is_captured
    _as_itself: two frames through ONE presenter, captured, compared.

P3. THE GRAPHICS PATH UPLOADS WITH SKImage.FromPixels(SKPixmap) FOLLOWED BY
    SKImage.ToTextureImage(GRContext). FromPixels BORROWS the plane's memory
    rather than copying it, so the samples the decoder wrote reach the driver
    from where they already are; ToTextureImage is the only public SkiaSharp
    call that uploads host pixels to a texture. Planes go up as R8Unorm for
    8-bit content and as Rg88 for 10- and 12-bit: a two-channel 8-bit texture
    holds the 16-bit little-endian words as they are, and the shader joins the
    two bytes (YuvSampleStorage.TwoByteChannels in the core). NEVER R16Unorm. An
    OpenGL context need not have that texture, and SkiaSharp then converts the
    plane to 8 bits a channel on the PROCESSOR without a word: slow, and a 10-bit
    sample in a 16-bit word keeps only its top two bits, so the colours are
    visibly wrong - up to 103 levels in 255 on this machine's headless context.
    HighBitDepthTests holds it.
    The shader joins the bytes FIRST and blends chroma after, with fetches of its
    own (YuvShaderSource.JoinedRead); G3 says why, and it is the same in both
    presenters. So two-byte chroma planes are bound with the exact sampler.
    The join (YuvShaderSource.JoinBytes) and that blend must work at REDUCED
    PRECISION: phone and tablet processors compute OpenGL ES mediump in 16 bits,
    where a factor of 1/65535 is zero and the picture comes out solid green. Keep
    the bytes, the joined samples, the coordinates and the blend weights in float
    variables and the factors large; YuvSampleStorageTests checks the text. No
    desktop machine shows this fault, so after changing the shader text look at a
    10-bit video on a real Android device too.
    SkiaSharp offers no way to REFILL an existing texture from host memory, so
    the graphics path allocates a handful of small wrapper objects per frame; the
    pixels are still never copied. If a future SkiaSharp exposes a texture write,
    that is the allocation to remove.

P4. ONE SkSL SHADER, IN A FEW VARIANTS. Rendering/YuvShaderSource - in the CORE
    package since the 2026-08-30 re-split - builds the source with and without
    the lookup-table stage; building two rather than binding an identity table to
    the plain one saves a texture sample per pixel in the common case. The alpha
    plane and the two-byte sample storage of P3 are variants in the same way, and
    the renderer keeps each one it has compiled.
    Rendering/YuvShaderUniforms computes the matrix rows, the sample offsets and
    the chroma-siting flags, and MIRRORS the CPU converter's ConversionConstants
    exactly, in floating point rather than fixed point. Both are shader TEXT and
    shader ARITHMETIC, not a drawing dependency: the core compiles nothing.

P4a. A REFUSED VIDEO GOES TO THE PROCESSOR UNDER GpuAuto. Both presenters compose
    through ComposeOrFallBack. A VideoPlaybackException from the graphics path is
    remembered with the shape of the frame (size, layout, depth, alpha), the path
    is settled again with that reason, and the SAME frame is composed on the
    processor. The device is tried again when a frame of another shape arrives,
    when the context changes and when RenderPath is set, never per frame. In the
    GraphicsCore presenter the processor's picture must still become a texture, so
    one that is too large for that is scaled down to fit (UploadToFit): without it
    the fallback failed for the very reason it was needed. When the context will
    not even make a recorder there is no upload at all. The picture then stays in
    host memory and Draw hands the canvas an IMAGE of it, which a device canvas
    takes when its recorder has an image provider. Not SKSurface.Draw: a raster
    surface drawn on a device canvas with a provider ended the process
    (CodeBrix.GraphicsCore 1.0.355.1098, seen 2026-12-23).
    All of this holds for a frame the GraphicsCore presenter composed on its own
    thread (G1b): FallBack is the one way out for both. It sends the worker away
    first, and goes on with the picture the worker had finished meanwhile, if there
    is one, because that is newer than the refused frame.

P5. CHROMA SITING IN THE SHADER IS THE COORDINATE, NOT A BRANCH. A luma
    coordinate maps to a chroma coordinate one of three ways per axis: straight
    through when the axis is not subsampled; snapped to the covering texel's
    centre when the chroma sample sits ON the luma sample; and simply HALVED
    when it sits between two, because a pixel centre at x + 0.5 becomes
    x/2 + 0.25 - a quarter of a chroma texel from the near centre, which is
    exactly the 3:1 blend the specification asks for and which the sampler's own
    linear filter then performs for free (for 8-bit planes; two-byte planes are
    blended in the shader at the same coordinate, see G3). Vertical siting means
    co-sited HORIZONTALLY and halfway VERTICALLY; reading it the other way inverts
    the upsampling, and there is a test named for it.

P6. THE RESULTANT LOOKUP TABLE IS A STRIP, NOT A CUBE. SkSL has no
    three-dimensional sampler, so the composed grid is laid out as size tiles of
    size-by-size pixels side by side: the node (r, g, b) is at
    x = b * size + r, y = g, in RGBA one byte per channel with alpha 255. Red
    and green interpolate in the sampler; the shader interpolates between two
    tiles itself for blue. Clamping the input to 0..1 before scaling by size - 1
    is what keeps every sample inside its own tile, so no tile bleeds into its
    neighbour. Eight bits a channel is the same quantum as the output surface,
    so nothing is lost; a float atlas was tried and buys nothing here.

P7. THE FENCE IS INSTALLED AND SIGNALLED AROUND THE WHOLE DRAW. GpuUploadFence
    goes into VideoFrameBuffer.Tag before the upload and is signalled after
    GRContext.Flush() and Submit(false) - the point at which Skia no longer
    references the host memory. The pool parks the buffer until then.

P8. THE SHADER IS TESTED WITHOUT A GRAPHICS DEVICE. SKRuntimeEffect compiles AND
    RUNS on Skia's raster backend, so .Skia's Internal/YuvSurfaceRenderer takes a null
    GRContext and draws the very same shader with the very same bindings onto a
    software surface. YuvShaderSourceTests then compares it with the core
    converter for ten layout/siting/range/matrix combinations and for six real
    decoded frames: worst channel difference 2, mean under half a level. That is
    the correctness proof for the graphics path, and it needs no display.

P9. A REAL GRAPHICS CONTEXT IS ALSO AVAILABLE HERE, headlessly. Mesa's
    EGL_MESA_platform_surfaceless gives a display with no window behind it, and
    tests/CodeBrix.VideoPlayback.Skia.Tests/HeadlessGraphicsContext.cs reaches it
    through four P/Invokes to libEGL - nothing is installed. Where it cannot be
    had, the graphics tests skip themselves and say why.


THE GRAPHICSCORE PRESENTER: THE SAME DESIGN ON GRAPHITE
=======================================================
CodeBrix.VideoPlayback.GraphicsCore is a deliberate copy of the .Skia package, not
a shared layer under two bindings: the two libraries' types share names and
nothing else, and an application on one must never receive the other. P1, P4, P5,
P6 and P8 above hold for it too. FIX A DEFECT IN ONE, LOOK FOR IT IN THE
OTHER. What is different, and why:

G1. IT TAKES AN SKGraphiteContext AND MAKES ITS OWN RECORDER. Graphite work is
    recorded, snapped, inserted and submitted. The presenter does all four for
    each composition before Draw touches the application's canvas, so the
    application's own recording, whenever it is inserted, comes after it.

G1a. OR IT COMPOSES ON THE APPLICATION'S RECORDER, given with
    UseGpu(context, recorder). Then SubmitRecording does nothing and the work is
    part of the application's recording. This exists for speed: the extra snap,
    insert and submit cost the drawing thread about a quarter of a millisecond a
    frame. It has no counterpart in .Skia, where a GRContext has no recorders. It
    comes before G1b: a lent recorder is one thread's, so MayUseWorker says no while
    there is one, and ComposeOffThread waits with its value unchanged. The
    recorder is never disposed, and never touched after another one is given.
    THAT LAST PART TOOK A CRASH TO GET RIGHT. Graphite keeps a surface's last
    drawing on the surface, and writes it into the recorder's upload memory when
    something needs it - at the latest when the surface is disposed. With a
    recorder of its own the presenter snaps after every composition, so nothing
    waits. On the application's recorder it did, and once somebody had destroyed
    the device (DeviceDestroy) that memory was gone: disposing the surface then
    wrote into nothing (exit code 139). A device that breaks by itself keeps its
    memory until its last reference goes (Dawn, DeviceBase::HandleError). So SettleSurface leaves nothing on the surface when a composition ends
    (a snapshot of one pixel, because no call flushes a Graphite surface), and
    RetireSurfaces keeps a replaced recorder's surfaces until the application has
    disposed that recorder. The presenter cannot see the loss itself:
    SKGraphiteContext.IsDeviceLost is always false on WebGPU, since only Skia's own
    Vulkan backend implements it.
    The two surfaces of G2 stay: a host may record its window as a picture and draw
    that picture later. The thread check is there because Graphite itself notices
    two threads on one recorder only in debug builds.

G1b. OR IT COMPOSES ON A THREAD OF ITS OWN (ComposeOffThread,
    GraphicsCoreVideoPresenter.Worker.cs). Graphite allows a recorder to be used by
    one thread at a time, and calls on the context by one thread; so the worker
    records and snaps, and the drawing thread inserts. A layer or a Composing
    handler is drawn on the drawing thread, so with one the worker rests. .Skia has
    no such mode: this rests on Graphite's recordings, and a GRContext and all that
    is made with it belong to one thread. FALSE BY DEFAULT, because of the last
    point below: the package cannot know whether its host announces the end of its
    device. Dawn takes one lock for the
    whole device around most calls, but Graphite fills its upload buffers outside
    it. Queue.WriteTexture copies INSIDE that lock and would hold up the drawing
    thread: do not change to it. What is easy to break:
    - THE PICTURE SHOWN MUST BE THE NEWEST AT THE PAINT, not at the asking. Before a
      finished picture could be replaced, pictures were a whole frame older.
    - A FRAME TAKEN AHEAD CAN GO OUT OF DATE. A seek empties the mailbox, and the
      picture the worker had finished was shown after it. Hence ClearCount.
    - LEAVING THE WORKER MUST NOT LOSE A FRAME. It may be the last one for a long
      time (paused), and while the worker is in charge nobody else is told of it.
    - ENTERING IT MUST NOT LOSE THE PICTURE. Coming from a lent recorder the
      surface goes with that recorder, so Update builds the picture again. The
      paint would do it too, but not a capture without a paint.
    - A DROPPED RECORDING TAKES ITS UPLOADS WITH IT. The planes are uploaded for
      every frame, but the lookup atlas only when the grade changes. When the first
      graded picture was replaced before a paint, every later one read an atlas
      that had never been filled. So an atlas counts as uploaded only when a
      recording made with it was inserted (ForgetLostAtlas). Mind this for
      anything else that is to be kept from one frame to the next.
    - DISPOSE WAITS FOR THE WORKER, which may be raising Invalidated. Hence the
      rule that a handler never waits for the drawing thread. The event the worker
      waits on is not disposed: the decode thread may be about to set it.
    - A DEVICE DESTROYED UNDER THE WORKER ENDS THE PROCESS (exit code 139, or 134).
      DeviceBase::Destroy calls the lost callback first and frees the mapped memory
      next. Only whoever made the device can register that callback, and neither
      SKGraphiteContext nor its recorder hands the device out, so the host has to
      call UseGpu(null) first. A lost device is different: DeviceBase::HandleError
      leaves the memory until the last reference goes, and the recorder holds one.
    MEASURED 2026-12-23 on Linux X11, Vulkan, Radeon HD 7800, video of 30 pictures a
    second in a CodeBrix.Platform window, means of three runs; "to GPU done" is the
    median of three runs of a benchmark with no window. All before the chroma blend
    of G3. "Default" is G1. Not measured on other systems.

        source         UI thread, ms/s     age of a picture    to GPU done, ms
                       default   G1b       default   G1b       default   G1b
        1080p  8-bit     195     148        18.9     17.2       3.0      3.5
        1080p 10-bit     225     151        19.0     17.4       5.1      5.5
        2160p  8-bit     305     163        22.2     20.3       9.4      9.9
        2160p 10-bit     359     155        22.5     23.2      16.4     16.9

    In the first three a few more pictures were dropped with G1b, in the last one
    fewer. OffThreadTests holds the changes between G1, G1a, G1b and no context, in
    both directions, paused and while frames arrive.

G2. TWO DEVICE SURFACES, USED IN TURN. An application may record a Draw and
    submit it later. With one surface the next composition could overwrite the
    picture before that recording ran. Alternating two costs one more surface and
    needs no copy. It is also why Draw uses SKSurface.Draw and never Snapshot():
    a Graphite snapshot COPIES the surface, and mixing the two on one surface
    makes Skia print an "Intermingling" warning.

G3. 10- AND 12-BIT PLANES GO UP AS Rg88, as they do in .Skia and for the same
    reason - see P3. The shader joins the bytes FIRST and blends chroma after, with
    fetches of its own. Joining is linear, so the sampler's filter could do it in
    one fetch, and did until 2026-12-23 - but only a precise filter gives the right
    number: Mesa's software adapter blends 8-bit texels in 8 bits, and a harsh
    10-bit chroma pattern came out up to 35 levels wrong there. The price is GPU
    time on every high-bit-depth frame. HighBitDepthTests holds it on both adapters.

G4. A CONTEXT OWNS THE CANVAS TOO. A Graphite canvas can only draw images of its
    own context, so on the Cpu path WITH a context the composed picture is
    uploaded once per composition and that is what Draw draws. With no context the
    processor path is exactly the .Skia one: no copy, nothing allocated.

G5. LAYERS MAY DRAW HOST-MEMORY IMAGES. Graphite does not upload them by itself;
    a recorder needs an image provider. Internal/OverlayImageCache is that
    provider, keeping the most recently drawn few uploaded.

G6. READING BACK IS ASYNCHRONOUS UNDERNEATH. CaptureComposedFrame requests the
    pixels, submits with Sync set and checks for completion, so it waits.

MEASURED on Linux x64 with Intel UHD 770 graphics, release build: median
milliseconds a frame including the device's own work, drawn to 1920x1080, without
and with a lookup table.

    source            .Skia (OpenGL)     .GraphicsCore (Graphite)
    1080p  8-bit       3.2  /   3.9        2.4 /  3.6
    1080p 10-bit       5.0  /   6.9        3.1 /  3.5
    2160p  8-bit       5.9  /  11.2        6.5 / 12.5
    2160p 10-bit       7.2  /  12.7        9.9 / 12.7

Before .Skia uploaded 10-bit planes as Rg88 (P3) its two 10-bit rows read
27.8 / 29.4 and 106 / 110. The table is older than the chroma blend of G3, which
adds GPU time to the 10-bit rows. A 10-bit row far above its 8-bit one means a
plane is being converted on the processor again.


THE CORE / .Skia RE-SPLIT (2026-08-30)
======================================
THE RULE, and it is the whole of it: ONLY code with a DIRECT SkiaSharp dependency
lives in CodeBrix.VideoPlayback.Skia. Everything else lives in the core, and
anything that moves loses a Skia-flavoured name.

WHY. A second presenter is coming - a CodeBrix.Platform add-in - and it must not
depend on .Skia. The Platform family publishes as one unit and pins ONE SkiaSharp
version of its own; .Skia pins its own. A package compiled against one SkiaSharp
and run against another fails at runtime the first time SkiaSharp breaks a
signature it uses, which happens across majors as a matter of routine. So the
add-in carries its own Skia binding compiled against the family's pin, and takes
everything else from the core - which is only possible if "everything else" is
actually IN the core.

WHAT MOVED, and where it went:

  src/CodeBrix.VideoPlayback/Rendering/     (namespace CodeBrix.VideoPlayback.Rendering)
      VideoRenderPath, VideoRenderBackend, VideoStretch,
      VideoRenderPathChangedEventArgs             unchanged names
      VideoCompositionStatistics                  was SkiaVideoPresenterStatistics
      GpuUploadFence                              was SkiaGpuUploadFence
      LutAtlas, CpuLutApplier,
      YuvShaderUniforms, YuvShaderSource          were internal; now PUBLIC
      VideoCompositionContext                     was .Skia.Composition; its rect is
                                                  now a VideoRectangle, not an SKRect
      VideoRectangle, VideoStretchMath            NEW

  src/CodeBrix.VideoPlayback/Effects/       (namespace CodeBrix.VideoPlayback.Effects)
      IVideoFrameEffect, LutEffect, EffectComposer, VideoColorTransform

WHAT STAYED, because it genuinely needs SkiaSharp: SkiaVideoPresenter,
Internal/YuvSurfaceRenderer, Composition/IVideoLayer (it draws on an SKCanvas),
Composition/VideoComposingEventArgs, and the new SkiaRectangles bridge.

THE JUDGMENT CALL WAS YuvShaderSource, and it went to the core. The text is SkSL,
Skia's dialect - but it is TEXT. The core compiles nothing and references no
drawing library; a presenter takes the string and compiles it with whatever it is
built on. Keeping it in .Skia would have forced the add-in to duplicate the one
thing that IS the colour arithmetic. Its XML docs say so in as many words.

THE NAMESPACE CHANGE IS SOURCE-BREAKING FOR .Skia CONSUMERS, deliberately and
with a decision behind it: a [TypeForwardedTo] cannot bridge a namespace change,
so there is nothing to add that would help. Only using lines break - no member
signature changed shape except VideoCompositionContext.VideoRect, and
SkiaRectangles.ToSKRect()/FromSKRect() carry a layer across in one call. The
package was one day old and its consumers were the sample in this repository and
Jeremy's own work.

TWO NEW CONSTANTS AND ONE FORWARD. EffectComposer.DefaultSize = 33 is the number
now, and SkiaVideoPresenter.DefaultEffectLutSize forwards to it, so existing code
compiles and the two can never drift.

THE TEST SUITES FOLLOWED THE CODE. Every test that needs no drawing device moved
to tests/CodeBrix.VideoPlayback.Tests: EffectComposerTests (the eight
presenter-free ones), LutAtlasTests, LutCrossStageEquivalenceTests, LutEffectTests
(six of seven), GpuUploadFenceTests (was SkiaGpuUploadFenceTests),
YuvShaderUniformsTests, plus the new VideoRectangleTests and VideoStretchMathTests.
The five tests in those files that drive a SkiaVideoPresenter came back to
SkiaVideoPresenterTests, where a presenter belongs. YuvShaderSourceTests and
LutShaderInterpolationTests stayed in the Skia suite because they COMPILE the
shader, which needs Skia. TestLuts.cs - the hand-built "invert" and "halve" tables
both suites grade with - lives in the core suite and is LINKED into the Skia one,
the same arrangement SteadyStateAllocation.cs already had.

THE PROOF the split is real, and the check to re-run after any change here:

    grep -rn 'SkiaSharp\|\bSK[A-Z]' src/CodeBrix.VideoPlayback \
        --include=*.cs --include=*.csproj

It must return NOTHING. It does.


THE COLOUR LOOKUP ENGINE: TABLES HERE, FILES IN CODEBRIX.IMAGING
================================================================
The ".cube" engine lives in CodeBrix.Imaging, CodeBrix.Imaging.ViewTransforms.Luts:
Lut1D, a Lut3D of its own, CubeLut, CubeLutFile, LutLayer, LutComposer and
LutComposerOptions. This repository had an identical copy in the core until
2026-12-21; it was removed. What the core keeps is what APPLYING a finished table
to a picture needs:

    Color/Luts/Lut3D            the table, with its domain
    Color/Luts/LutInterpolation Tetrahedral (default) | Trilinear
    Color/Luts/LutDomain        internal - the domain arithmetic
    Color/IColorGradingProvider, IColorGrade, ColorGrading
                                the seam ".cube" files come in through

The core must NOT reference CodeBrix.Imaging. The Authoring library does, and its
Internal/ImagingColorGradingProvider is the provider
CodeBrixVideoPlaybackAuthoring.RegisterColorGrading() registers. The core takes
grades as IColorGrade rather than as finished tables because a file holding curves,
or curves that feed a table, would lose accuracy if it were turned into a cube
before the chain is folded.

ONE PIECE OF ARITHMETIC EXISTS TWICE. A provider's grade is folded by Imaging's
LutComposer, but a finished Lut3D is folded by EffectComposer.ApplyLut, because the
core has no Imaging to call. The two must agree to the bit, and so must the two
Lut3D.Sample implementations: the picture an application shows at playback and the
picture the authoring pipeline encodes have to be the same picture.
ColorGradingProviderTests in the Authoring suite compares them exactly. Change one
only together with the other.

The rules below are the composer's, and so Imaging's; they are kept here because
the baked file and the preview both depend on them.

HOW A CHAIN FOLDS. Walk the nodes of the OUTPUT table. Each node starts as the
colour it stands for. For each layer in order, sample THAT layer at ITS OWN size
and over ITS OWN domain - never at the output's - and mix:

    colour += (layerSample(colour) - colour) * (percent / 100)

A layer at 0 per cent is skipped entirely. Order is meaningful.

THE RULES, AND WHY THEY ARE WHAT THEY ARE:

  OUTPUT SIZE   the largest size any APPLIED layer has, floored at 33 and capped
                at 65 (LutComposer.DefaultMinimum/MaximumOutputSize). 33 is the
                ".cube" convention and enough for any smooth grade; 65 is where
                a cube stops buying fidelity and starts costing graphics memory
                (65 cubed is 274,625 nodes, 1.07 MB as an 8-bit atlas). A 129
                node layer therefore composes at 65. LutComposerOptions.OutputSize
                overrides the rule outright.

  OUTPUT DOMAIN 0 to 1, always, unless the caller states another. A layer's OWN
                domain is honoured where it belongs, on the way in to that
                layer's lookup, so a table declaring 0..4 handed an ordinary
                picture uses the bottom quarter of itself - which is what such a
                table means. Propagating that 0..4 to the OUTPUT instead would
                spend three quarters of the output's nodes on input values that
                cannot occur, and leave about eight useful nodes across the range
                that can. Both render paths and FFmpeg's raw video carry 0-to-1
                colour, so 0 to 1 is the right output domain for all of them.
                LutComposer.TryGetChainDomain reports the chain's own domain for
                a caller that deliberately wants to bake wider, and
                LutComposerOptions.OutputDomainMinimum/Maximum take it.

  1-D CHAINS    still compose to a Lut3D. A chain of curves only IS exactly
                per-channel and could be a Lut1D - LutComposer.TryComposeCurves
                returns one - but the default is a cube because that is what the
                shader's atlas samples and what FFmpeg's lut3d filter reads;
                FFmpeg's lut1d is a DIFFERENT filter with a different file, so a
                baked 1-D file would break the authoring command line. The curve
                route is opt-in and documented.

  INTERPOLATION Tetrahedral by default EVERYWHERE - LutComposer, EffectComposer,
                lutbake, the SkSL shader and CpuLutApplier - because it is
                FFmpeg's lut3d default and the grading tools', and because it
                holds the neutral axis exactly. Jeremy's ruling, 2026-08-29: the
                shader's atlas read is tetrahedral by default AND configurable.
                One consumer knob does all of it - SkiaVideoPresenter.
                EffectInterpolation, backed by EffectComposer.Interpolation -
                so the folding, the shader and the processor path can never
                disagree with each other. Lut3D.Sample WITHOUT an interpolation
                argument is still TRILINEAR; that overload is the raw-table
                convenience and every caller inside this repository passes the
                setting explicitly.

  COMBINED FILES A ".cube" stating BOTH LUT_1D_SIZE and LUT_3D_SIZE is Resolve's
                shaper-plus-table arrangement and is ACCEPTED: the curves run
                first and hand their answer to the table, each half keeps its own
                INPUT_RANGE as its domain, and the pair is ONE LutLayer with ONE
                percentage - because the two halves are one artistic step and
                applying each at half strength would be a different picture. The
                rows are read in the order the two sizes were declared.

  THE WRITER    CubeLutFile.Write emits LF endings, UTF-8 with no byte-order
                mark, the invariant culture, and numbers in PLAIN DECIMAL - never
                an exponent, which the format has no form for. The digits are the
                SHORTEST that read back as the very same float (ToString("R")),
                expanded into plain notation by shifting the decimal point when
                the runtime would have chosen an exponent. That is exact rather
                than merely close: F6 would lose a table's sixth decimal and
                anything below it. TITLE is written quoted with quotes and
                control characters stripped; DOMAIN_MIN/DOMAIN_MAX are written
                only when the domain is not the default.

  PERFORMANCE   NOT parallelised, on measurement: a 65-node table through four
                layers is 19.6 ms on the development machine (274,625 nodes,
                1.1 M samples). Composition happens when a chain CHANGES, never
                per frame, so there is nothing to win and a thread pool to
                explain. Flat float arrays and spans throughout; no allocation
                per sample.

THE AUTHORING HOOK is the `lutbake` verb in tools/CodeBrix.VideoPlayback.Tools
(LutBakeCommand.cs). It uses CodeBrix.Imaging's table code, and it writes the file
whose PATH goes to FFmpeg's lut3d filter. See EXTRAS-README.txt.

THE ATLAS READ IN THE SHADER. SkSL has no three-dimensional sampler and no way
to ask for a tetrahedron, so the tetrahedral read is written out by hand in
Rendering/YuvShaderSource.cs: four EXACT node fetches (the cell's black corner,
its white corner, and the two the wedge passes through) and the same six-way
selection on the order of the three fractional parts that Lut3D.Interpolate-
Tetrahedral does in the core. THREE shader variants are compiled and cached, not
one with a uniform branch - plain, lookup-trilinear, lookup-tetrahedral - so each
carries only the fetches it needs (two for trilinear, four for tetrahedral)
instead of the larger of the two, and there is no per-pixel branch at all. The
chain changes rarely and the shaders are cached, so the extra compile is never
measured. The ATLAS FILTER differs with the variant and must: trilinear binds it
LINEAR and leans on the sampler for red and green, tetrahedral binds it NEAREST
because its fetches must be node values and a filter would blend them into
something that is not a node. YuvShaderSource.NeedsFilteredAtlas says which.

CROSS-STAGE EQUIVALENCE, AND ITS MEASURED TOLERANCE. The claim the engine exists
to make is that a grade shown at playback and a grade encoded by the pipeline are
the same grade, and there is a test that measures it:
tests/CodeBrix.VideoPlayback.Authoring.Tests/Luts/LutCrossStageEquivalenceTests.cs bakes an
effective table from two layers with percentages, applies it to the same 64x48
RGB24 frame through FFmpeg's lut3d filter and through CpuLutApplier, and compares
byte for byte. Measured against FFmpeg 7.1.5-0+deb13u1 on this machine:

    worst channel difference   1 level of 255
    mean channel difference    0.490 of a level

and an identity chain round-trips to within 1 level. The pinned bounds are 3 and
0.8, a little above the measurement.

WHAT THAT RESIDUE ACTUALLY IS - diagnosed 2026-08-29, and NOT what it was first
assumed to be. It is ROUNDING, not interpolation. FFmpeg is one level LOW on
about half the differing bytes and one level HIGH on NONE of them, which is the
signature of truncation against round-half-up: FFmpeg's eight-bit lut3d path
truncates the interpolated value, CpuLutApplier rounds half up. The test asserts
that one-directionality (ffmpegHigher <= 2, measured 0) so the diagnosis is
fenced rather than merely written down. Reading the SAME table both ways with
FFmpeg out of the picture entirely differs by a mean of 0.00152 of a level, worst
1 - three hundred times smaller than the rounding gap. So the tetrahedral default
is right because it is what a lookup MEANS to a grading tool and because it holds
the neutral axis, NOT because it repaints a smooth 33-node grade. Where the two
readings genuinely part company is a COARSE table: composing a chain of 17-node
layers into a 33-node one differs by up to 0.019970 (5.1 levels) with a mean of
0.000107. Rounding was left alone: half-up is the
unbiased convention and matching FFmpeg's truncation would make this library
worse to agree with a quirk.

THE SHADER'S OWN NUMBERS (LutShaderInterpolationTests, one effective 33-node
table composed once and read two ways, 48x32 synthetic I420 frame):
    shader vs CpuLutApplier   worst 2, mean 0.2322 tetrahedral / 0.2289 trilinear
    shader vs FFmpeg lut3d    worst 2, mean 0.4167 tetrahedral / 0.4188 trilinear
    Mesa device vs raster     worst 1, mean 0.0035 tetrahedral / 0.0043 trilinear
The first two carry one rounding the product does not - the comparison hands the
other implementation the shader's ALREADY eight-bit conversion output, while the
shader grades the float colour before it is ever quantised - so they are ceilings
on the whole graded pixel rather than a measurement of the read. The third is the
one that could have gone wrong and did not: the tetrahedral variant's manual node
fetches land on the same texels on a real graphics device as on the raster
backend.

FFmpeg is an ORACLE for these tests only; it never enters the product path and
the tests skip themselves when /usr/bin/ffmpeg is absent.

THE ".cube" CORPUS. tests/assets/LUTs holds twenty-three files - twenty-one that
must parse and two under invalid/ that must be refused - and LutCorpusTests walks
all of them, skipping itself when the folder is not in the checkout. Two of them
decide questions the reader had to answer: generated/domain_test_33.cube
declares -0.5..1.5 (honoured) and found/smol-cube/shaper_3d.cube is a combined
shaper-plus-table with two INPUT_RANGE keywords and values up to 13.5 (accepted).


THE MANAGED FRAME-PROCESSING PRIMITIVES, AND HOW FAR THEY ARE FROM FFMPEG
=========================================================================
src/CodeBrix.VideoPlayback/Processing/ holds four primitives - scaler, rotator,
frame-rate resampler, LUT grader - for engines without FFmpeg. The desktop
authoring path keeps its FFmpeg prepare pass by default; these exist so the
same operations can run in-process where FFmpeg is not available. They live in
the CORE package (never Skia) and are PLANE-LEVEL on purpose: the core must not
reference CodeBrix.VideoProcessing.Core, so frames are described by
ReadOnlyPlanarFrame / PlanarFrame - ref structs of spans plus geometry - and a
consumer wraps its own frame type around them at the call site. Sample
conventions match VideoProcessing.Core's VideoFrameData: 10/12-bit = u16
little-endian, value in the low bits, strides in bytes, 4:2:0 chroma rounded up.

Scaler. Separable, two passes, integer arithmetic. ScalingAxis precomputes, per
output sample, a fixed number of (clamped source index, 14-bit weight) taps;
weights are quantised with the rounding error carried from tap to tap, so they
sum to exactly 1 << 14, and an axis that does not change size is one tap of
weight one (exact). The kernels are widened by the factor when shrinking -
FFmpeg's construction - and the geometry is centre-aligned, which is FFmpeg's
for luma and for unspecified chroma siting. The horizontal pass keeps 7
fractional bits and caps the intermediate just under one level above the
ceiling (FFmpeg caps its 15-bit intermediate the same way; without it a Lanczos
overshoot at a hard edge carried into the vertical pass and cost up to 22 levels
of 1023 against FFmpeg). The vertical pass rounds half up and clamps to
[0, max]. 16-bit samples accumulate in long. A PlaneScaler instance owns the
tables for one geometry and no per-call state (the row cache is rented from
ArrayPool per call), so it is shareable across threads; the static Scale keeps
the last four geometries per thread. The row cache maps source row r to slot
r % taps, which is collision-free because one output row's taps always span at
most `taps` consecutive source rows.

Rotator. An affine index map (output (dx, dy) -> source (x, y)) built from the
angle, then the flips applied to that map; rows that come out in order are
whole-row copies, the rest are element moves of 1, 2, 4 or 8 bytes. Flips are
applied first, then the rotation, which is what FFmpeg's hflip/vflip followed
by transpose produce - the tests pin all sixteen combinations byte for byte.
4:2:0 quarter turns refuse odd dimensions (the half-covered chroma edge would
flip sides); 4:2:2 quarter turns would be 4:4:0 and are NotSupported.

Frame rate. Pure timing, no pixels, mirroring FFmpeg's fps filter with its
defaults: slot = round(t * rate) with halves away from zero (AV_ROUND_NEAR_INF),
the first frame's slot is the first output, a frame fills slots up to the next
frame's slot (so the later of two frames in a slot wins), and the last frame
fills up to the slot of the stream end (last pts + duration - FFmpeg's EOF
timestamp). All arithmetic is in Int128 over exact rationals; output n's time is
computed from n, never accumulated. TimeSpan input is accepted but a tick can
tip an exact half (29.97 -> 30 frame 500 is the classic), so the (pts, time
base) overload is the exact one.

LUT grader. Per pixel: YUV code values -> normalised R'G'B' in double (the
VideoFrameConverter constants: Kr/Kb 0.2126/0.0722 and 0.299/0.114, studio
16/219/128/224 scaled by 2^(depth-8), full 0..max with the centre at
2^(depth-1); its fixed-point table is private, so Processing/YuvRgbMatrix.cs
repeats the constants - keep them identical), Lut3D.Sample (domain honoured,
tetrahedral by default as FFmpeg's lut3d), back through the same matrix, round
half up, clamp. Subsampled chroma is upsampled bilinearly (centre-sited 3:1, the
converter's interstitial blend) for the grade, and what goes back down is the
BOX AVERAGE of the grade's change (graded - upsampled) added to the original
sample - so an identity table is exact on in-gamut pictures (pinned by a test
at 4:4:4, 4:2:0 and 4:2:2, 8/10/12-bit) and the grade does not soften chroma
detail it does not touch.

Measured bounds against the host FFmpeg (absolute difference in levels of the
frame's own bit depth; the tests carry the same numbers and bounds just above
them):

  Scaler, 64x48 synthetic plane, default flags plus the kernel
    Bilinear  8-bit  down to 37x29 worst 1 mean 0.047 | up to 101x77 worst 1 mean 0.067
    Lanczos3  8-bit  down          worst 1 mean 0.089 | up           worst 2 mean 0.081
    Bilinear 10-bit  down          worst 1 mean 0.022 | up           worst 1 mean 0.047
    Lanczos3 10-bit  down          worst 1 mean 0.053 | up           worst 7 mean 0.083
    (the 7 is one output column, x = 3, of a two-pixel checker; with FFmpeg's
    +accurate_rnd the 8-bit means drop to 0.004-0.023)
    Identity geometry: byte-identical.
  Frame scaler, whole 4:2:0 frames: luma and chroma both worst 1 (means <= 0.09).
  Rotator: byte-identical to transpose/hflip/vflip, every angle and flip, 8-bit,
    10-bit, RGBA, and whole 10-bit 4:2:0 frames.
  Frame rate: identical output slots (count and position) to fps= for 30->24,
    24->30, 29.97->30, 30->29.97, 60->30, 15->30 and 25->23.976.
  LUT grader vs scale -> gbrp -> lut3d (tetrahedral) -> scale (BT.709 studio,
    accurate_rnd, full chroma; bilinear chroma resampling for 4:2:0):
    4:4:4  8-bit  luma worst 1 mean 0.36-0.41   chroma worst 1 mean 0.16-0.23
    4:4:4 10-bit  luma worst 1 mean 0.32        chroma worst 2 mean 0.39
    4:2:0  8-bit  luma worst 1 mean 0.36        chroma worst 2 mean 0.23
    4:2:0 10-bit  luma worst 1 mean 0.34        chroma worst 8 mean 0.72
    The ~0.4 luma mean is FFmpeg's lut3d truncating where the grader rounds; the
    4:2:0 chroma gap is FFmpeg's bilinear (tent) chroma downsampler against the box average.
    Identity table: exact (0) on in-gamut pictures.

  Testing note. Every FFmpeg-oracle test class under tests/.../Processing/ is in
  the "FFmpeg oracle processes" collection (DisableParallelization = true).
  Spawning several dozen FFmpeg children in parallel with HttpMediaSourceTests'
  in-process HttpListener servers made HttpListener.Close throw "Address already
  in use" intermittently (about one Release run in four); serialising the oracle
  classes removed it (ten clean runs in a row). Keep new oracle classes in that
  collection.


THE STREAMABLE-PROFILE RULES, AND WHY THEY MOVED
================================================
Added 2026-08-29. The eight rules that decide whether a file is a "CodeBrix Video"
file rather than merely a WebM one used to live inside
tools/CodeBrix.VideoPlayback.Tools/CbvInfoCommand.cs, as a local function that
printed as it went. Nothing but a shell script could reach them, and the corpus
generator really did reach them that way: it started `dotnet`, ran the cbvinfo
verb as a child process, and PARSED WHAT IT PRINTED.

They are now CodeBrix.VideoPlayback.Containers.StreamableProfile - additive, in
the core, with no behaviour change at all:

  StreamableProfile.EvaluateFile(path)                   open, walk, judge
  StreamableProfile.Evaluate(reader, outOfOrderPackets)  judge a reader you hold
  StreamableProfile.CountOutOfOrderPackets(reader)       the packet walk on its own
  StreamableProfileReport   Rules / Failed / Warnings / Passes / Verdict /
                            FailedRules() / ToString()
  StreamableProfileRule     Rule / Detail / Outcome / Passed / Tag / ToString()
  StreamableProfileOutcome  Pass | Warn | Fail

WHAT DID NOT CHANGE, ON PURPOSE. StreamableProfileReport.ToString() renders the
heading, the indented rule lines, the blank line and the "result      ..." line
exactly as cbvinfo printed them, and cbvinfo now prints that string. The verb's
output text and its exit codes are byte for byte what they were, which is what
lets the committed manifest's recorded rule lines stand.

WHAT IT BOUGHT. The authoring library validates every file it writes with the same
code the tool prints; the corpus generator no longer spawns a process, no longer
needs the tools project to have been BUILT, and no longer parses console output;
and the rules are now testable as functions (StreamableProfileTests).

MediaContainers.Open moved for the same reason. The "sniff four bytes and pick a
reader" step existed in three places - the session, cbvinfo and cbvdecode - and is
now one public method in the core that all three, and the authoring library, call.


THE MANAGED WEBM / MATROSKA MUXER, AND WHY IT IS LAID OUT THE WAY IT IS
=======================================================================
Containers/Matroska/MatroskaMuxer.cs (public), with MatroskaClusterWriter (the
first pass), MatroskaBlockSources (one source per track, read one ahead),
MatroskaMuxTrack and MatroskaLanguageCodes (all internal), and
Containers/Ebml/EbmlWriter.cs (internal, bottom-up element building). It exists so
that Mode1 can be authored where FFmpeg cannot run. The decisions:

TWO PASSES, CUES IN FRONT, NO VOID. The first pass interleaves the tracks and
writes the clusters back to back into "<output>.pass1.tmp", recording each
cluster's offset and length and, for every block that is indexed, its cluster
and its offset inside that cluster's payload. A cluster's bytes depend on nothing
outside it - every position in it is relative - so it is copied into the final
file unchanged. The second pass builds Info, Tracks and Chapters (all known by
then, including the duration and the video's DefaultDuration, which are only
known at the end of the streams), then the Cues. With the Cues in front, every
cluster position depends on the Cues' own size; the loop starts at size zero
and rebuilds until the size stops changing - positions only grow, so the size
only grows, so it settles (in practice in two or three rounds). The SeekHead's
positions are written at a FIXED eight bytes, so its size never depends on the
values in it. The Segment size is written at eight bytes too. The result is one
forward write with every size exact and no Void padding to reserve or to
re-patch. Nothing random and no date is written (UIDs are the track and
chapter numbers), so the same inputs give the same bytes - a test pins that.

CAPTION LAYOUT IS FFMPEG'S, ON PURPOSE. The family's readers and the profile
checker were written against FFmpeg's output, and FFmpeg writes WebVTT in both
webm and matroska documents as D_WEBVTT/SUBTITLES (D_WEBVTT/CAPTIONS for a
hearing-impaired track), each cue a BlockGroup of Block + BlockDuration whose
payload is "identifier LF settings LF text", both header lines always present.
S_TEXT/WEBVTT with BlockAdditions is the other dialect; FFmpeg cannot read it
(see tests/assets/ASSETS.txt), so it is not written. A test compares the caption
blocks byte for byte with av1-opus-captions-chapters.mkv. The one addition is
FlagHearingImpaired on a hearing-impaired track: FFmpeg's WebM writer leaves it
out (it is not in the WebM element list). KEPT on purpose, by ruling: a reader
that looks for the flag rather than the codec identifier sees it, and a strict
WebM validator that objects to it is judged the smaller cost. The reader was
fixed at the same time to take D_WEBVTT/CAPTIONS itself as hearing-impaired
(MatroskaReader, the caption-track branch, fenced with a comment), so an
FFmpeg-written WebM captions track - identifier only, no flag - reads right too.

AV1 BLOCKS ARE FFMPEG'S TOO. Temporal delimiters, padding, redundant frame
headers and tile lists are taken out of every temporal unit, as the AV1 mapping
asks. A test compares the twelve video blocks byte for byte with av1-opus.webm.
The av1C is Av1Bitstream.BuildCodecConfigurationRecord over the first frame's
sequence header, the same synthesis the .cbv muxer uses.

THE CLUSTER RULE. A new cluster at every video key frame, so every video cue
points at a cluster that STARTS with its key frame and a seek lands on exactly
that frame; the one exception is that audio stamped before the first video frame
shares the first frame's cluster rather than sitting alone in one (a seek to the
start would otherwise skip it). Also a new cluster at whatever block comes next
once a cluster spans MaximumClusterMilliseconds (5 s) or holds
MaximumClusterBytes (5 MiB) - the WebM guidelines' numbers - and, hard, before a
block's 16-bit relative timestamp would overflow. Blocks at the same millisecond
are ordered video, audio, captions. FFmpeg's rule is different (it can split at
an audio packet and keeps several key frames in one cluster); nothing in the
readers or the profile depends on either. KEPT by ruling over FFmpeg's
"several GOPs per cluster": seek precision is worth the extra clusters a very
short key-frame interval makes.

OPUS: CODECDELAY, SEEKPREROLL, TIMESTAMPS. CodecDelay is the OpusHead pre-skip
in nanoseconds (312 samples = 6.5 ms), SeekPreRoll is 80 ms, the values the
Opus-in-Matroska mapping gives. Block timestamps are on the stream's OWN
timeline - the first packet at zero with the pre-skip still in, exactly as
OggAudioStream reports them from the granule positions - because the mapping
says CodecDelay is subtracted from every block timestamp by the reader, and
this library's session does exactly that (audioClockCorrection). They are
rounded to whole milliseconds, which makes them 0, 20, 40 ms where FFmpeg's
own rounding gives 0, 21, 41 ms. The Ogg stream's end trim goes on the last
block as DiscardPadding, which the session already turns into the track's
trailing trim.

DEFAULTDURATION is the AVERAGE step between IVF timestamps, computed in the time
base's own units before rounding, so an IVF with a millisecond time base (steps
of 33 and 34) still declares 33.333 ms for a 30-per-second stream.

THE TITLE FALLS BACK TO THE CHAPTER FILE'S. FFmpeg's Mode1 pass names the chapter
file as its metadata source (-map_metadata), so the file-level "title=" line of
an .ffmeta became the WebM file's Info/Title. The muxer does the same when
MatroskaAuthoringRequest.Title is null (FfMetadataChapters.ReadGlobalTitle,
internal - the public chapter reader has no file-level keys); an empty Title
writes none. Nothing else of the file-level block (artist=, ...) is carried: the
muxer writes no Tags.


MASTER FILES (MODE3): THE DECISIONS AND THE MEASUREMENTS
=========================================================
What a master file IS is written in CBV-FORMAT.txt, section 6. What is worth
knowing when changing the code around it:

THE VERSION STAMP IS THE LOWEST THAT DESCRIBES THE FILE. CbvFormat.Version
stays 0 and is what every Mode2 file is still stamped with, byte for byte;
CbvMuxer.RequiredVersion() returns 1 only when a track has the alpha-plane flags
or the codec "flac". That keeps every existing .cbv - and every new Mode2 one -
playable on an older reader, and makes an older reader refuse only the files it
genuinely cannot play. CbvFormat.HighestReadableVersion is what the reader
accepts.

LOCK STEP IS CHECKED THREE TIMES. The authoring library compares the key-frame
lists of the two streams it encoded, read from the AV1 bitstream exactly as the
muxer reads them, before muxing (Internal/InProcessAuthoring); the muxer compares
the two tracks' chunks in Complete() before it writes a byte (Containers/Cbv/
CbvAlphaLockStep); and the reader compares them again from the index when it
opens a file. The session can therefore pair frames by timestamp and treat a
mismatch as a corrupt-file edge case: an alpha frame older than its picture is
released, a newer one waits, and a picture with none is shown without one.

THE SESSION NEVER SKIPS THE ALPHA TRACK AHEAD. When the picture falls behind and
skips to its next key frame, the alpha decoder simply keeps decoding in order
and the stale alpha frames are released at pairing. A monochrome plane decodes
cheaply, and its reference frames are never broken. It is flushed only on a
seek, where the reader has backed up to the first chunk at the key frame's
timestamp so both tracks restart on the same key frame.

THE CPU PATH GRADES BEFORE IT PREMULTIPLIES. A grade applied to premultiplied
colour darkens soft edges, so the presenter converts, applies the lookup table,
and only then calls VideoFrameConverter.PremultiplyByAlpha. A frame without an
alpha plane takes exactly the code path it always took.

MASTER AUTHORING IS IN PROCESS, ON ANY ENGINE. The source is decoded through
VideoProcessors.TryGetCurrent - the desktop ffmpeg engine
(CodeBrixVideoProcessing.Processor) when nothing is registered, never registered
from the library - and encoded by CodeBrix.VideoEncoding.Av1 (picture and alpha)
and CodeBrix.Audio.FlacWriter (sound). Everything but the optional prepare pass
goes through the Core contract (Analyse, OpenVideo, OpenAudio); the ffprobe
survey of subtitle streams and chapters, and the ffprobe pixel-format check
that can only ADD alpha to the engine's own HasAlpha, run only on the ffmpeg
engine. The tool check for the master flavour is "an engine is there" - a
registered non-ffmpeg engine, or ffmpeg + ffprobe for the desktop one - and
asks the installed ffmpeg for no encoder.

THE PREPARE PASS RULE. The engine delivers stored, unscaled, ungraded frames, so
FrameSize (not Source), FrameRate (above 0, either mode), a non-empty grade and
AutoRotate on a source whose engine-reported rotation is not 0 each need ffmpeg:
one command writes FFV1 (yuva420p with alpha, yuv420p without) in Matroska
through the bespoke flavour's own filter chain, and the in-process passes read
that. Nothing else triggers it. With any other engine the same settings are
served IN PROCESS (Internal/ManagedFrameShaping.cs + ShapedVideoFrameSource.cs):
the shaping is an IVideoFrameSource wrapped round the engine's own decode, in
the prepare pass's order - rotate (ffmpeg turns while decoding), scale, fps,
lut3d - and the alpha pass wraps its own decode with the same shaping minus the
grade, so lock step is kept by determinism, not by sharing frames. The source
reads one frame ahead (a frame-rate decision needs the next timestamp); output n
is stamped FrameRate.TimestampOf(n), the engine contract's own stamp, so the
frames equal what the ffmpeg engine reads back from the prepare pass's
intermediate. Both FrameRateModes are the fps filter on BOTH paths: ffmpeg's
output-side -r (what Encoder mode used to render) was measured keeping OTHER
frames than fps= when it halves a rate (and padding two at the end), so Encoder
mode now renders fps= at the end of the chain instead, and the two paths pick
the same frames. The prepare pass's scale also carries
accurate_rnd+full_chroma_int, closer to what the managed scaler is measured
against; the encoding passes' scale flags are the request's own. The dry run cannot see a
rotation; the result's Commands can. The managed-versus-ffmpeg bounds are in
tests/CodeBrix.VideoPlayback.Authoring.Tests/ManagedVersusFFmpegShapingTests.cs,
measured over SyntheticClip pixels served by a test engine that never registers
itself (InProcessAuthoring.EngineOverride is the seam).

A TEST-CLIP TRAP WORTH KNOWING. Tagging a rawvideo input's colour with OUTPUT-side
-colorspace / -color_primaries / -color_trc / -color_range made ffmpeg 7.1
negotiate a conversion from the untagged input and write a different picture.
SyntheticClip tags with -vf setparams=... instead, which only labels frames.

TEN-BIT MASTERS. Video.BitDepth = 10 (master only - Validate refuses it on the
other flavours, RequireBitDepthSupport on an engine without
HighBitDepthFrameSource). Everything in the in-process passes is byte-width
aware: CropI420 / CropPlane take BYTES, TransparentPixelFill has a
bytesPerSample argument, the opaque plane is 1023 little-endian, and an engine
that hands 8-bit frames to a 10-bit request is widened by WidenTo (picture
value << 2 so studio levels stay studio levels; alpha bit-replicated so 255
stays fully opaque at 1023). The prepare pass writes yuv(a)420p10le. Nothing in
the container changed: the depth rides in the AV1 sequence header.

THE ALPHA PASS USES REALTIME USAGE, AND THAT WAS MEASURED. In the encoder's
good-quality usage every FORCED key frame comes out followed by a second key
frame on the next frame (the "N+1 rule", measured first through FFmpeg 7.1.5 with
libaom and documented by the AV1 package); realtime usage places exactly the
forced key frames. So the picture is encoded in good-quality usage with its own
key-frame interval, its key frames are read back from its bitstream - N+1 ones
included - and the alpha plane is encoded in realtime usage with automatic key
frames OFF and exactly those frames forced. Two lock-step encoders in the same
usage would also agree, but the alpha plane would then have to give up the
picture's good-quality settings or the picture its interval; this way neither
does.

TWO DECODES PER MASTER WITH ALPHA. The alpha pass needs the picture's key
frames, which good-quality usage only reveals some frames after they are
submitted, so the alpha plane is encoded AFTER the picture from a second decode
of the same input rather than buffered. A source with no alpha channel and
Alpha = Include gets a fully opaque plane made without decoding anything.

THE RATE FACTOR MEANS WHAT IT ALWAYS MEANT. ConstantRateFactor (0..63) is
handed to the encoder as libaom's cq-level through the pass-through codec option
"cq-level", exactly what ffmpeg's -crf does for libaom; the request's Core
quality level is set to the nearest 0..51 equivalent so the rate mode is
constant quality. Speed is cpu-used = min(8, SpeedPreset).

THE IVF TIME BASE IS ONE FRAME. The muxer takes an IVF's time base as the
track's frame duration, so the in-process passes write their IVFs with
IvfWriter's explicit time-base constructor - FrameRate.Denominator /
FrameRate.Numerator, frame index as the timestamp - which is the shape ffmpeg's
own IVF output has always had. (An IvfWriter left on its default tick time base
would give the track a one-tick frame duration.)

THE SOUND IS FLAC PACKETS FROM THE ENCODER. CodeBrix.Audio.FlacWriter's
FlacPacketEncoder hands over one FLAC frame per packet and a stream header that
is "fLaC" + STREAMINFO (first, 34 bytes) + VORBIS_COMMENT with the last-block
flag on the last - Matroska's A_FLAC codec-private convention - which the run
checks (InProcessAuthoring.DescribeFlacCodecPrivateProblem) before storing it,
totals included. A 16-bit source round-trips bit for bit; a test proves it
against ffmpeg's own decode of the source.

THE TRANSPARENT-PIXEL FILL. Fully transparent pixels (A == 0) take the colour of
the nearest pixel with A > 0: a multi-source breadth-first flood from every A > 0
pixel over the 8-neighbourhood in a fixed neighbour order (chessboard distance;
ties go to whichever source arrived first, so the output is deterministic),
luma copied from the source pixel, and a chroma sample rewritten only when all
the luma pixels of its 2x2 block are A == 0, from the chroma sample covering the
source pixel of the block's top-left luma. Partly transparent pixels and the
alpha plane are never touched. Linear in pixels; a frame with no A == 0 pixel,
or no A > 0 pixel, is left alone. Internal/TransparentPixelFill.cs;
Video.FillTransparentPixels turns it off.

ODD SIZES ARE CROPPED, NOT SCALED. The AV1 package refuses odd I420 sizes, so an
in-process run crops the last column and/or row (views over the decoded planes,
no copy unless the edge fill needs one) in the picture AND the alpha pass, and
notes exactly what was cropped (InProcessAuthoring.DescribeCrop); the settings
line says "size WxH cropped-from WxH". The prepare pass is deliberately NOT asked
to scale to even: its FrameSize forms already produce even sizes, and for a
rotation-, rate- or grade-only prepare pass a whole-picture resample to lose one
row or column would be the worse trade. One rule, applied in one place, on every
engine. A 1-pixel-wide or -high picture is refused.

AN RGB SOURCE IS CONVERTED BY THE ENGINE; THE MATRIX IS A CONTRACT CHECK. The
engine contract says VideoSourceInfo.ColorMatrix names the matrix of the
DELIVERED samples. The ffmpeg engine delivers an RGB source (PNG, qtrle, FFV1
bgra / bgr0 ...) as I420 (+ alpha) through an explicit
scale=out_color_matrix=bt709 and reports Bt709, so an RGB source authors in
process with no prepare pass and the AV1 sequence header - hence the file - says
BT.709. (Older engine builds reported the SOURCE's RGB matrix for that YUV
delivery, and such sources were refused with advice to convert to YUV first;
that advice is gone.) InProcessAuthoring.RequireYuvMatrix, called by
EncodeVideo - the one door every in-process picture pass (master, bespoke,
WebM profile) goes through - stays as the contract check: an engine reporting
the RGB (identity) matrix for the I420 samples it delivers misdescribes its
delivery, the AV1 encoder would refuse the tag and any other tag would be a
guess, so the run is refused with a message naming the engine and saying it
must report the matrix of the samples it delivers. The Android engine reports
Rgb only for RGBA delivery, which the authoring passes never ask for. Fenced by
RgbSourceInProcessAuthoringTests (real ffmpeg engine, RGBA and RGB sources, the
colours round-tripped) and the SyntheticEngine contract-guard test there.

BESPOKE (MODE2) CAN BE AUTHORED IN PROCESS TOO. AuthoringVideoEncoder.Av1Package
always takes the in-process path: the master flavour's colour pass without alpha
and without the fill, the sound through CodeBrix.Audio.Vorbis's OggVorbisEncoder
into the same temporary Ogg file the muxer has always taken, then the same mux
(captions and chapters unchanged). LibSvtAv1 and LibAomAv1 keep the ffmpeg
command lines - byte for byte - when the ffmpeg engine is the one in use and
can be run, and FALL BACK to the in-process path with a note otherwise (a
registered non-ffmpeg engine, i.e. Android; or no ffmpeg). The dry run judges
from the registered engine alone; a real run also runs the tool check. Tests
force either answer through InProcessAuthoring.FFmpegPathAvailableOverride, an
AsyncLocal so a test's choice never reaches another test. Vorbis settings mean
what the libvorbis command line made of them: VorbisQuality q -> quality q / 10,
otherwise BitrateKilobitsPerSecond -> the nominal bit rate. One difference
remains: ffmpeg's libvorbis wrapper switches the encoder's bit-rate MANAGEMENT
off (average bit rate by estimate) when only a bit rate is given, and the
Vorbis package keeps it on; both average to the nominal rate.

WEBM-PROFILE (MODE1) CAN BE AUTHORED IN PROCESS TOO, AND WHY IT EXISTS. ffmpeg
does not exist on Android, and the family's goal is every CodeBrix Video mode
authored on every platform. With the managed WebM muxer in the core
(MatroskaMuxer - see THE MANAGED WEBM / MATROSKA MUXER) the last ffmpeg-only
step of Mode1 is gone, so the WebM-profile flavour takes the bespoke flavour's
rule exactly: Av1Package always in process; LibSvtAv1 / LibAomAv1 keep the ONE
ffmpeg pass byte for byte when the ffmpeg engine is usable (the corpus command
equivalence test pins it) and fall back with a note otherwise. Passes: [prepare]
-> the bespoke in-process video pass (same crop rule, same CRF / cpu-used / keyint
mapping) -> Opus -> MatroskaMuxer.Write. The dry run lists video, audio and a
"mux pass" whose settings line starts "mux webm"; result.MatroskaMux carries the
muxer's own summary (Mux stays the .cbv one - its type was not widened), and
result.Profile IS the muxer's ProfileReport (EvaluateProfile = ValidateProfile),
so the file is judged once.

  OPUS ENCODER: CodeBrix.Audio.Opus, for its encoder only, and nothing in this
  library ever calls CodeBrixAudioOpus.Register() (tests assert it stays
  unregistered). The package's public packet encoder (OpusPacketEncoder) is
  used: samples go in, bare Opus packets come out and become
  MatroskaAudioPacket values directly - drained after every chunk and after
  Finish - with no Ogg and no file on disk (there is no temporary ".audio.opus"
  any more). Its IdentificationHeader is checked against the OpusHead built
  here from its pre-skip before it becomes the track's codec-private data, and
  its TrailingTrimSamples becomes the muxer's trailing trim. Mono and stereo
  only (channel mapping family 0); more channels are refused in process, where
  libopus through ffmpeg would code surround.

  OPUS TIMING: packets are timed on the stream's OWN timeline, exactly as the
  Ogg granule positions count it - the first packet at ZERO, the encoder's
  pre-skip still in - and the pre-skip is stated separately, as the track's
  CodecDelay, which the muxer derives from the OpusHead. That is the Opus-in-
  Matroska mapping and what the session's audio clock correction undoes. The
  encoder's tail padding (its last frame is padded to 20 ms) goes in as
  TrailingTrimSamples, which the muxer writes as the last block's
  DiscardPadding. The run refuses a stream whose first packet is not at zero.
  The OpusHead is BUILT here (InProcessAuthoring.BuildOpusHead: version 1, the
  channel count, the encoder's pre-skip, input rate 48000, gain 0, mapping
  family 0) and must equal, byte for byte, the encoder's IdentificationHeader;
  a test pins that the built
  header is byte-identical to the one in the ffmpeg-made opus-audio.ogg fixture.

  BITRATE MAPPING: BitrateKilobitsPerSecond * 1000 as the Opus target bit rate
  of the whole stream, variable bit rate, complexity 10, general-audio
  application - libopus's own defaults, which ffmpeg's -b:a leaves alone. The
  package also fixes the signal hint to MUSIC, where libopus decides for itself;
  the same rate is not the same bytes, and nothing claims it is. Opus codes at
  48000 Hz, so the sound is decoded at 48000 Hz whatever SampleRateHz says (a
  note says so when it says something else).

  WHAT DIFFERS FROM THE FFMPEG PASS, AND IS SAID: CopySourceMetadata has no
  in-process meaning (nothing of the source's metadata is copied; the title
  comes from the chapter file's file-level title=, the same thing ffmpeg's
  -map_metadata does with a chapter file); SelectStreamsExplicitly = false has
  none either (the engine reads the first video and the first audio stream).
  Both are noted when set that way. Chapter-title translations and the
  hearing-impaired flag SURVIVE in process, so the ffmpeg pass's two "DROPPED"
  notes are not added. Audio.Language / Audio.Name / Video.TrackName ARE written
  in process - the ffmpeg pass's command line names none of them.

  MODE1 IS WEBM(OPUS): Vorbis in a WebM document is refused in process. A
  Matroska document (Container = Matroska) keeps what the ffmpeg path allows
  there - Opus or Vorbis, Vorbis through the bespoke in-process Vorbis pass into
  an Ogg file the muxer reads.


ONE SET OF FLAVOUR RULES, TWO WAYS IN (FILE-FED AND LIVE)
=========================================================
The in-process passes are PUSH-FED classes in Internal/, and both entry points
drive the same ones:
  ColourPassEncoder   the picture: even crop, 10-bit widening, transparent-pixel
                      fill, cq-level / key-frame interval / colour tags, one
                      packet per frame in order (through Av1PacketSink)
  AlphaPassEncoder    the alpha plane: monochrome, full range, real-time usage,
                      key frames forced onto the picture's (lock step checked by
                      InProcessAuthoring.RequireLockStep)
  OpusPassEncoder / VorbisPassEncoder / FlacPassEncoder   the three sounds, with
                      the OpusHead and FLAC STREAMINFO checks
  AuthoringRules      every refusal judged from the request (Validate, the Mode1
                      sound refusals), the alpha decision and the shared notes
  FlavourMuxing       the bespoke, master and Matroska muxer calls
The file-fed loops in InProcessAuthoring (EncodeVideo, EncodeAlpha, EncodeAudio,
EncodeVorbis, EncodeOpus) read the engine's source and push into them; CbvAuthor
orchestrates. The live writer (Live/LiveAuthoringWriter) maps its request onto a
VideoAuthoringRequest (SourcePath = "live frames"), runs AuthoringRules.Validate
with fromSourceFile = false, and pushes the caller's frames and samples into the
same classes. A rule changed in one of them changes both ways in.

CHECKING THAT A CHANGE KEEPS THE OUTPUT. The in-process passes are
deterministic on one machine (two runs of one build give the same bytes), so a
change to these classes that is meant to keep the output is checked byte for
byte: author the same set of files - Mode1 Opus and Matroska-Vorbis, Mode2 with
and without a prepare pass, Mode3 with alpha, opaque, 10-bit, excluded and no
alpha - with a small driver built against the code before (git archive HEAD)
and after, and compare the files, the settings lines and the notes.

THE LIVE WRITER'S MOVING PARTS:
  * LiveRecording        the recording file (key=value text, written whole to
                         .tmp and moved) and the intermediates' names; it is
                         also how the writer takes its own copy of the request
                         (save, load back).
  * LivePacketJournal    Opus and FLAC packets, length-prefixed and CRC-32'd
                         per record (EbmlCrc32), flushed per packet; read back
                         to the first record that is not whole. Mode1 and Mode3
                         are muxed from the journal with the SAME packet inputs
                         (MatroskaPacketAudioInput / CbvPacketAudioInput) the
                         file-fed passes hold in memory. Vorbis keeps the Ogg file
                         OggVorbisEncoder writes, as the file-fed pass does.
  * LiveIntermediateRepair  IVF: frames kept while timestamp == index, the size
                         fits and Av1Bitstream.ReadUnits parses, then the count
                         is patched; Ogg: pages kept while the capture pattern
                         and checksum hold. A recovered FLAC header is the
                         journal's placeholder with STREAMINFO's total sample
                         count set from the whole packets (MD5 left zero =
                         unknown), then checked like any other.
  * RealTimeMeter        the processing-time account; LiveAuthoringWriter.
                         ClockOverride (AsyncLocal) is the test seam that makes
                         LiveRealTimeTests exact.
  * The intermediates are opened FileShare.Read in live mode (FileShare.None on
    the file-fed path, unchanged), so the tests simulate a crash by copying the
    files mid-recording (LiveTestMedia.SnapshotAsIfCrashed).
  * Finish deletes the recording file BEFORE the intermediates, so a crash in
    between can leave stray intermediates but never a recording file that would
    be "recovered" over a finished output.

THE EXTERNAL-TOOLS FACET, AND THE ONE FILE THAT SPEAKS FFMPEG
=============================================================
Authoring depends on CodeBrix.VideoProcessing.Core and on no other member of that
family. It still drives ffmpeg - the WebM-profile and bespoke command lines, the
optional prepare pass of the in-process paths - but it does so through Core's
EXTERNAL-TOOLS FACET (namespace CodeBrix.VideoProcessing.Core.Tools):

  * THE ENGINE IS THE REGISTERED ONE, AND ONLY THAT ONE.
    InProcessAuthoring.ResolveEngine returns the test seam's engine
    (EngineOverride) or VideoProcessors.TryGetCurrent - and throws
    VideoAuthoringException(InProcessAuthoring.NoEngineRegistered) otherwise.
    Every entry point resolves it first: CbvAuthor.Write and RenderCommands in
    every flavour, the tool check, VideoExporter.Run / DryRun. There used to be
    a fallback to CodeBrixVideoProcessing.Processor; it went with the package
    reference. NothingRegisteredOverride is the second test seam: it makes the
    flow behave as if the registry were empty, because the registry cannot take
    an engine back out and the test assembly registers the ffmpeg engine in an
    assembly fixture (FFmpegEngineRegistration.cs).

  * "IS THIS THE FFMPEG ENGINE" IS A CAPABILITY, NOT A TYPE TEST.
    InProcessAuthoring.IsFFmpegEngine = engine.TryGetExternalTools(out _) (the
    engine reports VideoProcessorCapabilities.ExternalTools AND implements
    IExternalToolHost with tools). It decides the dry run's path, the prepare
    pass versus the managed shaping, and whether the survey's chapter count is
    trusted. "Can the ffmpeg path run" adds the tool check:
    tools.Locate("ffmpeg").Found && tools.Locate("ffprobe").Found
    (AuthoringTools.TryVerify(engine, ...)), asked only by a real run - the
    dry-run / fallback rule and its notes are word for word what they were.

  * Internal/FFmpegVocabulary.cs IS THE ONLY FILE THAT KNOWS FFMPEG'S COMMAND LINE.
    It replaced Internal/AuthoringCommandFactory.cs (renamed and widened). It
    composes every line with ExternalToolArguments - paths with AddPath (one pair
    of double quotes, Core's rule R3), every other token verbatim (R1), the
    -metadata values escaped by Authoring itself exactly as the ported builder
    did - in the builder's ORDER (input options, -i "path", -map_metadata after
    the chapter input; then the output's options; then "path" -y), so every
    line is BYTE-IDENTICAL to what FFMpegArguments rendered: the corpus manifest
    and CorpusCommandEquivalenceTests are the fence, plus the full-line pins in
    CbvAuthorTests. It also owns: Run (tools.Run with OnStandardErrorLine
    parsing "time=HH:MM:SS.ss" into whole, monotonic AuthoringProgress percents
    against SourceDuration and 100 at the end, KillGracePeriod = Zero, a
    non-zero exit -> VideoAuthoringException with DescribePassFailure's wording
    + the exit code + the last ErrorTailLines lines of the error stream, an
    "Unknown encoder" line feeding the explanation); the libsvtav1 ->
    libaom-av1 rewrite (the port's Av1EncoderFallback reproduced on the output
    tokens: codec swapped, numeric -preset -> -cpu-used capped at 8,
    -svtav1-params dropped, -b:v 0 after -crf unless a video bit rate is set),
    applied only when request.AllowAv1EncoderFallback is on and the build's
    encoder list (ffmpeg -hide_banner -encoders, parsed with the port's regex)
    lacks libsvtav1 but has libaom-av1; the recorded command = the line that
    ran. A path Core refuses (a double quote in it, or a trailing backslash) is
    a VideoAuthoringException naming the path, at composition.

  * TOOL LOCATION IS THE ENGINE'S. Authoring never reads GlobalFFOptions; the
    ffmpeg engine does (BinaryFolder, live), so the tool-check message still
    tells callers to use GlobalFFOptions.Configure(o => o.BinaryFolder = ...)
    and quotes the engine's ExternalTool.LookedIn. The package's GLOBAL
    AllowAv1EncoderFallback no longer reaches Authoring (documented on the
    request and in the AGENT-README).

  * THE SOURCE SURVEY IS engine.Analyse. MediaInfo.SubtitleStreams and .Chapters
    (and PrimaryVideo.PixelFormatName for the alpha decision) replace the old
    FFProbe.Analyse call, on every engine. An engine without external tools
    (Android's MediaExtractor) reports subtitle streams but never chapters, so
    its empty chapter list is not trusted: the run notes that chapters were not
    checked.

  * TESTS WITHOUT FFMPEG. SyntheticEngine takes an optional FakeExternalTools
    (found / not found, LookedIn, the encoder listing, scripted error-stream
    lines and exit code, every run recorded); FFmpegVocabularyTests and
    AuthoringToolsTests use it for the decision, the progress parse, the
    fallback rewrite, the recorded line, the failure message, the tool-check
    wording and the nothing-registered refusals.


BENCHMARKS
==========
Measured 2026-08-28 on a 12th Gen Intel Core i7-12850HX (24 threads), LMDE 7,
.NET 10.0.400, Release, 20 warm-up plus 200 timed iterations:

  CPU colour conversion, 1080p 8-bit 4:2:0 BT.709 limited range to BGRA32
      Vector256 (the default here)   3.006 ms/frame     332.7 frames per second
      Vector128 only                 3.55  ms/frame     282   frames per second
      scalar fallback               22.42  ms/frame      44.6 frames per second

  Uncompressed decode through the whole container and pool path, 64x36 4:2:0
      0.037 ms/frame mean over 60 frames (cbvdecode on tests/assets/raw-synthetic.cbv)

The converter benchmark lives in VideoFrameConverterTests and prints its own
numbers; re-run it with CODEBRIX_VIDEOPLAYBACK_RUN_BENCHMARKS=1 rather than
trusting these.


ASSET REGENERATION
==================
tests/assets holds the golden corpus. Two scripts rebuild it:

  generate-assets.sh       needs FFmpeg and mkvmerge. Rebuilds every .webm, .mkv,
                           .ivf and .ogg file, their ffprobe oracles, and
                           ASSETS.txt.
  generate-cbv-assets.sh   needs only the .NET SDK. Rebuilds the .cbv samples
                           through this repository's own muxer. Their sound is
                           always Vorbis - cbvmux refuses an Ogg Opus, because a
                           bespoke .cbv has to play with the core package and a
                           video decoder and nothing else.

The two master (Mode3) fixtures, av1-alpha-flac.cbvmaster and av1-flac.cbvmaster,
are made by the authoring library itself, from synthetic sources:

  dotnet run --project tools/CodeBrix.VideoPlayback.AssetAuthoring -c Release -- --master-fixtures

ASSETS.txt records how and what. Like every encoder-made file they are not
byte-reproducible across encoder builds.

The FFmpeg-produced files are NOT byte-reproducible (FFmpeg picks random track
UIDs and Ogg serial numbers); the mkvmerge ones are. ASSETS.txt records the
SHA-256 of what is committed. Regenerating them changes the bytes, so do not do
it casually - the committed files are the oracle.


THE SAMPLE-VIDEO CORPUS, AND THE RULE ABOUT REGENERATING IT
===========================================================
tests/assets/authoring is the OTHER corpus: twenty-four files of real video, in
four container profiles, derived from two Public-Domain phone clips. It is not an
oracle and no byte-level assertion is made against it; it exists so that a player,
a sample or a measurement has something to open that looks like the video people
actually have.

    MKV/              six off-the-shelf Matroska files, AV1 + Opus, cues at the end
    WebM/             the same six as WebM
    CodeBrix-Mode1/   the same six as WebM-profile .cbv - cues at the FRONT
    CodeBrix-Mode2/   six BESPOKE .cbv files, AV1 + Vorbis, index-first

THE RULE. EVERY FILE HERE IS BUILT THROUGH THE AUTHORING LIBRARY - the generator
asks the library for each command line and the registered ffmpeg engine
(CodeBrix.VideoProcessing, registered by the tool at start-up) runs the host's
ffmpeg through its external-tools facet - and MANIFEST.txt records the line that really produced each file.
A FOLDER IS RE-ENCODED WHEN THE COMMANDS THAT MAKE IT CHANGE, AND LEFT ALONE WHEN
THEY DO NOT. As things stand:

    MKV, WebM, CodeBrix-Mode1   the eighteen ffmpeg-muxed files, REBUILT on
                                2026-09-02, when the `-map_chapters` token became
                                unconditional and every WebM-profile command line
                                therefore changed (see the last note in this file)
    CodeBrix-Mode2              the six bespoke files, standing since 2026-08-29;
                                its two passes did not change on 2026-09-02, so
                                there was nothing to re-encode

There is a test that keeps this honest: CorpusCommandEquivalenceTests in
tests/CodeBrix.VideoPlayback.Authoring.Tests compares the committed manifest's
command lines with what the library renders today, for the three ffmpeg-muxed
folders. Mode2 is not compared - its second half is muxed by managed code and it
was authored by this library from the start. If that test ever fails, the folder
it names has to be rebuilt - which is a decision, taken deliberately, not
something to slip into a commit.

Regenerating one folder no longer leaves the manifest half stale. `--only <folder>`
re-encodes that folder and REWRITES THE WHOLE MANIFEST: every other folder is read
back and re-verified rather than re-encoded, its command line is re-derived from
the plan (which is where it came from in the first place), and its encode time is
carried over from the previous manifest. So MANIFEST.txt always describes all
twenty-four files, and it always describes them as they are on disk now.

Mode2 files cannot be probed with ffprobe - a CBVF file is not a container ffmpeg
has ever heard of - so the generator reads them back with this repository's own
container reader instead. The other three folders are still probed by ffprobe,
which keeps them judged by an implementation other than the one that wrote them.


THE VORBIS BIT-RATE BANDS, AND WHERE THE NUMBERS CAME FROM
==========================================================
src/CodeBrix.VideoPlayback.Authoring/Internal/VorbisBitrateBands.cs is a table of
MEASUREMENTS, not of rules this repository invented, and it is the only thing in
the family that makes a claim about somebody else's encoder. Treat it as evidence
with a date on it.

WHAT WAS MEASURED, AND AGAINST WHAT. Every bit rate this library can name - 6 to
512 kbit/s, one at a time - was offered to libvorbis at fourteen sample rates and
eight channel counts, 56,784 encoder-open attempts, on 2026-09-01:

    ffmpeg -v error -f lavfi -i "sine=frequency=440:duration=0.2:sample_rate=48000" \
           -c:a libvorbis -b:a <N>k -ar <rate> -ac <channels> -f ogg -y /dev/null

The encoder was DEBIAN 13's ffmpeg 7.1.5-0+deb13u1 and the libvorbis it links,
on the machine that wrote this file. The summarised results - floor, ceiling,
count accepted and whether the band was contiguous, for every combination - are
kept outside the repository at:

    /home/jeremy/ClaudeHome/vorbis_floor_probe_2026-09-01.txt

The floors were encoded first (W3); the ceilings and the "nothing opens above
48 kHz" rows followed (W6), and a sample of forty-four boundary values was
re-measured against the same ffmpeg before the second batch went in.

WHY IT IS A TABLE AND NOT A FORMULA. The numbers come from libvorbis's own setup
templates, chosen by sample rate and channel count, and they are not smooth in
either axis: six channels at 48 kHz open LOWER than five (84 against 160), and
the ceiling collapses below 16 kHz (8 kHz stereo tops out at 84, so this
library's own maximum of 512 is refused there). Any interpolation would refuse
requests libvorbis accepts, which is the one mistake these checks must never
make - so an unmeasured sample rate is not checked at all.

IF THE FAMILY EVER SHIPS OR SUPPORTS A PRIVATE FFMPEG BUILD, RE-RUN THE PROBE.
The templates have been stable in libvorbis for many years and no drift is
expected, but the table is a statement about one build of one library, and the
moment we hand somebody a different one it stops being evidence and becomes an
assumption. Re-derive the table from a fresh sweep, note the new build and date
here and in the Authoring AGENT-README, and update the boundary theories in
CbvAuthorTests along with it. The same applies if a future ffmpeg changes its
libvorbis: nothing in the code detects that, and a wrong table refuses work that
would have succeeded.


DELIBERATE DIVERGENCES WORTH KNOWING
====================================
- An absent Matroska Language element is read as "eng" per RFC 9559, which
  normalises to "en". Writers almost always state "und" explicitly, which
  normalises to an empty tag, so the golden corpus is unaffected.
- FFmpeg's WebM muxer writes ONE untagged chapter title per chapter, so a
  WebM-profile file cannot carry per-language chapter titles even when the
  chapter file names them. The bespoke container carries all of them. The
  authoring library reports the loss in its result's Notes rather than papering
  over it (Jeremy's ruling, 2026-08-29), and the end-to-end tests assert the
  difference in both directions. Matroska CAN express the missing titles as Tags
  attached to a chapter's identifier; writing them is deferred work, not a bug.
- A WebM document has NO element for the hearing-impaired track flag - Matroska
  gained FlagHearingImpaired, WebM's element list never did - so FFmpeg's webm
  muxer writes the default and forced flags and drops that one, even though it is
  on the command line. Measured 2026-08-29 while building the authoring library.
  The bespoke container carries all three flags, and so does -f matroska. The
  authoring library reports this loss in its Notes too.
- FFmpeg writes WebVTT tracks as D_WEBVTT/SUBTITLES with the cue identifier on
  the first line and the settings on the second; mkvmerge writes S_TEXT/WEBVTT
  with the payload in the Block and settings-then-identifier in a BlockAddition.
  The reader handles both by deciding per line which one looks like a settings
  list, rather than trusting either codec id.
- For laced audio with neither DefaultDuration nor BlockDuration, every frame in
  a lace carries its block's timestamp. FFmpeg derives per-frame times from the
  codec's sample count instead. The difference is recorded in Notices; it moves
  where a seek lands, not what is heard.
- Cluster CRC-32 checking is OFF by default (MatroskaReader.VerifyClusterChecksums),
  because verifying a cluster means reading it twice. The metadata checksums are
  always verified.
- The uncompressed decoder SHIPS, in the core package, and registers itself:
  src/CodeBrix.VideoPlayback/Codecs/RawVideoDecoder*.cs. VideoDecoders seeds one
  RawVideoDecoderFactory (priority 0, serving "raw" only) in its static
  initialiser, and VideoDecoders.Clear() puts it back rather than removing it, so
  a test that clears the registry cannot leave the rest of the suite - or another
  thread - without the built-in codec. It moved out of the test project on
  2026-09-01; before that the tools project and the consumer-shape sample linked
  its two files, and neither needs to now.
- CANCELLING AN AUTHORING RUN KILLS FFMPEG OUTRIGHT rather than sending it the
  graceful "q" quit first. That is not laziness: ffmpeg's graceful quit HANGS on
  this host, which is why every runtime-cancellation test in
  CodeBrix.VideoProcessing's own suite is skipped there. FFmpegVocabulary.Run
  therefore runs every pass with ExternalToolCommand.KillGracePeriod = Zero, which
  kills the process tree at once, and CbvAuthor deletes the part-written output. If a future ffmpeg fixes the graceful
  quit, a timeout above zero would be the polite change - but nothing is lost by
  killing a process whose output is being thrown away.
- THE CONTAINER WRITERS (Containers/Ivf/IvfWriter.cs, Containers/Ogg/
  OggStreamWriter.cs and OggAudioWriter.cs) were adapted from the working
  versions in the CodeBrixVideoTool sample application, which had already been
  round-trip-tested against these very readers. They are the OUT direction of the
  bespoke container and they exist because a consumer that wants to take a ".cbv"
  apart should not have to write a thirty-two byte header or an Ogg lacing table
  itself. Their tests read what they write back through IvfReader, OggAudioStream
  and OggReader; nothing there starts ffmpeg, because the golden corpus already
  holds an IVF, an Ogg Vorbis file and an Ogg Opus file an encoder wrote.
- THE STATED FINAL GRANULE, OggAudioWriter.Complete(long), IS THE ONLY WAY AN END
  TRIM CAN BE WRITTEN. Neither format has a header field for an encoder's tail
  padding: it lives in the final page's granule position being SMALLER than
  decoding every packet would produce, and a granule derived from a packet's end
  timestamp is by definition the untrimmed number. The overload takes the value
  the last page is to carry and holds it to three rules - not negative, not above
  the granule the packets' own timestamps reach, not below one an already-written
  page carries. It is deliberately NOT held to a tighter floor such as "the trim
  may not reach back past the final packet": how much tail an encoder padded is
  not this library's business to second-guess, and the timestamp conventions of
  the two sources that feed this writer differ by the pre-skip (OggAudioStream
  times from the first DECODED sample, a container from the first PLAYED one), so
  a tighter floor would refuse real files. Validation runs before anything is
  written, so a refusal leaves the file completable.
- CubeLutFile.Parse (CodeBrix.Imaging's now) USED to refuse a domain other than
  0..1 and to refuse a file stating both LUT_1D_SIZE and LUT_3D_SIZE. Both are now supported (see THE
  COLOUR LOOKUP ENGINE above). The corpus README.txt and MANIFEST.txt in
  tests/assets/LUTs were written against the old behaviour and their two
  descriptions of those files were corrected on 2026-08-29.


NOTES
=====
- The eight AI-agent pointer stubs point at README-INDEX.txt (the family's
  2026-08-24 convention). Do not let a scaffold overwrite them with the older
  "read AGENT-README.txt" wording.
- The .slnx lists AGENT-README.txt, CBV-FORMAT.txt, EXTRAS-README.txt,
  MAINTAINER-README.txt, README-INDEX.txt, README.md, LICENSE,
  THIRD-PARTY-NOTICES.txt, global.json, .gitignore and icon-codebrix-128.png
  under Solution Items, the libraries at the top level, their test
  projects under Tests, the sample under Samples and the tools under Tools.
- The presenter's own AGENT-README lives beside its project, not at the root,
  and is packed to the package ROOT with PackagePath="AGENT-README.txt". The
  root AGENT-README.txt belongs to the core package and stays there.
- A CLIP WHOSE AUDIO ENDS BEFORE ITS VIDEO used to freeze where the sound
  stopped, in two ways that had to be fixed separately. The clock half:
  OnAudioPlaybackEnded now moves the clock onto the session's own stopwatch from
  exactly where the audio left off, and IsUsingFallbackClock decides which one
  is running. The supply half: the reader now says which track has ended and the
  demultiplexer can no longer be stopped by one track's full queue. Both are
  described under PER-TRACK EXHAUSTION above and both are fenced by tests.
- THE AUTHORING LIBRARY AND A SOURCE'S OWN TEXT (measured 2026-09-02, ffmpeg
  7.1.5). Three ffmpeg facts shape FFmpegVocabulary.BuildWebMProfile (then
  AuthoringCommandFactory.BuildWebMProfile) and
  are asserted by CbvAuthorTests + AuthoringEndToEndTests: (1) ffmpeg copies
  chapters from the FIRST input that has any, so a chapter file given as a later
  input LOST to a source's own chapters until `-map_chapters <index>` named it;
  (2) `-map_metadata -1` strips chapter TITLES but not the chapters, so a
  source's chapters used to arrive untitled in the WebM-profile output while
  the bespoke output had none - the line now carries `-map_chapters -1`
  whenever there is no chapter file, and Write probes the source once (ffprobe)
  so the result's Notes say what was left behind (the W5 report's finding F5);
  (3) any -map on an output turns automatic stream selection OFF for that
  output, so SelectStreamsExplicitly=false beside a caption input produced a
  file holding the caption track and nothing else - the picture and sound are
  now mapped explicitly whenever captions are present, and `-sn` keeps a
  source's subtitle stream out when they are not. Because the `-map_chapters`
  token is unconditional, every WebM-profile command line changed, and the 18
  ffmpeg-muxed corpus files under tests/assets/authoring (MKV, WebM,
  CodeBrix-Mode1) were REBUILT on 2026-09-02 with the AssetAuthoring tool so
  that MANIFEST.txt records the lines that really ran; CodeBrix-Mode2 was not
  re-encoded (its two passes did not change).
- THE AUTHORING LIBRARY ON A BUILD WITHOUT SVT-AV1 (2026-09-13). It needs
  CodeBrix.VideoProcessing 1.0.256.1018 or later, which added
  FFMpegEncoderNotFoundException and FFOptions.AllowAv1EncoderFallback; the
  AssetAuthoring tool's direct reference moved with it, because a lower direct
  pin than the library's own is a package downgrade (NU1605). Four things in
  CbvAuthor and AuthoringTools follow from it:
  (1) CbvAuthor.Run builds its failure message through DescribePassFailure,
      which puts an explanation BETWEEN "The <pass> failed." and "The command
      was: ffmpeg ..." when the inner chain holds an
      FFMpegEncoderNotFoundException - Authoring's own wording, naming
      request.AllowAv1EncoderFallback, when the fallback was off; the wrapper's
      own explanation (everything before "ffmpeg exited with non-zero
      exit-code") when it was on and still could not help. Any other failure
      keeps the message it always had, word for word.
  (2) request.AllowAv1EncoderFallback is applied with processor.Configure, so it
      only ever turns the switch ON for that pass; the global switch still works.
  (3) Each AuthoringCommand is now added AFTER its pass runs, from
      processor.Arguments, so result.Commands is the line that really ran -
      which differs from RenderCommands exactly when the fallback rewrote it -
      and processor.Av1EncoderFallbackNotes are copied into the Notes, prefixed
      with the pass label. A pass that fails or is cancelled throws, so nothing
      that was recorded before could have been returned anyway.
  (4) TryVerifyTools / VerifyTools gained overloads that return encoder
      WARNINGS. The original overloads are unchanged and still check only the
      binaries, because Write calls that check and a missing SVT-AV1 must not
      stop a request that uses libaom or the fallback.
  None of it changes a rendered command line, so the corpus manifest and
  CorpusCommandEquivalenceTests are untouched.
- AUTHORING DEPENDS ON CodeBrix.VideoProcessing.Core ONLY (2026-10-12, ruling 29;
  VideoProcessing 1.0.285.792). The PackageReference to the ffmpeg package was
  removed from the Authoring csproj; the build proves nothing in
  src/CodeBrix.VideoPlayback.Authoring names FFMpegArguments, FFMpegArgumentProcessor,
  GlobalFFOptions, FFProbe, FFMpeg, FFMpegHelper, FFProbeHelper,
  FFmpegVideoProcessor or CodeBrixVideoProcessing (the last two appear only in
  messages and docs). What replaced each piece is described under THE
  EXTERNAL-TOOLS FACET, AND THE ONE FILE THAT SPEAKS FFMPEG. Supersedes items (1)
  to (3) of the SVT-AV1 note above: the failure explanation now comes from
  ffmpeg's "Unknown encoder '...'" line on the error stream (no
  FFMpegEncoderNotFoundException), the fallback is applied by Authoring itself
  and only by the request's switch (the package's global switch no longer
  reaches Authoring), and the recorded command is the line FFmpegVocabulary.Run
  rendered after its own rewrite. The corpus manifest and
  CorpusCommandEquivalenceTests did not change: every line renders
  byte-identically.
================================================================================
