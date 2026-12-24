================================================================================
AGENT-README: CodeBrix.VideoPlayback.GraphicsCore
A Guide for AI Coding Agents - CONSUMING the CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever NuGet package
================================================================================

OVERVIEW
========
CodeBrix.VideoPlayback.GraphicsCore draws the frames CodeBrix.VideoPlayback
decodes, through CodeBrix.GraphicsCore - Skia with its Graphite renderer on
WebGPU. It has no connection to SkiaSharp of any kind.

The playback library has no drawing surface on purpose: it demultiplexes,
decodes, paces frames to a clock and hands the newest one to whoever is
painting. This package is the "whoever". It takes that frame, composes it on an
off-screen surface, and blits the result into whatever canvas your application
owns.

    VideoPlaybackSession ─► VideoFramePresenter ─► GraphicsCoreVideoPresenter ─► your SKCanvas
      (decodes, paces)         (newest frame)        (converts, composes)         (a window's
                                                                                   surface, an
                                                                                   off-screen
                                                                                   surface, an
                                                                                   image file)

There is exactly one class you have to learn: GraphicsCoreVideoPresenter. Attach
it to a session's presenter, call Draw when you paint, and you have video.

THIS PACKAGE OR CodeBrix.VideoPlayback.Skia? They are the same presenter on two
drawing libraries. The members have the same names and mean the same things.
Take the one whose SKCanvas your application already has:

    your canvas is CodeBrix.GraphicsCore.Skia.SKCanvas    this package
    your canvas is SkiaSharp.SKCanvas                     CodeBrix.VideoPlayback.Skia

What differs between them is short:

    the class           GraphicsCoreVideoPresenter    SkiaVideoPresenter
    the rectangles      GraphicsCoreRectangles        SkiaRectangles
    the context         SKGraphiteContext             GRContext
    the namespaces      CodeBrix.VideoPlayback        CodeBrix.VideoPlayback.Skia,
                          .GraphicsCore, and            and .Composition under it
                          .Composition under it
    the canvas given    must belong to the context    any canvas
      to Draw             you supplied, if you
                          supplied one
    the recorder        the application's own can be      there is none
                          lent: UseGpu(context, recorder)
    another thread      can compose:                      always composes on the
                          ComposeOffThread                  drawing thread

One application can reference both packages. The type names SKCanvas, SKImage
and so on then exist twice, in two namespaces, so import only one of the two in
any one source file.

WHERE THE TYPES LIVE. This package holds ONLY what genuinely needs a drawing
library: GraphicsCoreVideoPresenter itself, the drawing seam (IVideoLayer,
VideoComposingEventArgs) and the rectangle bridge (GraphicsCoreRectangles).
Everything else a presenter needs -
the render-path enums, VideoStretch, the composition context, the statistics, the
upload fence, the whole effect chain (IVideoFrameEffect, LutEffect,
EffectComposer) and the geometry (VideoRectangle, VideoStretchMath) - lives in
the PLAYBACK library, which has no drawing dependency, so that a different
presenter can be built on the same pieces without duplicating one line of them.
You get all of it by referencing this package; the usings are listed below.

WHAT IT ACTUALLY DOES, AND WHY THE SHAPE IS WHAT IT IS

  * TWO RENDER PATHS, BOTH FIRST CLASS. Give it an SKGraphiteContext and the
    three Y'CbCr planes are uploaded as textures and ONE shader does the colour
    conversion and the whole effect chain in a single pass, at full sample
    precision: 10- and 12-bit samples go up exactly as the decoder wrote them,
    as the two bytes of a two-channel texture, and the shader joins them. Give it nothing and the core's vector converter turns the
    frame into BGRA pixels straight into the composition surface's own memory,
    with no copy at all. The second is not a degraded mode: it is the right
    answer on a machine with no usable graphics device, and it allocates
    nothing per frame.

  * AN OFF-SCREEN SURFACE, THEN A BLIT. The presenter never draws to your
    window directly. It draws the video into a surface of its own, runs your
    Layers and your Composing handler over the top, and blits the finished
    picture. That indirection is the point: an off-screen surface is a canvas
    anybody can draw on, which is what makes subtitles, heads-up overlays,
    annotation and camera-over-video possible without this class knowing about
    any of them. CaptureComposedFrame() hands back what was composed, which is
    a screenshot.

  * TRANSPARENT VIDEO. A frame from a master (".cbvmaster") file carries an
    alpha plane (VideoFrame.HasAlpha). The presenter then composes PREMULTIPLIED
    BGRA WITH REAL OPACITY on both paths - the processor path converts, grades
    the still-straight colour, and multiplies by the alpha; the graphics path
    uploads the alpha plane as one more texture and the shader
    applies it - and Draw blends that over whatever your canvas already holds.
    The composition surface's background is transparent: what shows through is
    yours to decide. A frame without an alpha plane composes opaque, exactly as
    always.

  * EFFECTS THAT COST ONE TEXTURE SAMPLE. A chain of colour effects is composed
    ONCE, when the chain changes, into a single three-dimensional lookup table.
    Ten effects cost what one costs. On the processor path they are ignored by
    default, because a per-pixel lookup on every frame is expensive and a
    graphics fallback should not become a slideshow; AllowEffectsOnCpu turns
    them on when the effect chain is the point of the picture.

Package references: CodeBrix.GraphicsCore (the managed API), the core playback
package, and CodeBrix.Audio.Core (the managed audio library, which decodes but
carries no native audio engine). No SkiaSharp, no windowing toolkit, no audio
engine, no native binary of its own. Your application chooses the
CodeBrix.GraphicsCore platform packages AND the audio engine package that suit
the platforms it ships on - see INSTALLATION.

Platforms: Windows, macOS and Linux, wherever CodeBrix.GraphicsCore has a
platform package. For Android, use CodeBrix.VideoPlayback.Skia.

Target framework: .NET 10 or later. License: MIT.


INSTALLATION
============
    dotnet add package CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever

