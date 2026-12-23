================================================================================
README-INDEX: CodeBrix.VideoPlayback
Map of the README files in this repository
================================================================================

If you are an AI coding agent: find the NuGet package you are consuming below
and read its AGENT-README file in full. Read MAINTAINER-README.txt only if you
are changing this repository itself.

AGENT-README FILES (consumer documentation, one per NuGet package)
------------------------------------------------------------------
  AGENT-README.txt
      CodeBrix.VideoPlayback.MitLicenseForever - Royalty-free video playback for
      .NET: reads WebM, Matroska and .cbv containers and writes .cbv, IVF and
      Ogg, demultiplexes AV1 video with Opus or Vorbis audio plus captions and
      chapters, and drives a codec-neutral decoder seam, a zero-copy frame pool,
      a frame presenter and a managed SIMD colour converter. No native binaries,
      no drawing dependency, one NuGet dependency.

  src/CodeBrix.VideoPlayback.Skia/AGENT-README.txt
      CodeBrix.VideoPlayback.Skia.MitLicenseForever - Draws the frames the
      playback library decodes, through SkiaSharp - the presenter for hosts that
      are NOT CodeBrix.Platform applications (WPF, WinUI, MAUI, Avalonia). Built
      around one class, SkiaVideoPresenter, plus IVideoLayer for overlays: it
      composes the newest frame on an off-screen surface - on the graphics
      device through one shader that does colour conversion and a resultant
      colour lookup table in a single pass, or on the processor through the
      core's vector converter - lets the application draw over it, and blits the
      result into whatever canvas the application owns. Plain SkiaSharp only: no
      view package, no native asset, no windowing dependency.

  src/CodeBrix.VideoPlayback.GraphicsCore/AGENT-README.txt
      CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever - The same presenter
      for applications that draw with CodeBrix.GraphicsCore (Skia's Graphite
      renderer on WebGPU), with no SkiaSharp dependency at all. Built around
      GraphicsCoreVideoPresenter, whose members match SkiaVideoPresenter's; it
      takes the application's SKGraphiteContext, and uploads 10- and 12-bit
      video at full precision.

  src/CodeBrix.VideoPlayback.Authoring/AGENT-README.txt
      CodeBrix.VideoPlayback.Authoring.MitLicenseForever - WRITES the files the
      playback library reads. One call, CbvAuthor.Write, turns a source video
      plus its caption and chapter text into a ".cbv" in either flavour: one
      FFmpeg pass for the WebM-profile one, two passes and the core's own muxer
      for the bespoke one. Frame sizes, rate control, device-class presets, a
      colour grade baked with the same composer the presenter uses, a dry run
      that renders every command line without running anything, and a
      streamable-profile report over the finished file. Its file-fed entry
      points drive the FFmpeg installed on the machine; its LIVE WRITER
      records frames and sound an application pushes in, in any flavour, with
      no FFmpeg and no engine, reports when encoding falls behind real time,
      and recovers a recording a crash left unfinished.

MAINTAINER AND EXTRAS
---------------------
  MAINTAINER-README.txt
      Building, testing, packaging, versioning and provenance notes for
      maintainers of ALL FOUR packages, plus the design notes: the buffer-pool
      contract, frame reference counting and fences, session threading, the
      clock, seeking, audio trimming and pre-roll, HTTP behaviour, the
      presenters' two render paths and their shader, and the benchmark numbers.
  EXTRAS-README.txt
      The headless tools (cbvinfo, cbvdecode, cbvmux, lutbake), the sample-video
      corpus generator that drives the authoring library, the consumer-shape
      sample, the SimpleCbxVideoPlayer application sample and the
      VideoAuthoringAndroidProof device proof under samples/, the golden
      test-asset corpus and the scripts and tools that regenerate both corpora.

FORMAT SPECIFICATIONS
---------------------
  CBV-FORMAT.txt
      The bespoke ".cbv" container, version 0, byte by byte - and every
      deviation from the draft layout it was finalised from.

GENERAL
-------
  README.md
      Human-facing overview shown on GitHub and nuget.org.
  README-INDEX.txt
      This file.
  THIRD-PARTY-NOTICES.txt
      What came from where, and under which licences. Nothing is vendored; the
      containers are written from published specifications.

ALSO WORTH READING, IN PLACE
----------------------------
  tests/assets/ASSETS.txt
      The golden corpus: for every fixture, the exact command that made it, and
      the caveats recorded against it.
  tests/assets/authoring/README.txt
      The sample-video corpus: the Public-Domain declaration covering the two
      phone recordings and everything derived from them, folder by folder.
  tests/assets/authoring/MANIFEST.txt
      That corpus file by file - what each one is, how it was verified, and the
      command line that produced it. Rewritten on every generator run.
  tests/assets/LUTs/README.txt
      Read this first before adding a .cube file: what is accepted here, what
      was rejected, and why.
  tests/assets/LUTs/MANIFEST.txt
      Per-file source URL, author, licence, retrieval date, SHA-256 and
      validation result for the lookup-table corpus.
  samples/SimpleCbxVideoPlayer/README.md
      The application sample, one player on each presenter
      (SimpleCbxVideoPlayer.Skia and SimpleCbxVideoPlayer.GraphicsCore) for
      running side by side: the two solutions, running each head, the render-path
      choice, the LUT panel, the statistics line and the smoke verification.
  samples/VideoAuthoringAndroidProof/README.md
      The Android device proof: authoring all three modes, the MP4 export and
      headless playback on a phone, how to build, install and pull the results;
      packages from nuget.org only.
================================================================================