Or in a project file:

    <PackageReference Include="CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever" Version="*" />

That pulls in CodeBrix.VideoPlayback, CodeBrix.Audio.Core and
CodeBrix.GraphicsCore. Then add, as your application needs them:

  * a CodeBrix.GraphicsCore PLATFORM package for each platform you ship on.
    These carry the native libraries. This library deliberately does not choose
    one: choosing for you would break every platform you did not have in mind.

        CodeBrix.GraphicsCore.WindowsX64.ApacheLicenseForever
        CodeBrix.GraphicsCore.WindowsArm64.ApacheLicenseForever
        CodeBrix.GraphicsCore.MacOSArm64.ApacheLicenseForever
        CodeBrix.GraphicsCore.MacOSX64.ApacheLicenseForever
        CodeBrix.GraphicsCore.LinuxX64.ApacheLicenseForever
        CodeBrix.GraphicsCore.LinuxArm64.ApacheLicenseForever
        CodeBrix.GraphicsCore.LinuxRiscv64.ApacheLicenseForever

  * the AUDIO ENGINE package, CodeBrix.Audio.MitLicenseForever, on Windows,
    Linux and macOS. Without it the picture plays and the sound does not;

  * an AV1 decoder package, to play AV1 video;
  * CodeBrix.Audio.Opus.BsdLicenseForever, to play Opus audio - and then call
    CodeBrixAudioOpus.Register() at start-up. An application that only plays
    Vorbis audio needs neither the package nor the call, and its published
    output contains no Opus binary at all.

This package does not create a window, a WebGPU device or a Graphite context.
Your application has those already, or makes them with CodeBrix.GraphicsCore -
see example 3 - and hands over the context.


KEY NAMESPACES / USINGS
=======================
    using CodeBrix.VideoPlayback.GraphicsCore;      // GraphicsCoreVideoPresenter,
                                                    //   GraphicsCoreRectangles
    using CodeBrix.VideoPlayback.GraphicsCore.Composition;
                                                    // IVideoLayer, VideoComposingEventArgs
    using CodeBrix.VideoPlayback.Rendering;         // VideoStretch, VideoRenderPath,
                                                    //   VideoRenderBackend, VideoCompositionContext,
                                                    //   VideoCompositionStatistics, GpuUploadFence,
                                                    //   VideoRectangle, VideoStretchMath
                                                    //   - all in the CORE package
    using CodeBrix.VideoPlayback.Effects;           // IVideoFrameEffect, LutEffect,
                                                    //   EffectComposer - also the CORE package
    using CodeBrix.VideoPlayback.Color.Luts;        // Lut3D, LutInterpolation - also the
                                                    //   CORE package

And, from the playback library and CodeBrix.GraphicsCore itself:

    using CodeBrix.VideoPlayback;                   // VideoPlaybackSession
    using CodeBrix.VideoPlayback.Presentation;      // VideoFramePresenter
    using CodeBrix.GraphicsCore.Skia;               // SKCanvas, SKRect, SKImage,
                                                    //   SKGraphiteContext
    using CodeBrix.GraphicsCore.WebGpu.Native;      // WebGpuDevice, for making a context

SKCanvas, SKRect and SKImage below are always the CodeBrix.GraphicsCore.Skia
types, never SkiaSharp's.


CORE API REFERENCE
==================

GraphicsCoreVideoPresenter - the whole package
----------------------------------------------
Construction

    new GraphicsCoreVideoPresenter()            starts on the processor path
    new GraphicsCoreVideoPresenter(SKGraphiteContext graphicsContext)
                                                starts on the graphics path

  The presenter does NOT own the context. It never disposes it; the context
  must outlive the presenter and must be used from the thread that draws.

  The context is all it needs. It makes a recorder of its own from it, and every
  composition is recorded, inserted and submitted before Draw touches your
  canvas - so your own recording always finds the finished picture, and you need
  no particular order of Snap and InsertRecording on your side. Two other ways
  to compose are there for speed: see "Choosing where a frame is composed".

Getting frames in

    void Attach(VideoFramePresenter mailbox)    read a session's mailbox
    void Detach()                               go back to the presenter's own
    void Present(VideoFrame frame)              hand a frame over directly
    VideoFramePresenter Source { get; }          which mailbox is being read
    bool IsAttached { get; }

  Present takes its OWN reference to the frame; you keep and dispose yours.
  Whichever way frames arrive, the newest one always wins - a frame nobody
  collected in time is simply replaced.

Drawing

    void Draw(SKCanvas canvas, SKRect destination,
              VideoStretch stretch = VideoStretch.Uniform)
    void DrawComposedFrame(SKCanvas canvas, SKRect destination,
              VideoStretch stretch = VideoStretch.Uniform)
    bool Update()
    SKImage CurrentImage { get; }
    SKImage CaptureComposedFrame()

  Draw collects the newest frame, composes it, and blits it - so calling it
  from a paint handler is all most applications ever do. Update does the first
  half only, for an application that wants to compose at a moment of its own
  choosing; DrawComposedFrame does the second half only, and belongs with it.
  Do not follow Update with Draw: Draw collects again, and a frame that arrived
  in between costs a second composition in the same paint. CurrentImage is the composed picture as an image the PRESENTER owns
  and replaces at the next frame (on the graphics path, an image on the device); CaptureComposedFrame is a copy YOU own and
  must dispose, readable on the processor whichever path composed it.

  THE CANVAS GOES WITH THE CONTEXT. Once you have supplied a context, every
  canvas you give to Draw must belong to a surface of that same context,
  whichever RenderPath is chosen - on the Cpu path the finished picture is
  uploaded for you. With no context, give it a host-memory canvas.

Choosing a render path

    VideoRenderPath RenderPath { get; set; }        GpuAuto (default) | GpuNoFallback | Cpu
    VideoRenderBackend ActiveRenderPath { get; }    Gpu | Cpu - what is running
    void UseGpu(SKGraphiteContext graphicsContext)  supply or withdraw a context
    void UseGpu(SKGraphiteContext graphicsContext, SKGraphiteRecorder recorder)
                                                    compose on YOUR recorder
    SKGraphiteContext GraphicsContext { get; }
    SKGraphiteRecorder GraphicsRecorder { get; }    yours, or null
    bool ComposeOffThread { get; set; }             false by default; see below
    VideoRenderBackend ResolveRenderPath()          settle it now rather than at the first frame
    event RenderPathChanged                         announced when it settles or changes

  GpuAuto takes the graphics device when one is there and falls back to the
  processor when it is not - no exception, no error dialogue, the video simply
  plays. The same goes for a video the device is there for but cannot compose (a
  picture larger than its largest texture, say): it moves to the processor with
  the refused frame, RenderPathChanged says why, and the device is tried again
  for a video of another size or format. That covers a graphics context that
  refuses the finished recording or will not make a recorder, too, and it is the
  same wherever the frame was composed, also with ComposeOffThread. A paused video
  keeps its picture. GpuNoFallback is for an application whose picture is WRONG
  without the effect chain: it fails with a clear message instead of degrading,
  out of the Update or Draw that meets the refusal. Cpu forces the processor path.

  With a context that makes no recorder the processor's picture cannot be uploaded
  for you. It then appears only if the recorder of YOUR canvas has an image
  provider (SKGraphiteImageCache); CaptureComposedFrame has it in any case.

Choosing where a frame is composed

  On the graphics path, UseGpu(context) alone composes each frame inside the
  paint and submits it by itself. That is the default, and it asks nothing of you.
  Two other ways take work off the drawing thread:

                      ON YOUR RECORDER             OFF THE DRAWING THREAD
    select it         UseGpu(context, recorder)    UseGpu(context) and
                                                     ComposeOffThread = true
    who composes      the drawing thread, inside   a thread of the presenter's
                        the paint                    own, with its own recorder
    the paint         uploads the planes and       inserts one finished
                        records the shader into      recording and draws one
                        your recording               image
    it saves          a recording and a            nearly all the video costs
                        submission per frame         the drawing thread
    it costs          your promises about the      the device is done a little
                        recorder, below              later; a few more pictures
                                                     may be dropped; one thread
    before the        hand over the new recorder,  UseGpu(null) FIRST, or the
      device goes       or UseGpu(null)              process may end
    Invalidated       on the decode thread, when   on the presenter's thread,
      is raised         a frame has arrived          when a picture is ready

  WHICH ONE. Off the drawing thread when that thread also runs a user interface,
  or the video is large. On your recorder when you draw the whole window with one
  recorder and either cannot promise to announce the end of your device, or have
  a layer or a Composing handler most of the time. Neither, when the drawing
  thread has nothing else to do.

  MEASURED on Linux X11 with Vulkan on one machine with a Radeon HD 7800, video
  of 30 pictures a second in a user-interface window. Expect other figures
  elsewhere. UI thread: milliseconds of work per second. Age: how old a picture
  is, in milliseconds, at the paint that first shows it.

                      UI thread               age
                      default   off-thread    default   off-thread
    1080p  8-bit        195        148         18.9       17.2
    1080p 10-bit        225        151         19.0       17.4
    2160p  8-bit        305        163         22.2       20.3
    2160p 10-bit        359        155         22.5       23.2

  Off the drawing thread the device was done with a frame about half a
  millisecond later, and in three of these four videos a few more pictures were
  replaced before they were shown. Your own recorder saves far less, about a
  quarter of a millisecond a frame on the same machine; it is not in this table
  because it was measured separately.

  WHAT HOLDS FOR BOTH

    - YOUR RECORDER COMES FIRST. While the presenter has one, ComposeOffThread
      keeps its value and does nothing. It applies from the first paint after
      UseGpu(context).
    - A LAYER OR A Composing HANDLER is drawn on the drawing thread, so while
      there is one the whole picture is composed there, in either way.
    - CHANGE WHENEVER YOU LIKE, on the drawing thread, also while frames arrive.
      The change takes effect at the next Update or Draw. The picture on screen
      and a frame that has just arrived survive it, so a paused video still
      shows its last frame. A change alone does not ask for a repaint unless a
      frame is waiting; repaint yourself if you need one.
    - ComposeOffThread IS FALSE BY DEFAULT because with it a host that destroys
      its WebGPU device without a word ends the process, and this package cannot
      know what kind of host it is in. Turn it on if yours says so first.

Composing off the drawing thread

    GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter { ComposeOffThread = true };
    presenter.UseGpu(context);

  The presenter then copies the picture's planes to the device and records the
  colour shader on a thread of its own. Nearly all of what a frame costs is that
  copy; the drawing thread is left with inserting one recording and drawing one
  image. Use it when the drawing thread has other work to do, a user interface
  above all. What to know:

    - Invalidated is raised when a picture is READY, on the presenter's thread.
      The handler must not wait for the drawing thread: Dispose waits there for
      the presenter's thread. Repaint for it, and otherwise call Draw (or Update
      and DrawComposedFrame) as before. The first picture, and one in a window
      that is painted less than about ten times a second, is still composed inside
      the paint, so that no paint shows an old picture.
    - When a repaint request reaches you, ask HasNewerFrame first. An earlier paint
      has often shown that picture already, and an empty repaint delays the next
      real one.
    - Draw inserts the recording but submits nothing: your own submission of the
      window's frame, on the same context, carries it.
    - A layer or a Composing handler belongs to the drawing thread. While there is
      one, everything is composed there. Add and remove them whenever you like.
    - It needs a recorder of the presenter's own: UseGpu(context). While you lend
      yours with UseGpu(context, recorder) it waits.
    - The WebGPU device must allow calls from two threads (the feature
      ImplicitDeviceSynchronization). Every device CodeBrix.GraphicsCore makes has
      it.
    - BEFORE YOU DESTROY THE DEVICE, SAY SO. See COMMON PITFALLS.

Composing on your own recorder

  With UseGpu(context) every composed frame is a recording and a submission of
  its own. If you draw your whole frame with ONE recorder, lend it:

    presenter.UseGpu(context, recorder);

  The uploads, the colour shader and the overlays then go into the recording you
  are making anyway, and your own submission carries them. That is the least work
  without a second thread. What you promise in return:

    - call Update, Recompose, Draw, DrawComposedFrame and CurrentImage only while
      you may draw with that recorder, always on its thread;
    - snap, insert and submit it regularly - what is composed for a window that is
      never drawn piles up in it;
    - give it an image provider if a layer draws host-memory images;
    - when you make a new recorder (after a lost device), hand it over before the
      next of those calls. The picture on screen is composed again, and the old
      recorder may be gone already.

  CaptureComposedFrame snaps and inserts what your recorder holds, in order, so
  that it can read the picture: call it between frames, not inside one. Composing
  on a second thread throws InvalidOperationException, and a disposed recorder
  counts as a lost device.

Effects

    ObservableCollection<IVideoFrameEffect> Effects { get; }
    bool EffectsActive { get; }
    bool AllowEffectsOnCpu { get; set; }            false by default
    LutInterpolation EffectInterpolation { get; set; }   Tetrahedral by default
    int EffectLutSize { get; set; }                 33 by default
    Lut3D GetResultantLut()

  Editing Effects marks the chain for recomposition, which happens at the next
  frame - not per frame. EffectsActive tells you whether the chain is actually
  being applied; it is false, deliberately and silently, when the presenter is
  on the processor path and AllowEffectsOnCpu is not set.

Composition

    ObservableCollection<IVideoLayer> Layers { get; }
    event Composing                                 EventHandler<VideoComposingEventArgs>

  Layers draw in list order, on the composition surface, in VIDEO pixels -
  after the video and before the blit, so what they draw is scaled and
  letterboxed along with the picture. The Composing event is the same hook for
  an application that would rather write a handler than a class.

Facts about what is showing

    bool HasComposedFrame { get; }
    bool HasNewerFrame { get; }                     false: a repaint would show the same picture
    int ComposedWidth { get; }        int ComposedHeight { get; }
    int DisplayWidth { get; }         int DisplayHeight { get; }
    TimeSpan CurrentTimestamp { get; }
    long CurrentFrameNumber { get; }
    event Invalidated                 there is a new picture to show; repaint

  Invalidated is raised on the DECODE thread, or with ComposeOffThread on the
  presenter's own. Mark the view dirty and return; draw on the drawing thread,
  and never wait for that thread in the handler.

Diagnostics

    VideoCompositionStatistics GetStatistics()
    void ResetStatistics()

  FramesComposed, FramesDrawn, SurfaceAllocations, EffectCompositions.
  SurfaceAllocations should stop rising once playback is warm and rise again
  only when the frame size changes; EffectCompositions should rise only when
  you edit the chain.

Recomposing what is already on screen

    void Recompose()

  Editing Effects while playback is PAUSED changes nothing visible, because the
  picture is only built when a frame arrives and none is coming. Recompose()
  builds it again from the frame the presenter is still holding, updates
  CurrentImage, and raises Invalidated so the view repaints. Nothing calls it
  for you - the chain is edited on whatever thread you like, while a composition
  must happen on the drawing thread, and a chain built up in several steps would
  otherwise recompose once per step. So: edit the chain, then call this, on the
  drawing thread. It does nothing at all before the first frame.

Geometry, as a pure function

    static SKRect ComputeDestinationRect(SKRect destination,
                                         int contentWidth, int contentHeight,
                                         VideoStretch stretch)

  A two-line conversion around VideoStretchMath.ComputeDestination in the core,
  which is where every presenter in the family reads the same arithmetic.

  The same arithmetic Draw uses, exposed because it is what a host view needs
  in order to answer "where on screen is this video pixel" - for a click, a
  caption position, a hit test.

VideoStretch
------------
    None            the picture at its own display size, centred and clipped
    Fill            stretched to the destination, aspect ratio ignored
    Uniform         scaled to fit, aspect ratio kept, letterboxed (the default)
    UniformToFill   scaled to cover, aspect ratio kept, edges clipped

  The aspect ratio these keep is the frame's DISPLAY aspect ratio, so
  anamorphic content comes out the shape its author intended.

IVideoLayer and VideoCompositionContext
---------------------------------------
    void Draw(SKCanvas canvas, VideoCompositionContext context)

  The context carries VideoRect (where the video sits on the composition
  surface), FrameWidth / FrameHeight, DisplayWidth / DisplayHeight, Timestamp,
  FrameNumber, Backend and EffectsActive. The canvas is saved and restored
  around your call, so transform and clip it freely.

IVideoFrameEffect, LutEffect, EffectComposer
--------------------------------------------
    interface IVideoFrameEffect { string Name; void Compose(EffectComposer c); }

    new LutEffect(Lut3D table)         new LutEffect(Lut3D table, string name)
    new LutEffect(Lut3D table, string name, double applyAtPercent)
    new LutEffect(IColorGrade grade, double applyAtPercent = 100)

    LutEffect.FromCubeFile(string path)
    LutEffect.FromCubeFile(string path, double applyAtPercent)
        These two need a registered colour-grading provider: reference
        CodeBrix.VideoPlayback.Authoring and call
        CodeBrixVideoPlaybackAuthoring.RegisterColorGrading() once at start-up.
        Without one they throw InvalidOperationException saying so.

    double ApplyAtPercent { get; }     100 by default - the whole table.
                                       50 lands half way between the colour as
                                       it reached this effect and what the table
                                       makes of it; 0 leaves it alone and costs
                                       nothing. The blend happens ONCE, when the
                                       chain is composed, never per pixel.
    Lut3D Lut3D { get; }               the finished table, or null
    IColorGrade Grade { get; }         the provider's grade, or null

    EffectComposer: Size, NodeCount, Interpolation, Reset(), ApplyLut(lut),
        ApplyLut(lut, applyAtPercent), ApplyGrade(grade, applyAtPercent),
        Apply(transform),
        GetNode(...), ToLut3D()

  THE TABLE TYPE LIVES IN THE CORE PACKAGE: Lut3D and LutInterpolation, in
  CodeBrix.VideoPlayback.Color.Luts. The ".cube" format does not - a provider reads
  it, and CodeBrix.Imaging (which the Authoring package brings) writes it. See
  "colour grading" in the core's AGENT-README.txt.

  GraphicsCoreVideoPresenter.EffectInterpolation is the ONE knob for how a colour
  that falls BETWEEN a table's nodes is worked out. It is Tetrahedral by default and
  it governs three things at once, on purpose: how each effect's own table is
  sampled while the chain is folded, how the SHADER reads the resultant table on
  the graphics path, and how AllowEffectsOnCpu reads it on the processor path -
  so the two render paths always agree with each other, and the default agrees
  with what colour-grading tools and FFmpeg's lut3d filter mean by a lookup.

      presenter.EffectInterpolation = LutInterpolation.Trilinear;   // 2 fetches
      presenter.EffectInterpolation = LutInterpolation.Tetrahedral; // 4, default

  Tetrahedral holds the neutral axis exactly - a grey the table leaves grey stays
  grey - and costs four texture fetches a pixel. Trilinear is what a graphics
  card's texture filter does natively and costs two. On a smooth composed grade
  the two pictures differ by well under one level in 255; choose trilinear when
  the per-pixel cost matters more than agreeing with a grading tool. Changing it
  recomposes the chain. EffectComposer.Interpolation is the same setting seen
  from the composer's side.

  The composed grid always runs over 0 to 1, because that is the range a decoded
  frame's colour arrives in; a table declaring some other domain is still
  honoured, on the way in to its own lookup, where it belongs.

  A Lut3D's values are size*size*size triplets with RED changing fastest - the
  order ".cube" files use, so a parsed file's numbers go straight in.

  An effect can be anything expressible as "this colour becomes that colour".
  Anything that needs to see a pixel's NEIGHBOURS - a blur, a sharpen, a warp -
  is not an effect; it is a layer, and it gets a whole canvas.

GpuUploadFence  (CodeBrix.VideoPlayback.Rendering, in the CORE package)
----------------------------------------------------------------------
    bool IsSignaled { get; }    void Signal()

  You will not normally touch this. The presenter puts one in a frame buffer's
  Tag before a texture upload and signals it once the graphics commands have
  been submitted, which is what stops the pool handing that memory back to a
  decoder while a driver is still reading it. It is public so that a presenter
  of your own can use the same mechanism.

GraphicsCoreRectangles
----------------------
    static SKRect ToSKRect(this VideoRectangle rectangle)
    static VideoRectangle FromSKRect(SKRect rectangle)
    static VideoRectangle ToVideoRectangle(this SKRect rectangle)

  The playback library says where a picture goes as a VideoRectangle - four
  floats, no drawing library - so that one piece of geometry serves every
  presenter. These two lines convert. You meet a VideoRectangle in a layer's
  VideoCompositionContext.VideoRect, and this is how it becomes an SKRect.


COMPLETE EXAMPLES
=================

1. Play a file into a canvas.

    using CodeBrix.VideoPlayback;
    using CodeBrix.VideoPlayback.GraphicsCore;
    using CodeBrix.VideoPlayback.Rendering;
    using CodeBrix.GraphicsCore.Skia;

    public sealed class Player : IDisposable
    {
        private readonly VideoPlaybackSession session = new VideoPlaybackSession();
        private readonly GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();

        public Player()
        {
            presenter.Attach(session.Presenter);
            presenter.Invalidated += (sender, args) => RequestRepaint();
        }

        public void Open(string path)
        {
            session.Open(path);
            session.Play();
        }

        // Call this when your window repaints.
        public void Paint(SKCanvas canvas, SKRect bounds)
        {
            canvas.Clear(SKColors.Black);
            presenter.Draw(canvas, bounds, VideoStretch.Uniform);
        }

        private void RequestRepaint()
        {
            // Mark the window dirty here. Do NOT draw: this is not the drawing thread.
        }

        public void Dispose()
        {
            presenter.Dispose();
            session.Dispose();
        }
    }

2. A window's draw loop on the graphics device.

    // Once: a recorder of your own, for your own canvas.
    using SKGraphiteRecorder recorder = context.CreateRecorder();

    // Every repaint, on the thread that owns the context. "canvas" belongs to a
    // surface made with that recorder - the window's current texture, or an
    // off-screen SKSurface.Create(recorder, info).
    canvas.Clear(SKColors.Black);
    presenter.Draw(canvas, new SKRect(0, 0, width, height), VideoStretch.Uniform);

    using (SKGraphiteRecording recording = recorder.Snap())
    {
        context.InsertRecording(recording);
    }

    context.Submit();
    // ...then present the window.

    // Another thread asks for that repaint; it never draws.
    presenter.Invalidated += (sender, args) => windowIsDirty.Set();

3. Hand the presenter a graphics context.

    // Any SKGraphiteContext will do: the one your window already draws with, or
    // one of your own on a device with no window.
    if (!WebGpuDevice.TryCreate(new WebGpuDeviceOptions(), out WebGpuDevice device, out string reason))
        throw new InvalidOperationException(reason);

    using SKGraphiteDawnBackendContext backend = new SKGraphiteDawnBackendContext
    {
        WgpuInstance = (IntPtr)device.Instance.Handle,
        WgpuDevice = (IntPtr)device.Device.Handle,
        WgpuQueue = (IntPtr)device.Queue.Handle,
    };
    using SKGraphiteContext context = SKGraphiteContext.CreateDawn(backend);

    presenter.UseGpu(context);       // the graphics path, from the next frame

    // Or say at start-up that the graphics path is the only acceptable one.
    presenter.RenderPath = VideoRenderPath.GpuNoFallback;
    presenter.ResolveRenderPath();   // throws now, with a clear message, rather than later

    // The handles are pointers, so this needs an unsafe context. The context
    // must outlive the presenter, which never disposes it. See the
    // CodeBrix.GraphicsCore guide for putting a window on the same device.

4. Find out what is actually running.

    presenter.RenderPathChanged += (sender, args) =>
        Console.WriteLine($"video is rendering on the {args.Backend}: {args.Reason}");

    presenter.RenderPath = VideoRenderPath.GpuAuto;   // the default

    if (presenter.ActiveRenderPath == VideoRenderBackend.Cpu && presenter.Effects.Count > 0)
    {
        // The chain is configured but not applied. Either accept that, or:
        presenter.AllowEffectsOnCpu = true;           // applied, and slower
    }

5. Grade the picture with a lookup table.

    using CodeBrix.VideoPlayback.Effects;

    presenter.Effects.Add(LutEffect.FromCubeFile("teal-and-orange.cube"));
    presenter.Effects.Add(LutEffect.FromCubeFile("film-stock.cube", 60));

    // The two are composed into ONE table at the next frame, and cost one
    // texture sample per pixel between them. Order matters: the second sees
    // what the first produced. The second is applied at 60 percent - the grade
    // dialled back, without re-exporting the file.

6. Write an effect that is not a file.

    using CodeBrix.VideoPlayback.Effects;

    public sealed class Desaturate : IVideoFrameEffect
    {
        private readonly float amount;

        public Desaturate(float amount) => this.amount = amount;

        public string Name => "desaturate";

        public void Compose(EffectComposer composer) =>
            composer.Apply((ref float red, ref float green, ref float blue) =>
            {
                float grey = (0.2126f * red) + (0.7152f * green) + (0.0722f * blue);
                red += (grey - red) * amount;
                green += (grey - green) * amount;
                blue += (grey - blue) * amount;
            });
    }

    presenter.Effects.Add(new Desaturate(0.6f));

7. Draw on the video.

    using CodeBrix.GraphicsCore.Skia;
    using CodeBrix.VideoPlayback.GraphicsCore.Composition;
    using CodeBrix.VideoPlayback.Rendering;

    public sealed class TimecodeBar : IVideoLayer
    {
        public void Draw(SKCanvas canvas, VideoCompositionContext context)
        {
            float width = context.VideoRect.Width * (float)context.FrameNumber / 250f;
            using SKPaint paint = new SKPaint { Color = new SKColor(255, 255, 255, 160) };
            canvas.DrawRect(
                SKRect.Create(0f, context.VideoRect.Bottom - 4f, width, 4f),
                paint);
        }
    }

    presenter.Layers.Add(new TimecodeBar());

8. Composite another picture over the video - a camera, a logo, anything.

    presenter.Composing += (sender, args) =>
    {
        SKImage latest = camera.LatestFrame;      // whatever your source gives you
        if (latest == null) return;

        float side = args.Context.VideoRect.Width / 4f;
        args.Canvas.DrawImage(
            latest,
            SKRect.Create(args.Context.VideoRect.Right - side - 8f, 8f, side, side * 9f / 16f),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
    };

9. Take a picture of what is showing.

    using SKImage composed = presenter.CaptureComposedFrame();
    if (composed != null)
    {
        using SKData png = composed.Encode(SKEncodedImageFormat.Png, 100);
        using FileStream file = File.Create("frame.png");
        png.SaveTo(file);
    }

    // The image includes the layers and anything the Composing handler drew,
    // because it is the composed surface and not the raw video.

10. Play with no display at all - a test, a thumbnail service, a render farm.

    using CodeBrix.GraphicsCore.Skia;

    using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter
    {
        RenderPath = VideoRenderPath.Cpu,
    };

    presenter.Attach(session.Presenter);

    using SKSurface surface = SKSurface.Create(
        new SKImageInfo(1280, 720, SKColorType.Bgra8888, SKAlphaType.Premul));

    session.Open(path);
    session.Play();

    while (session.State == VideoPlaybackState.Playing)
    {
        surface.Canvas.Clear(SKColors.Black);
        presenter.Draw(surface.Canvas, SKRect.Create(0, 0, 1280, 720));
        Thread.Sleep(5);
    }


MINIMUM VIABLE PROJECT TEMPLATE
===============================
A console application that plays a clip through to its end and writes one
picture of it. Everything else is the same three lines with a window round
them.

    <Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup>
        <OutputType>Exe</OutputType>
        <TargetFramework>net10.0</TargetFramework>
      </PropertyGroup>
      <ItemGroup>
        <PackageReference Include="CodeBrix.VideoPlayback.GraphicsCore.MitLicenseForever" Version="*" />
        <PackageReference Include="CodeBrix.GraphicsCore.LinuxX64.ApacheLicenseForever" Version="*" />
        <PackageReference Include="CodeBrix.Audio.MitLicenseForever" Version="*" />
      </ItemGroup>
    </Project>

    using System;
    using System.IO;
    using System.Threading;
    using CodeBrix.VideoPlayback;
    using CodeBrix.VideoPlayback.Playback;
    using CodeBrix.VideoPlayback.GraphicsCore;
    using CodeBrix.VideoPlayback.Rendering;
    using CodeBrix.GraphicsCore.Skia;

    using VideoPlaybackSession session = new VideoPlaybackSession();
    using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter { RenderPath = VideoRenderPath.Cpu };
    presenter.Attach(session.Presenter);

    using SKSurface view = SKSurface.Create(
        new SKImageInfo(640, 360, SKColorType.Bgra8888, SKAlphaType.Premul));

    session.Open(args[0]);
    session.Play();

    while (session.State == VideoPlaybackState.Playing)
    {
        view.Canvas.Clear(SKColors.Black);
        presenter.Draw(view.Canvas, SKRect.Create(0, 0, 640, 360));
        Thread.Sleep(5);
    }

    using SKImage picture = view.Snapshot();
    using SKData png = picture.Encode(SKEncodedImageFormat.Png, 100);
    using FileStream file = File.Create("frame.png");
    png.SaveTo(file);

    // A video codec still has to be registered for anything but uncompressed
    // content - see the playback library's own AGENT-README.txt - and
    // CodeBrixAudioOpus.Register() has to be called for Opus audio.


PERFORMANCE TIPS
================
  * SET ComposeOffThread IN AN APPLICATION WITH A USER INTERFACE, if it tells the
    presenter before it destroys its device. It takes nearly all the video costs
    off the drawing thread.

  * OTHERWISE LEND THE PRESENTER YOUR RECORDER if you draw the window with one of
    your own: UseGpu(context, recorder). It saves a submission for every video
    frame. The two do not add up: a lent recorder switches ComposeOffThread off.

  * CALL Draw, NOT CurrentImage, IN A PAINT LOOP. Draw blits the composition
    surface with no copy. CurrentImage copies it, which costs an image per
    frame.

  * CaptureComposedFrame WAITS FOR THE DEVICE on the graphics path, because its
    pixels have to come back to the processor. It is a screenshot, not something
    to call for every frame.

  * REUSE THE IMAGES A LAYER DRAWS. An image in host memory is uploaded the
    first time a layer draws it and kept while it is in use, so a logo held in a
    field costs one upload and a new SKImage every frame costs one every frame.

  * ONE PRESENTER PER VIDEO, KEPT ALIVE. It holds the composition surface, the
    pooled pixel buffer and the compiled shaders. Creating one per frame throws
    all three away every frame.

  * WATCH SurfaceAllocations. It should settle once playback is warm and stay
    there. If it keeps climbing, the frame size is changing - which is legitimate for adaptive
    content and is a defect for anything else.

  * THE PROCESSOR PATH IS NOT SLOW. 1080p 8-bit 4:2:0 converts in about three
    milliseconds on a current x64 laptop core, which clears a 60-per-second
    budget with room. What is expensive is AllowEffectsOnCpu, which adds a
    per-pixel table lookup of roughly the same cost again.

  * EDIT THE EFFECT CHAIN RARELY. Composing it walks tens of thousands of grid
    nodes. That is nothing once, and noticeable every frame. Change a
    parameter by replacing the effect, not by editing the list twice a second.

  * A BIGGER EffectLutSize BUYS FIDELITY FOR HARD STEPS ONLY. 33 nodes is
    exact enough for any smooth grade. A chain with a posterise or a key in it
    wants more; nothing else does.

  * DRAW THE OVERLAYS YOU NEED, WHEN YOU NEED THEM. Layers cost ordinary Skia
    drawing on both paths, and an empty Layers list with no Composing handler
    costs nothing at all.


COMMON PITFALLS TO AVOID
========================
  * DO NOT DRAW FROM THE Invalidated HANDLER. It is raised on the decode
    thread or the presenter's own. Mark the view dirty and return; draw when your
    host asks you to. Do not wait for the drawing thread there either.

  * DO NOT DISPOSE CurrentImage. The presenter owns it and replaces it at the
    next frame. Dispose what CaptureComposedFrame gives you instead - that one
    is yours.

  * DO NOT SHARE ONE PRESENTER BETWEEN TWO THREADS. Present and Attach are safe
    from anywhere; everything that touches the surface - Update, Draw,
    CurrentImage, CaptureComposedFrame - belongs to one thread, the one that
    owns the graphics context. So do UseGpu, RenderPath and ComposeOffThread. The
    presenter's own thread changes nothing about that.

  * DO NOT ASSUME THE GRAPHICS PATH IS RUNNING. With the default GpuAuto it
    might not be, and nothing will tell you unless you ask. Read
    ActiveRenderPath, or say GpuNoFallback and mean it.

  * DO NOT EXPECT EFFECTS TO APPLY ON THE PROCESSOR PATH. They are ignored,
    silently and on purpose, unless AllowEffectsOnCpu is set. EffectsActive is
    the property that tells you the truth.

  * DO NOT DRAW INTO A CANVAS OF ANOTHER CONTEXT, OR A HOST-MEMORY CANVAS, once
    a context is supplied. To save what is showing, use CaptureComposedFrame;
    to go back to host-memory canvases, call UseGpu(null).

  * DO NOT COMPOSE ON A LENT RECORDER OUTSIDE YOUR FRAME. After
    UseGpu(context, recorder) the presenter submits nothing itself: a frame
    composed in a timer or for a hidden window waits in your recorder, with its
    uploads, until you submit it.

  * DO NOT EXPECT THE PRESENTER TO NOTICE A LOST DEVICE. On WebGPU
    SKGraphiteContext.IsDeviceLost stays false, so only you can know: listen to
    your device's lost callback, then call UseGpu with the new context (and
    recorder), or UseGpu(null) to go on without one.

  * WITH ComposeOffThread, DO NOT DESTROY THE WebGPU DEVICE UNDER THE PRESENTER.
    WebGpu.DeviceDestroy frees the device's upload memory at once, also while the
    presenter's thread writes into it, and that ends the process. The presenter
    cannot prevent it: a reference to the device does not keep the memory, and
    WebGPU tells only whoever made the device. Call UseGpu(null) first, or dispose
    the presenter: both return when the thread is done with the device. A device
    that is LOST, and one whose last reference you give up (DeviceRelease,
    WebGpuDevice.Dispose), are no danger.

  * DO NOT DISPOSE AN SKGraphiteContext YOU GAVE THE PRESENTER WHILE IT IS STILL
    DRAWING. The presenter does not own it and cannot know. Call
    UseGpu(null) first, or dispose the presenter first.

  * DO NOT HAND IT A SkiaSharp CANVAS. The names are the same and the types are
    not. An application that draws with SkiaSharp takes
    CodeBrix.VideoPlayback.Skia.

  * DO NOT EXPECT A BLACK BACKGROUND BEHIND A TRANSPARENT VIDEO. Draw blends a
    master file's premultiplied frames over what your canvas already holds;
    clear it to the colour you want shown through first - and remember that
    CaptureComposedFrame and CurrentImage hand back premultiplied pixels with
    real alpha too.

  * DO NOT FORGET THE CodeBrix.GraphicsCore PLATFORM PACKAGE. Without it the
    first drawing call throws GraphicsCoreNativeLibraryException, whose message
    names the package to add.

  * DO NOT FORGET THE AUDIO ENGINE PACKAGE. This package references only
    CodeBrix.Audio.Core, which has no native audio engine. Until the application
    adds CodeBrix.Audio.MitLicenseForever, its sessions are silent or fail when
    the audio device is opened.

  * DO NOT FORGET CodeBrixAudioOpus.Register() FOR OPUS AUDIO. Referencing the
    package is not enough; nothing is discovered by reflection anywhere in this
    family. A file with Opus audio and no registration fails with a message
    that says exactly this.


WHAT THIS PACKAGE DOES NOT DO
=============================
  * IT IS NOT A VIEW. There is no window and no control here. Your application
    owns the window and its canvas; this fills it.

  * IT DOES NOT DECODE ANYTHING. The playback library demultiplexes and a codec
    package decodes. This package draws what comes out.

  * IT DOES NOT CREATE A GRAPHICS CONTEXT. Contexts belong to windows, and this
    package has no window. Hand it one that your host already has.

  * IT DOES NOT TONE-MAP HIGH-DYNAMIC-RANGE CONTENT. A PQ or HLG frame is
    converted with its own colour matrix and its transfer curve ignored, on
    both paths. An effect of your own can do better on the graphics path.

  * IT DOES NOT RENDER CAPTIONS. The playback session gives you the active
    cues; drawing them is a layer, and a short one. Text rendering is a
    decision about typefaces and positioning that belongs to the application.

  * IT DOES NOT DO NEIGHBOURHOOD EFFECTS. Blurs, sharpens, warps and scalers
    are not colour lookups and cannot be composed into one. Draw them as a
    layer, with Skia's own filters.

  * IT DOES NOT RECORD. CaptureComposedFrame gives you a picture at a time; a
    recorder is an authoring tool, and authoring lives elsewhere in this
    family.

  * IT DOES NOT HOLD THE PIECES A PRESENTER IS MADE OF. The render-path enums,
    the composition context, the statistics, the upload fence, the effect chain
    and the letterbox arithmetic all live in the drawing-free playback library,
    so that a presenter built on some other drawing library shares them rather
    than copying them. This package is the CodeBrix.GraphicsCore half and nothing
    else.


WORKING EXAMPLES ON GITHUB
==========================
  https://github.com/ellisnet/CodeBrix.VideoPlayback

  samples/SimpleCbxVideoPlayer
      The same player twice: SimpleCbxVideoPlayer.GraphicsCore, built on this
      package with its own window and draw loop, and SimpleCbxVideoPlayer.Skia,
      built on CodeBrix.VideoPlayback.Skia. Run them side by side to compare the
      two; each shows the same line of playback statistics.

  tests/CodeBrix.VideoPlayback.GraphicsCore.Tests
      Every part of this package, exercised: the letterbox arithmetic, the
      render-path rules, the composition surface, the layers, recomposing a
      paused picture, and the colour shader measured pixel for pixel against
      the playback library's own converter, on the graphics device and at 8, 10
      and 12 bits. HeadlessGraphicsContext.cs there is a complete example of
      making a context with no window. The effect chain, the upload fence
      and the letterbox arithmetic are exercised in
      tests/CodeBrix.VideoPlayback.Tests, where they now live.


QUICK REFERENCE CARD
====================
TASK                                  CALL
------------------------------------  ------------------------------------------
Show a session's video                presenter.Attach(session.Presenter)
Paint it                              presenter.Draw(canvas, rect, stretch)
Paint it letterboxed                  presenter.Draw(canvas, rect)
Hand over a frame directly            presenter.Present(frame)
Use the graphics device               new GraphicsCoreVideoPresenter(context)
                                        or UseGpu(context)
Save a submission per video frame     UseGpu(context, recorder)
Keep the copying off the UI thread    presenter.ComposeOffThread = true
Go before the device is destroyed     presenter.UseGpu(null)
Insist on the graphics device         RenderPath = VideoRenderPath.GpuNoFallback
Force the processor                   RenderPath = VideoRenderPath.Cpu
Ask what is running                   presenter.ActiveRenderPath
Be told when it changes               presenter.RenderPathChanged
Add a colour grade                    Effects.Add(LutEffect.FromCubeFile(path))
Dial a grade back                     Effects.Add(LutEffect.FromCubeFile(path, 60))
Add a grade of your own               Effects.Add(new LutEffect(new Lut3D(size, values)))
Apply grades without a graphics card  AllowEffectsOnCpu = true
Trade grade accuracy for speed        EffectInterpolation = LutInterpolation.Trilinear
Ask whether grades are applied        presenter.EffectsActive
See the composed grade                presenter.GetResultantLut()
Show a grade edited while paused      presenter.Recompose()
Draw over the video                   Layers.Add(myLayer) / Composing += handler
Compose first, lay out, then paint    presenter.Update() ... presenter.DrawComposedFrame(...)
Take a screenshot                     using SKImage p = presenter.CaptureComposedFrame()
Composite it yourself                 presenter.CurrentImage
Repaint when a frame arrives          presenter.Invalidated
Know what is showing                  CurrentFrameNumber, CurrentTimestamp
Check nothing is leaking              presenter.GetStatistics().SurfaceAllocations
Where is this video pixel on screen   GraphicsCoreVideoPresenter.ComputeDestinationRect(...)
Turn a layer's rectangle into an      context.VideoRect.ToSKRect()
  SKRect
================================================================================
