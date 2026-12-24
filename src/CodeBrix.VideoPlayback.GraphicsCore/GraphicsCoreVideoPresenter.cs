using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.VideoPlayback.Color;
using CodeBrix.VideoPlayback.Color.Luts;
using CodeBrix.VideoPlayback.Decoding;
using CodeBrix.VideoPlayback.Effects;
using CodeBrix.VideoPlayback.Frames;
using CodeBrix.VideoPlayback.Presentation;
using CodeBrix.VideoPlayback.Rendering;
using CodeBrix.VideoPlayback.GraphicsCore.Composition;
using CodeBrix.VideoPlayback.GraphicsCore.Internal;

namespace CodeBrix.VideoPlayback.GraphicsCore;

/// <summary>
/// Draws decoded video through CodeBrix.GraphicsCore: it takes the newest frame, composes it on an off-screen surface -
/// on the graphics device or on the processor - lets the application draw over it, and blits the result into
/// whatever canvas the application owns.
/// </summary>
/// <remarks>
/// <para>
/// <b>The shape of it.</b> The presenter never draws to a window. It owns an off-screen
/// <see cref="SKSurface" />, draws the video into it as a base layer, runs <see cref="Layers" /> and the
/// <see cref="Composing" /> event over the top, and then <see cref="Draw" /> blits that surface into the
/// application's canvas with the letterboxing the <see cref="VideoStretch" /> asks for. That indirection is
/// the whole point: an off-screen surface is a canvas anybody can draw on, which is what makes subtitles,
/// heads-up overlays, annotation and picture-over-picture possible without this class knowing about any of
/// them. <see cref="CaptureComposedFrame" /> hands back what was composed, which is a screenshot - and, one
/// day, a recording.
/// </para>
/// <para>
/// <b>Two render paths, both first class.</b> On the graphics path the three planes are uploaded as
/// textures and ONE shader does the colour conversion and the whole effect chain in a single
/// pass, at full sample precision. On the processor path the core's vector converter turns the frame into
/// BGRA pixels straight into the composition surface's own memory, with no copy at all. Neither is a
/// degraded version of the other: the processor path is the right answer on a machine with no usable
/// graphics device, and it is a tested, benchmarked configuration.
/// <see cref="RenderPath" /> says which one you want and what to do if it cannot be had;
/// <see cref="ActiveRenderPath" /> says which one is running.
/// </para>
/// <para>
/// <b>Threading.</b> <see cref="Present" /> and <see cref="Attach" /> may be called from any thread.
/// Everything that touches the surface - <see cref="Update" />, <see cref="Draw" />,
/// <see cref="CurrentImage" />, <see cref="CaptureComposedFrame" /> - must be called from ONE thread, the
/// thread that owns the graphics context. So must the changes of mode: <see cref="ComposeOffThread" />,
/// <see cref="RenderPath" /> and <c>UseGpu</c>. <see cref="Invalidated" /> is raised on another thread, the one that
/// posted the frame or the presenter's own: mark the view dirty there and draw later.
/// </para>
/// <para>
/// <b>What it allocates.</b> Nothing per frame on the processor path once it is warm, and there is a test
/// that fails if that stops being true. The graphics path allocates a handful of small wrapper objects per
/// frame, because the drawing API offers no way to refill an existing texture from host memory.
/// </para>
/// <para>
/// <b>Graphite.</b> The graphics path is Skia's Graphite renderer on the application's WebGPU device. The
/// presenter needs only the application's <see cref="SKGraphiteContext" />: it makes a recorder of its own, and
/// every composition is recorded, inserted and submitted before <see cref="Draw" /> touches the application's
/// canvas, so the application's own recording always finds the finished picture. An application can choose one of
/// two other ways, and change between all of them while a video plays:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <b>On its own recorder</b>, lent with <see cref="UseGpu(SKGraphiteContext, SKGraphiteRecorder)" />. The compositions
/// are then part of the application's own recording and nothing is submitted for the video alone. They still
/// happen on the drawing thread, inside the paint.
/// </description></item>
/// <item><description>
/// <b>Off the drawing thread</b>, with <see cref="ComposeOffThread" />. A thread of the presenter's own composes, and the
/// paint only draws the finished picture. It takes the most work off the drawing thread, and asks the application to say
/// so before it destroys the device.
/// </description></item>
/// </list>
/// <para>
/// A lent recorder comes first: while there is one, <see cref="ComposeOffThread" /> waits.
/// </para>
/// </remarks>
public sealed partial class GraphicsCoreVideoPresenter : IDisposable
{
    /// <summary>The default number of nodes along each axis of the composed effect lookup table.</summary>
    /// <remarks>
    /// Thirty-three is the size the ".cube" convention settled on, and is enough for any smooth colour
    /// change: 35,937 nodes, a 1089-by-33 atlas, 143 kilobytes of texture. The number itself lives on
    /// <see cref="EffectComposer.DefaultSize" /> in the playback library, so a chain composed with no
    /// presenter anywhere near it lands on the same grid this one uses.
    /// </remarks>
    public const int DefaultEffectLutSize = EffectComposer.DefaultSize;

    private static readonly SKSamplingOptions BlitSampling =
        new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);

    private static int cpuEffectWarningIssued;

    private readonly VideoFramePresenter ownMailbox = new VideoFramePresenter();
    private readonly ObservableCollection<IVideoFrameEffect> effects = new ObservableCollection<IVideoFrameEffect>();
    private readonly ObservableCollection<IVideoLayer> layers = new ObservableCollection<IVideoLayer>();
    private readonly BgraFrameBufferPool bgraPool = new BgraFrameBufferPool();
    private readonly YuvSurfaceRenderer renderer = new YuvSurfaceRenderer();

    private volatile VideoFramePresenter source;  // the worker reads it too
    private SKGraphiteContext graphiteContext;
    private SKGraphiteRecorder hostRecorder;      // what the application supplied, or null
    private int hostRecorderThread;               // where the first composition on it ran; 0 before that
    private SKGraphiteContext recorderContext;
    private SKGraphiteRecorder recorder;          // what is drawn through now: the application's or this presenter's
    private bool ownsRecorder;
    private OverlayImageCache overlayImages;      // only with a recorder of its own

    // Surfaces made on a recorder of the application's that was replaced since. See RetireSurfaces.
    private readonly List<(SKGraphiteRecorder Recorder, SKSurface Surface)> retiredSurfaces =
        new List<(SKGraphiteRecorder, SKSurface)>();
    private bool contextChanged;
    private VideoRenderPath renderPath = VideoRenderPath.GpuAuto;
    private VideoRenderBackend activeBackend = VideoRenderBackend.Cpu;
    private bool backendResolved;
    private bool renderPathReported;
    private string resolvedReason = string.Empty;
    private string processorCause = string.Empty;

    // Under GpuAuto: why the device could not compose a video, and the shape of that video. Null while it can.
    private string deviceRefusal;
    private (int Width, int Height, VideoPixelLayout Layout, int BitDepth, bool Alpha) refusedShape;
    private bool allowEffectsOnCpu;
    private bool effectsChainDirty = true;
    private bool effectsActive;
    private int effectLutSize = DefaultEffectLutSize;

    private LutInterpolation effectInterpolation = LutInterpolation.Tetrahedral;

    private EffectComposer composer;
    private Lut3D resultantLut;
    private SKBitmap lookupAtlas;
    private SKImage lookupAtlasImage;

    private SKSurface surface;
    private BgraFrameBuffer cpuSurfaceBuffer;
    private VideoRenderBackend surfaceBackend;

    // On the graphics path compositions take turns between two surfaces, so the picture an application has
    // drawn but not yet submitted is not the one the next frame is composed on. No copy is made of either.
    private SKSurface restingSurface;
    private int surfaceWidth;
    private int surfaceHeight;
    private SKImage cachedImage;

    private VideoFrame composedFrame;
    private bool hasComposition;
    private int displayWidth;
    private int displayHeight;
    private TimeSpan lastTimestamp;
    private long lastFrameNumber = -1;

    private long framesComposed;
    private long framesDrawn;
    private long surfaceAllocations;
    private long effectCompositions;

    private bool disposed;

    /// <summary>Creates a presenter with no graphics context, which starts on the processor path.</summary>
    /// <remarks>
    /// Hand it a context later with <see cref="UseGpu(SKGraphiteContext)" /> and it moves to the graphics path at the next
    /// frame.
    /// </remarks>
    public GraphicsCoreVideoPresenter()
    {
        source = ownMailbox;
        source.Invalidated += OnSourceInvalidated;
        effects.CollectionChanged += OnEffectsChanged;
    }

    /// <summary>Creates a presenter that draws on a graphics context the application owns.</summary>
    /// <param name="graphicsContext">
    /// The context to render on. The presenter does NOT take ownership of it and never disposes it; it must
    /// outlive the presenter and must be used from the thread that draws.
    /// </param>
    public GraphicsCoreVideoPresenter(SKGraphiteContext graphicsContext)
        : this()
    {
        graphiteContext = graphicsContext;
    }

    /// <summary>
    /// Raised when there is a new picture to show and the view should repaint.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It is raised on the thread that posted the frame - the decode thread - or, while the presenter composes on a
    /// thread of its own (<see cref="ComposeOffThread" />), on that one when the picture is ready. So a handler must do
    /// the least possible: mark the view dirty, ask for a repaint, and return. Drawing belongs on the drawing thread,
    /// which then calls <see cref="Draw" />.
    /// </para>
    /// <para>
    /// A handler must never wait for the drawing thread: <see cref="Dispose" /> waits there for the presenter's thread
    /// to end.
    /// </para>
    /// </remarks>
    public event EventHandler Invalidated;

    /// <summary>Raised when the presenter settles on a render path, and again whenever it changes.</summary>
    public event EventHandler<VideoRenderPathChangedEventArgs> RenderPathChanged;

    /// <summary>
    /// Raised after the video and every registered layer have been drawn on the composition surface, and
    /// before it is blitted - the ad-hoc alternative to writing a <see cref="IVideoLayer" />.
    /// </summary>
    /// <remarks>
    /// Raised on the drawing thread, inside the composition. The canvas is valid only for the duration of
    /// the call. While there is a handler everything is composed on the drawing thread, also with
    /// <see cref="ComposeOffThread" />.
    /// </remarks>
    public event EventHandler<VideoComposingEventArgs> Composing;

    /// <summary>
    /// The mailbox this presenter takes frames from - either one it was <see cref="Attach">attached</see> to
    /// or its own.
    /// </summary>
    public VideoFramePresenter Source => source;

    /// <summary>True when the presenter is reading a mailbox somebody else owns.</summary>
    public bool IsAttached => !ReferenceEquals(source, ownMailbox);

    /// <summary>The graphics context the presenter renders on, or null when it has none.</summary>
    public SKGraphiteContext GraphicsContext => graphiteContext;

    /// <summary>
    /// The application's recorder the presenter composes on, or null when it uses a recorder of its own or none.
    /// </summary>
    /// <remarks>See <see cref="UseGpu(SKGraphiteContext, SKGraphiteRecorder)" />.</remarks>
    public SKGraphiteRecorder GraphicsRecorder => hostRecorder;

    /// <summary>Which render path to use, and what to do when the graphics one is unavailable.</summary>
    /// <remarks>
    /// <para>
    /// Changing this takes effect at the next composition. The change is announced through
    /// <see cref="RenderPathChanged" /> once it has actually happened.
    /// </para>
    /// <para>
    /// <see cref="VideoRenderPath.GpuAuto" /> also covers a device that is there but cannot compose this one
    /// video - a picture larger than its largest texture, say, or a context that refuses the finished recording or will
    /// not make a recorder. That video moves to the processor, starting with
    /// the frame that was refused, and <see cref="RenderPathChanged" /> says why. It is the same whichever thread
    /// composed the frame (<see cref="ComposeOffThread" />). The device is tried again when
    /// a video of another size or format arrives, and after <see cref="UseGpu(SKGraphiteContext)" /> or a change
    /// of this property.
    /// </para>
    /// </remarks>
    public VideoRenderPath RenderPath
    {
        get => renderPath;
        set
        {
            if (renderPath == value) return;
            LeaveWorkerKeepingItsPicture();
            renderPath = value;
            deviceRefusal = null;
            renderPathReported = false;
            effectsChainDirty = true;
        }
    }

    /// <summary>Which render path is actually running.</summary>
    /// <remarks>
    /// Until the first composition this reports what the presenter WOULD choose, without committing to it and
    /// without raising <see cref="RenderPathChanged" />.
    /// </remarks>
    public VideoRenderBackend ActiveRenderPath => backendResolved ? activeBackend : PeekBackend();

    /// <summary>The start-up line most recently written about the render path, or null before the first.</summary>
    internal string LastRenderPathReport { get; private set; }

    /// <summary>How many start-up lines about the render path this presenter has written.</summary>
    internal int RenderPathReportCount { get; private set; }

    /// <summary>For tests: what the context answers to the next recording. Null, or Success, asks the context itself.</summary>
    internal Func<SKGraphiteInsertStatus> InsertStatusForTests { get; set; }

    /// <summary>For tests: whether the context refuses to make a recorder. Null asks the context itself.</summary>
    internal Func<bool> RecorderRefusalForTests { get; set; }

    /// <summary>True when the configured <see cref="Effects" /> are actually being applied.</summary>
    /// <remarks>
    /// False with a non-empty chain means the presenter is on the processor path and
    /// <see cref="AllowEffectsOnCpu" /> is not set, so the effects are being silently ignored - which is the
    /// documented behaviour, not a fault.
    /// </remarks>
    public bool EffectsActive =>
        !disposed && effects.Count > 0 && (ActiveRenderPath == VideoRenderBackend.Gpu || allowEffectsOnCpu);

    /// <summary>
    /// Whether the effect chain should be applied on the processor when the graphics path is unavailable.
    /// False by default.
    /// </summary>
    /// <remarks>
    /// A per-pixel lookup on every frame is roughly as expensive as the colour conversion itself, so turning
    /// this on can halve the frame rate the processor path sustains. It is off by default so that a graphics
    /// fallback degrades in speed by nothing at all; turn it on when the effect chain is the point of the
    /// picture rather than an enhancement of it. The first frame that takes this road is written once per
    /// process to <see cref="Trace" /> as a warning.
    /// </remarks>
    public bool AllowEffectsOnCpu
    {
        get => allowEffectsOnCpu;
        set
        {
            if (allowEffectsOnCpu == value) return;
            allowEffectsOnCpu = value;
            effectsChainDirty = true;
        }
    }

    /// <summary>
    /// The colour effect chain, applied in list order and composed into ONE resultant lookup table.
    /// </summary>
    /// <remarks>
    /// Editing the list marks the chain for recomposition, which happens at the next composition and not per
    /// frame. Order matters: effect two sees the colours effect one produced.
    /// </remarks>
    public ObservableCollection<IVideoFrameEffect> Effects => effects;

    /// <summary>
    /// The overlay layers, drawn in list order on top of the video and beneath the
    /// <see cref="Composing" /> event.
    /// </summary>
    /// <remarks>
    /// They are drawn on the drawing thread. While there is one, everything is composed there, also with
    /// <see cref="ComposeOffThread" />.
    /// </remarks>
    public ObservableCollection<IVideoLayer> Layers => layers;

    /// <summary>The number of nodes along each axis of the composed effect lookup table.</summary>
    /// <remarks>
    /// Larger grids follow a chain containing a hard step more faithfully and cost more texture memory -
    /// the atlas is <c>size * size</c> by <c>size</c> pixels. Changing this recomposes the chain.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The value is below <see cref="Lut3D.MinimumSize" /> or above <see cref="Lut3D.MaximumSize" />.
    /// </exception>
    public int EffectLutSize
    {
        get => effectLutSize;
        set
        {
            if (value < Lut3D.MinimumSize || value > Lut3D.MaximumSize)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    $"The effect lookup grid has between {Lut3D.MinimumSize} and {Lut3D.MaximumSize} nodes a side.");
            }

            if (effectLutSize == value) return;
            effectLutSize = value;
            effectsChainDirty = true;
        }
    }

    /// <summary>
    /// How a colour that falls BETWEEN the nodes of a lookup table is worked out, everywhere in this
    /// presenter's effect chain.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It governs three things at once, on purpose, so that one setting means one thing: how each effect's
    /// own table is sampled while the chain is folded, how the shader reads the resultant table on the
    /// graphics path, and how <see cref="AllowEffectsOnCpu" /> reads it on the processor path. Both render
    /// paths therefore always agree with each other.
    /// </para>
    /// <para>
    /// <see cref="LutInterpolation.Tetrahedral" /> is the default. It is what colour-grading tools and
    /// FFmpeg's <c>lut3d</c> filter do, so a grade shown here and the same grade baked to a ".cube" file for
    /// an encoding pipeline agree to about one level in 255. It holds the neutral axis exactly - a grey the
    /// table leaves grey stays grey - and costs four texture fetches a pixel.
    /// </para>
    /// <para>
    /// <see cref="LutInterpolation.Trilinear" /> is what a graphics card's own texture filter does and costs
    /// two fetches a pixel instead of four. On a smooth grade the two are within a level of each other;
    /// choose it when the per-pixel cost matters more than agreeing with a grading tool.
    /// </para>
    /// <para>Changing this recomposes the chain and repaints.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not one of the two.</exception>
    public LutInterpolation EffectInterpolation
    {
        get => effectInterpolation;
        set
        {
            if (value != LutInterpolation.Tetrahedral && value != LutInterpolation.Trilinear)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "A lookup table is read tetrahedrally or trilinearly.");
            }

            if (effectInterpolation == value) return;
            effectInterpolation = value;
            effectsChainDirty = true;
        }
    }

    /// <summary>True when the next <see cref="Update" /> or <see cref="Draw" /> would show a newer picture.</summary>
    /// <remarks>
    /// A paint often collects a frame whose own repaint request is still on its way. Ask this when that request arrives:
    /// false means the picture is on screen already, and a repaint would show the same one again. Call it on the drawing
    /// thread.
    /// </remarks>
    public bool HasNewerFrame
    {
        get
        {
            if (disposed) return false;
            if (keptFrom != null || source.HasFrame) return true;
            lock (slotGate) return ready != null && !IsOutOfDate(ready);
        }
    }

    /// <summary>True once a frame has been composed and there is something to draw.</summary>
    public bool HasComposedFrame => hasComposition;

    /// <summary>The coded width of the frame most recently composed, or zero before the first one.</summary>
    public int ComposedWidth => surfaceWidth;

    /// <summary>The coded height of the frame most recently composed, or zero before the first one.</summary>
    public int ComposedHeight => surfaceHeight;

    /// <summary>The width the composed frame should be SHOWN at, once its pixel aspect ratio is applied.</summary>
    public int DisplayWidth => displayWidth;

    /// <summary>The height the composed frame should be SHOWN at, once its pixel aspect ratio is applied.</summary>
    public int DisplayHeight => displayHeight;

    /// <summary>The timestamp of the frame most recently composed.</summary>
    public TimeSpan CurrentTimestamp => lastTimestamp;

    /// <summary>The number of the frame most recently composed, or -1 before the first one.</summary>
    public long CurrentFrameNumber => lastFrameNumber;

    /// <summary>
    /// The composed picture as an image, for an application that would rather composite it itself than let
    /// <see cref="Draw" /> blit it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The presenter OWNS the returned image and replaces it at the next composition, so use it and let it
    /// go - never hold it across a frame and never dispose it. An image you may keep comes from
    /// <see cref="CaptureComposedFrame" />.
    /// </para>
    /// <para>
    /// Reading this allocates an image the first time after each composition, so a caller that reads it every
    /// frame gives up the "nothing per frame" guarantee that <see cref="Draw" /> keeps.
    /// </para>
    /// <para>
    /// Null before the first frame has been composed, and while the picture belongs to a device or recorder that
    /// is gone. A picture larger than the device's largest texture comes back scaled down to fit it.
    /// </para>
    /// </remarks>
    public SKImage CurrentImage
    {
        get
        {
            if (disposed || !hasComposition || surface == null) return null;
            if (surfaceBackend == VideoRenderBackend.Gpu && !IsRecorderUsable()) return null;

            lock (recorderGate)
                return cachedImage ??= surfaceBackend == VideoRenderBackend.Gpu
                    ? CopyComposition()
                    : surface.Snapshot();
        }
    }

    /// <summary>Works out where a picture goes inside a rectangle.</summary>
    /// <param name="destination">The rectangle to fit the picture into.</param>
    /// <param name="contentWidth">The picture's display width.</param>
    /// <param name="contentHeight">The picture's display height.</param>
    /// <param name="stretch">How to fit it.</param>
    /// <returns>
    /// The rectangle the picture should be drawn into. For
    /// <see cref="VideoStretch.UniformToFill" /> and <see cref="VideoStretch.None" /> it can be larger than
    /// <paramref name="destination" />, and the caller is expected to clip.
    /// </returns>
    /// <remarks>
    /// A pure function, exposed because it is the geometry a host view needs in order to answer "where on
    /// screen is this video pixel" - for a click, a caption position, or a hit test. The arithmetic itself
    /// is <see cref="VideoStretchMath.ComputeDestination" /> in the playback library, where every presenter
    /// in the family reads it; this is the <see cref="SKRect" /> spelling of the same answer.
    /// </remarks>
    public static SKRect ComputeDestinationRect(
        SKRect destination,
        int contentWidth,
        int contentHeight,
        VideoStretch stretch) =>
        VideoStretchMath
            .ComputeDestination(
                GraphicsCoreRectangles.FromSKRect(destination),
                contentWidth,
                contentHeight,
                stretch)
            .ToSKRect();

    /// <summary>Reads frames from somebody else's mailbox - a playback session's, normally.</summary>
    /// <param name="presenter">
    /// The mailbox to read. The presenter does NOT take ownership of it; the session that made it disposes
    /// it.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="presenter" /> is null.</exception>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <example>
    /// <code>
    /// VideoPlaybackSession session = new VideoPlaybackSession();
    /// GraphicsCoreVideoPresenter view = new GraphicsCoreVideoPresenter();
    /// view.Attach(session.Presenter);
    /// </code>
    /// </example>
    public void Attach(VideoFramePresenter presenter)
    {
        if (presenter == null) throw new ArgumentNullException(nameof(presenter));
        ThrowIfDisposed();

        if (ReferenceEquals(presenter, source)) return;

        source.Invalidated -= OnSourceInvalidated;
        if (ReferenceEquals(source, ownMailbox)) ownMailbox.Clear();

        source = presenter;
        source.Invalidated += OnSourceInvalidated;
        wake.Set();
    }

    /// <summary>Stops reading somebody else's mailbox and goes back to this presenter's own.</summary>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    public void Detach()
    {
        ThrowIfDisposed();
        if (!IsAttached) return;

        source.Invalidated -= OnSourceInvalidated;
        source = ownMailbox;
        source.Invalidated += OnSourceInvalidated;
    }

    /// <summary>Hands a frame straight to the presenter, without a playback session in between.</summary>
    /// <param name="frame">
    /// The frame to show. The presenter takes its own reference; the caller keeps and disposes its own.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="frame" /> is null.</exception>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <remarks>
    /// The frame goes into whichever mailbox the presenter is reading, so it replaces anything waiting there
    /// - the newest frame always wins, exactly as it does during playback.
    /// </remarks>
    public void Present(VideoFrame frame)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        ThrowIfDisposed();
        source.Post(frame);
    }

    /// <summary>Moves the presenter onto a graphics context.</summary>
    /// <param name="graphicsContext">
    /// The context to render on, or null to go back to the processor path. The presenter does NOT take
    /// ownership: it never disposes the context, which must outlive it and must be used from the drawing
    /// thread.
    /// </param>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <remarks>
    /// <para>
    /// The change takes effect at the next <see cref="Update" /> or <see cref="Draw" />, which allocates a new
    /// composition surface. A picture that is already on screen is composed again on the new context, so a
    /// paused video survives the change.
    /// </para>
    /// <para>
    /// <b>It waits for the presenter's own thread</b> (<see cref="ComposeOffThread" />) to be done with the old context.
    /// So call it with null before you destroy a device.
    /// </para>
    /// <para>
    /// <b>The context goes with the canvas.</b> Once a context is supplied, the canvases given to
    /// <see cref="Draw" /> must belong to surfaces of that same context, whichever
    /// <see cref="RenderPath" /> is chosen. To draw into a host-memory canvas, supply no context. A picture that
    /// is readable anywhere comes from <see cref="CaptureComposedFrame" />.
    /// </para>
    /// </remarks>
    public void UseGpu(SKGraphiteContext graphicsContext)
    {
        ThrowIfDisposed();
        if (ReferenceEquals(graphiteContext, graphicsContext) && hostRecorder == null) return;

        SetDevice(graphicsContext, null);
    }

    /// <summary>
    /// Moves the presenter onto a graphics context and lets it compose on the application's own recorder.
    /// </summary>
    /// <param name="graphicsContext">The context the recorder was made by.</param>
    /// <param name="recorder">
    /// The recorder the application draws the canvases given to <see cref="Draw" /> with. The presenter does NOT
    /// take ownership of either and never disposes them.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="graphicsContext" /> or <paramref name="recorder" /> is null. To go back to a recorder of the
    /// presenter's own call <see cref="UseGpu(SKGraphiteContext)" />, and to the processor the same with null.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <remarks>
    /// <para>
    /// <b>It comes before <see cref="ComposeOffThread" />.</b> A recorder belongs to one thread, so while the presenter has
    /// the application's, everything is composed on the drawing thread. The property keeps its value and applies again
    /// after <see cref="UseGpu(SKGraphiteContext)" />.
    /// </para>
    /// <para>
    /// <b>What it saves.</b> With <see cref="UseGpu(SKGraphiteContext)" /> every composition is a recording and a
    /// submission of its own. Here the uploads, the colour shader and the overlays go into the recording the
    /// application is making anyway, just before the picture is drawn, and the application's own submission
    /// carries them. The presenter never snaps, inserts or submits - except in
    /// <see cref="CaptureComposedFrame" />, which cannot read what was not handed over.
    /// </para>
    /// <para>
    /// <b>What the application promises.</b> It calls <see cref="Update" />, <see cref="Recompose" />,
    /// <see cref="Draw" />, <see cref="DrawComposedFrame" /> and <see cref="CurrentImage" /> only when it may draw
    /// with the recorder, always on the thread it uses the recorder on, and it snaps, inserts and submits the
    /// recorder regularly: work composed for a window that is never drawn piles up in it. The recorder needs an
    /// image provider if a layer draws host-memory images, as for the application's own drawing.
    /// </para>
    /// <para>
    /// <b>When the recorder changes</b> - after a lost device, say - call this again with the new one before the
    /// next of those calls. The picture on screen is composed again, and the old recorder is not touched any
    /// more, so it may be gone already.
    /// </para>
    /// <para>
    /// <b>Misuse.</b> A composition on another thread than the first one on this recorder throws
    /// <see cref="InvalidOperationException" />; call this method again to move to another thread. A recorder that
    /// has been disposed counts as a lost device. A recorder that another context made cannot be recognised here,
    /// so make sure of that one yourself.
    /// </para>
    /// </remarks>
    public void UseGpu(SKGraphiteContext graphicsContext, SKGraphiteRecorder recorder)
    {
        if (graphicsContext == null) throw new ArgumentNullException(nameof(graphicsContext));
        if (recorder == null) throw new ArgumentNullException(nameof(recorder));
        ThrowIfDisposed();

        hostRecorderThread = 0;
        if (ReferenceEquals(graphiteContext, graphicsContext) && ReferenceEquals(hostRecorder, recorder)) return;

        SetDevice(graphicsContext, recorder);
    }

    private void SetDevice(SKGraphiteContext graphicsContext, SKGraphiteRecorder recorderOfHost)
    {
        LeaveWorkerKeepingItsPicture();
        graphiteContext = graphicsContext;
        hostRecorder = recorderOfHost;
        deviceRefusal = null;
        contextChanged = true;
        renderPathReported = false;
        effectsChainDirty = true;
    }

    /// <summary>
    /// Settles which render path will be used, raising <see cref="RenderPathChanged" /> if that is news.
    /// </summary>
    /// <returns>The path that will run.</returns>
    /// <exception cref="VideoPlaybackException">
    /// <see cref="RenderPath" /> is <see cref="VideoRenderPath.GpuNoFallback" /> and there is no usable
    /// graphics context.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <remarks>
    /// <see cref="Update" /> and <see cref="Draw" /> call this for you. Call it yourself at start-up to find
    /// out - or to be told - what you are going to get, before the first frame arrives.
    /// </remarks>
    public VideoRenderBackend ResolveRenderPath()
    {
        ThrowIfDisposed();

        VideoRenderBackend wanted;
        string reason;

        if (renderPath == VideoRenderPath.Cpu)
        {
            wanted = VideoRenderBackend.Cpu;
            reason = "the render path is set to Cpu.";
        }
        else if (HasUsableContext() && deviceRefusal == null)
        {
            wanted = VideoRenderBackend.Gpu;
            reason = "a graphics context is available.";
        }
        else if (renderPath == VideoRenderPath.GpuNoFallback)
        {
            throw new VideoPlaybackException(
                graphiteContext == null
                    ? "This video's RenderPath is GpuNoFallback, but there is no graphics device to compose it on: "
                      + "the application's window is not drawn on one, or has not handed it over yet. Set RenderPath "
                      + "to GpuAuto to let the video fall back to the processor."
                    : "This video's RenderPath is GpuNoFallback, and the graphics device it was composed on has been "
                      + "lost or closed. Set RenderPath to GpuAuto to let the video fall back to the processor until "
                      + "the application has a new one.");
        }
        else
        {
            wanted = VideoRenderBackend.Cpu;
            processorCause = graphiteContext == null
                ? "no graphics context was supplied"
                : !HasUsableContext()
                    ? "the graphics context has lost its device"
                    : "the graphics device could not compose this video (" + deviceRefusal.TrimEnd('.') + ")";
            reason = processorCause + ", so the processor path is running instead.";
        }

        resolvedReason = reason;

        if (backendResolved && wanted == activeBackend) return activeBackend;

        activeBackend = wanted;
        backendResolved = true;
        effectsChainDirty = true;
        RenderPathChanged?.Invoke(this, new VideoRenderPathChangedEventArgs(wanted, reason));
        return activeBackend;
    }

    /// <summary>
    /// Takes the newest frame, if there is one, and composes it onto the off-screen surface.
    /// </summary>
    /// <returns>True when a new frame was composed; false when the mailbox was empty.</returns>
    /// <exception cref="VideoPlaybackException">
    /// The graphics path was demanded and cannot be had, or a graphics resource could not be created.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <remarks>
    /// <see cref="Draw" /> calls this first, so most applications never call it. Call it directly when you
    /// want the composition to happen at a moment of your choosing - to capture a frame without drawing one,
    /// say.
    /// </remarks>
    public bool Update()
    {
        ThrowIfDisposed();
        ResolveRenderPath();

        if (MayUseWorker())
        {
            if (TryEnterWorker())
            {
                if (UpdateFromWorker()) return true;
            }
            else if (source.TryTakeLatest(out VideoFrame refused))
            {
                // No recorder for the worker. Composing the frame here reports that, or falls back.
                using (refused) ComposeOrFallBack(refused);
                return true;
            }

            if (ComposeKeptPicture()) return true;

            // Coming from the application's recorder or another context: the picture on screen went with the old one.
            if (surface == null && composedFrame != null) ComposeOrFallBack(composedFrame);
            return false;
        }

        if (workerMayCompose) LeaveWorkerKeepingItsPicture();

        if (!source.TryTakeLatest(out VideoFrame frame)) return ComposeKeptPicture();

        try
        {
            ComposeOrFallBack(frame);
        }
        finally
        {
            frame.Dispose();
        }

        return true;
    }

    // A frame the worker had finished when it was sent away, and nothing newer has come: it has to be shown yet.
    private bool ComposeKeptPicture()
    {
        if (keptFrom == null) return false;
        ComposeOrFallBack(composedFrame);
        return true;
    }

    /// <summary>
    /// Composes the frame that is already on screen again, through whatever the effect chain, the layers and
    /// the render path now say.
    /// </summary>
    /// <exception cref="VideoPlaybackException">
    /// The graphics path was demanded and cannot be had, or a graphics resource could not be created.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <remarks>
    /// <para>
    /// <b>What it is for.</b> Editing <see cref="Effects" /> while playback is PAUSED changes nothing
    /// visible, because the picture is only ever built when a frame arrives and none is coming. This builds
    /// it again from the frame the presenter is still holding, so a grade the user just dialled in reaches
    /// the screen at once. <see cref="CurrentImage" /> and <see cref="CaptureComposedFrame" /> then hand
    /// back the new picture, and <see cref="Invalidated" /> is raised so the host view repaints.
    /// </para>
    /// <para>
    /// It is a full composition and it counts as one: <see cref="GetStatistics" /> sees
    /// <c>FramesComposed</c> rise, and <c>EffectCompositions</c> too whenever the chain actually needed
    /// folding again. Changing <see cref="Layers" /> or the <see cref="Composing" /> handler alone does not
    /// need this - those are drawn on every composition anyway - but it is the way to make THAT reach a
    /// paused screen as well.
    /// </para>
    /// <para>
    /// <b>Nothing calls it for you.</b> An edit to <see cref="Effects" /> marks the chain dirty and stops
    /// there, deliberately: the collection is edited on whatever thread the application likes, while a
    /// composition must happen on the thread that owns the graphics context, and a chain built up in several
    /// steps would otherwise recompose once per step. So edit the chain, then call this - on the drawing
    /// thread, like <see cref="Update" /> and <see cref="Draw" />.
    /// </para>
    /// <para>
    /// It does NOT collect a newer frame; that is <see cref="Update" />'s job. Before the first frame has
    /// been composed it does nothing at all - ask <see cref="HasComposedFrame" /> beforehand if the
    /// difference matters.
    /// </para>
    /// </remarks>
    public void Recompose()
    {
        ThrowIfDisposed();

        VideoFrame frame = composedFrame;
        if (frame == null) return;

        ComposeOrFallBack(frame);
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Draws the composed video into a canvas.</summary>
    /// <param name="canvas">The canvas to draw into - the host view's.</param>
    /// <param name="destination">The rectangle in that canvas the video should occupy.</param>
    /// <param name="stretch">How to fit the picture into the rectangle. Letterboxed by default.</param>
    /// <exception cref="ArgumentNullException"><paramref name="canvas" /> is null.</exception>
    /// <exception cref="VideoPlaybackException">
    /// The graphics path was demanded and cannot be had, or a graphics resource could not be created.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <remarks>
    /// <para>
    /// This collects the newest frame first, so calling it from a paint handler is all an application has to
    /// do. Nothing is drawn until a frame has arrived.
    /// </para>
    /// <para>
    /// The canvas is clipped to <paramref name="destination" /> and its state is restored before the call
    /// returns.
    /// </para>
    /// </remarks>
    public void Draw(SKCanvas canvas, SKRect destination, VideoStretch stretch = VideoStretch.Uniform)
    {
        if (canvas == null) throw new ArgumentNullException(nameof(canvas));
        ThrowIfDisposed();

        Update();
        DrawComposition(canvas, destination, stretch);
    }

    /// <summary>
    /// Draws the picture that is already composed into a canvas, without collecting a newer frame.
    /// </summary>
    /// <param name="canvas">The canvas to draw into - the host view's.</param>
    /// <param name="destination">The rectangle in that canvas the video should occupy.</param>
    /// <param name="stretch">How to fit the picture into the rectangle. Letterboxed by default.</param>
    /// <exception cref="ArgumentNullException"><paramref name="canvas" /> is null.</exception>
    /// <exception cref="VideoPlaybackException">
    /// The device changed, and the picture could not be composed again on the new one.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <remarks>
    /// For a host that calls <see cref="Update" /> itself, to know the size of the picture before it lays it out,
    /// say. <see cref="Draw" /> after <see cref="Update" /> collects once more, and a frame that arrived in between
    /// costs a second composition in one paint. Like <see cref="Draw" /> it draws nothing before the first frame.
    /// </remarks>
    public void DrawComposedFrame(SKCanvas canvas, SKRect destination, VideoStretch stretch = VideoStretch.Uniform)
    {
        if (canvas == null) throw new ArgumentNullException(nameof(canvas));
        ThrowIfDisposed();
        DrawComposition(canvas, destination, stretch);
    }

    private void DrawComposition(SKCanvas canvas, SKRect destination, VideoStretch stretch)
    {
        // A context that arrived, went or changed with no new frame waiting: what is held belongs to the old
        // one, and this canvas belongs to the new one.
        if (contextChanged && composedFrame != null) ComposeOrFallBack(composedFrame);

        if (!hasComposition || surface == null || surfaceWidth <= 0 || surfaceHeight <= 0) return;

        SKRect target = ComputeDestinationRect(destination, displayWidth, displayHeight, stretch);

        canvas.Save();
        canvas.ClipRect(destination, SKClipOperation.Intersect, false);
        canvas.Translate(target.Left, target.Top);
        canvas.Scale(target.Width / surfaceWidth, target.Height / surfaceHeight);
        if (cachedImage != null && (recorder != null || graphiteContext != null))
            canvas.DrawImage(cachedImage, SKRect.Create(surfaceWidth, surfaceHeight), BlitSampling);
        else surface.Draw(canvas, 0f, 0f, BlitSampling, null);
        canvas.Restore();

        framesDrawn++;
    }

    /// <summary>Takes a copy of the composed picture that the caller owns.</summary>
    /// <returns>
    /// A readable image of the composition surface, which the CALLER must dispose, or null when nothing has
    /// been composed yet.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <remarks>
    /// The image is always readable on the processor, whichever path composed it, so its pixels can be
    /// encoded, hashed or written to a file. This is the hook for screenshots, and for recording the composed
    /// output rather than the source. On an application's own recorder (see
    /// <see cref="UseGpu(SKGraphiteContext, SKGraphiteRecorder)" />) it first hands what that recorder holds to
    /// the context, in order, so call it between frames and not while one is being drawn.
    /// </remarks>
    public SKImage CaptureComposedFrame()
    {
        ThrowIfDisposed();
        if (!hasComposition || surface == null) return null;

        SKImageInfo info = new SKImageInfo(surfaceWidth, surfaceHeight, SKColorType.Bgra8888, SKAlphaType.Premul);

        lock (recorderGate)
        if (surfaceBackend == VideoRenderBackend.Gpu) return ReadBack(info)
            ?? throw new VideoPlaybackException("The graphics device did not hand the composed frame back.");

        using SKPixmap pixels = new SKPixmap(info, cpuSurfaceBuffer.Data, cpuSurfaceBuffer.Stride);
        return SKImage.FromPixelCopy(pixels);
    }

    /// <summary>
    /// Composes the effect chain, if it needs it, and hands back the resultant table.
    /// </summary>
    /// <returns>
    /// The single lookup table the whole chain reduces to, or null when the chain is empty. The table is a
    /// copy; changing it changes nothing.
    /// </returns>
    /// <exception cref="ObjectDisposedException">The presenter has been disposed.</exception>
    /// <remarks>
    /// Useful for showing a user what a chain does, for saving a chain as one file, and for testing. It
    /// counts as a composition in <see cref="GetStatistics" /> when it actually recomposes.
    /// </remarks>
    public Lut3D GetResultantLut()
    {
        ThrowIfDisposed();
        if (effects.Count == 0) return null;

        lock (recorderGate)
        if (effectsChainDirty || composer == null || composer.Size != effectLutSize) ComposeEffectChain();
        return resultantLut;
    }

    /// <summary>Takes a snapshot of the presenter's counters.</summary>
    /// <returns>The counters as they stood at the moment of the call.</returns>
    public VideoCompositionStatistics GetStatistics() =>
        new VideoCompositionStatistics(framesComposed, framesDrawn, surfaceAllocations, effectCompositions);

    /// <summary>Sets every counter back to zero. Nothing else changes.</summary>
    public void ResetStatistics()
    {
        framesComposed = 0;
        framesDrawn = 0;
        surfaceAllocations = 0;
        effectCompositions = 0;
    }

    /// <summary>
    /// Releases the composition surface, the pooled pixels, the compiled shaders and the presenter's own
    /// mailbox.
    /// </summary>
    /// <remarks>
    /// The graphics context and any attached mailbox belong to whoever made them and are left alone.
    /// </remarks>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;

        source.Invalidated -= OnSourceInvalidated;
        StopWorker();
        effects.CollectionChanged -= OnEffectsChanged;

        ReleaseSurface();
        DisposeRetiredSurfaces(all: true);
        ReleaseRecorder();

        lookupAtlasImage?.Dispose();
        lookupAtlasImage = null;
        lookupAtlas?.Dispose();
        lookupAtlas = null;

        composedFrame?.Dispose();
        composedFrame = null;

        renderer.Dispose();
        bgraPool.Dispose();
        ownMailbox.Dispose();

        Invalidated = null;
        RenderPathChanged = null;
        Composing = null;
    }

    // With the worker the view is asked to repaint when the picture is ready, not when the frame arrives.
    // The decode thread: workerMayCompose is read once, and LeaveWorker looks at the mailbox after clearing it.
    private void OnSourceInvalidated(object sender, EventArgs args)
    {
        if (workerMayCompose) wake.Set();
        else Invalidated?.Invoke(this, EventArgs.Empty);
    }

    private void OnEffectsChanged(object sender, NotifyCollectionChangedEventArgs args)
    {
        effectsNow = effects.ToArray();
        Interlocked.Increment(ref effectsVersion);
        effectsChainDirty = true;
    }

    private bool HasUsableContext() =>
        IsUsable(graphiteContext) && (hostRecorder == null || hostRecorder.Handle != IntPtr.Zero);

    private bool IsRecorderUsable() =>
        recorder != null && recorder.Handle != IntPtr.Zero && IsUsable(recorderContext);

    // Graphite does not say who used a recorder: two threads on one corrupt it without a word.
    private void RequireHostRecorderThread()
    {
        if (ownsRecorder || recorder == null) return;

        int thread = Environment.CurrentManagedThreadId;
        if (hostRecorderThread == 0) hostRecorderThread = thread;
        if (hostRecorderThread == thread) return;

        throw new InvalidOperationException(
            $"This presenter composes on the application's recorder, which thread {hostRecorderThread} has used so far, "
            + $"and thread {thread} asked it to compose now. A recorder belongs to one thread: call the presenter from "
            + "the drawing thread, or call UseGpu(context, recorder) again after moving the recorder.");
    }

    private static bool IsUsable(SKGraphiteContext context) =>
        context != null && context.Handle != IntPtr.Zero && !context.IsDeviceLost;

    private VideoRenderBackend PeekBackend() =>
        renderPath != VideoRenderPath.Cpu && HasUsableContext() && deviceRefusal == null
            ? VideoRenderBackend.Gpu
            : VideoRenderBackend.Cpu;

    private void ThrowIfDisposed()
    {
        if (disposed) throw new ObjectDisposedException(nameof(GraphicsCoreVideoPresenter));
    }

    // GpuAuto is permission to use the device, not a demand: a device that cannot compose this video hands it to
    // the processor, starting with this frame. GpuNoFallback lets the failure out instead.
    private void ComposeOrFallBack(VideoFrame frame)
    {
        if (deviceRefusal != null && refusedShape != ShapeOf(frame)) deviceRefusal = null;

        VideoRenderBackend backend = ResolveRenderPath();
        ReportRenderPathOnce(backend);

        try
        {
            if (MayUseWorker()) ComposeHere(frame);
            else Compose(frame, backend);
        }
        catch (VideoPlaybackException refusal)
            when (backend == VideoRenderBackend.Gpu && renderPath == VideoRenderPath.GpuAuto)
        {
            FallBack(frame, refusal);
        }
    }

    // The worker, if it was composing, is sent away first. A picture it had finished meanwhile is newer than this frame.
    private void FallBack(VideoFrame frame, VideoPlaybackException refusal)
    {
        deviceRefusal = refusal.Message;
        refusedShape = ShapeOf(frame);
        renderPathReported = false;
        if (LeaveWorkerKeepingItsPicture()) frame = composedFrame;

        VideoRenderBackend backend = ResolveRenderPath();
        ReportRenderPathOnce(backend);
        Compose(frame, backend);
    }

    private static (int, int, VideoPixelLayout, int, bool) ShapeOf(VideoFrame frame) =>
        (frame.Width, frame.Height, frame.Layout, frame.BitDepth, frame.HasAlpha);

    private void Compose(VideoFrame frame, VideoRenderBackend backend)
    {
        effectsActive = effects.Count > 0 && (backend == VideoRenderBackend.Gpu || allowEffectsOnCpu);
        if (effectsActive && (effectsChainDirty || composer == null || composer.Size != effectLutSize))
        {
            ComposeEffectChain();
        }

        EnsureRecorder(mayGoWithout: backend == VideoRenderBackend.Cpu && renderPath == VideoRenderPath.GpuAuto);
        RequireHostRecorderThread();
        EnsureSurface(frame, backend);

        cachedImage?.Dispose();
        cachedImage = null;

        // The pool must not recycle this frame's memory until the upload has actually been handed over, so a
        // fence goes in the buffer's tag before the upload and is signalled after the submit.
        GpuUploadFence fence = null;
        if (backend == VideoRenderBackend.Gpu)
        {
            fence = new GpuUploadFence();
            frame.Buffer.Tag = fence;
        }

        try
        {
            if (backend == VideoRenderBackend.Gpu) ComposeOnGpu(frame);
            else ComposeOnCpu(frame);

            SettleKeptPicture(frame);

            // Recompose() needs the frame that is on screen, so the presenter keeps a reference of its own -
            // taken AFTER the composition, so a frame that threw on the way in is never recomposed. Retaining
            // before releasing the previous one is deliberate: recomposing hands this same frame back in, and
            // releasing first could drop the last reference to the very frame being composed.
            if (!ReferenceEquals(composedFrame, frame))
            {
                VideoFrame previous = composedFrame;
                composedFrame = frame.Retain();
                previous?.Dispose();
            }

            displayWidth = frame.DisplayWidth > 0 ? frame.DisplayWidth : frame.Width;
            displayHeight = frame.DisplayHeight > 0 ? frame.DisplayHeight : frame.Height;
            lastTimestamp = frame.Timestamp;
            lastFrameNumber = frame.FrameNumber;
            hasComposition = true;
            framesComposed++;

            RunOverlays(backend);
            FinishOnDevice(backend);
            contextChanged = false;
        }
        finally
        {
            fence?.Signal();
        }
    }

    // Leaves the finished picture on the graphics device, where any recorder of the context can draw it, and
    // hands the recorded work over: one recording a composition, holding the upload, the shader and the overlays.
    // On the application's recorder there is nothing to hand over: the work is part of its recording.
    private void FinishOnDevice(VideoRenderBackend backend)
    {
        if (recorder == null)
        {
            // The context made no recorder, and yet the application's canvas is on the device. An image of the picture
            // reaches it through the image provider of the application's own recorder.
            if (HasUsableContext()) cachedImage = surface.Snapshot();
            return;
        }

        if (backend == VideoRenderBackend.Gpu)
        {
            SubmitRecording();
            return;
        }

        // The processor path with a context: the application's canvas is on the device, and a device canvas
        // cannot draw host memory.
        SKImageInfo info = new SKImageInfo(surfaceWidth, surfaceHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using SKPixmap pixels = new SKPixmap(info, cpuSurfaceBuffer.Data, cpuSurfaceBuffer.Stride);
        cachedImage = UploadToFit(pixels);
        SubmitRecording();

        if (cachedImage == null)
        {
            throw new VideoPlaybackException(
                $"The graphics device would not hold the composed {surfaceWidth}x{surfaceHeight} picture as a "
                + "texture.");
        }
    }

    // A picture larger than the largest texture is what sends a video here in the first place, so it is scaled
    // down: a texture that size is still larger than any screen.
    private SKImage UploadToFit(SKPixmap pixels)
    {
        int largest = recorder.MaxTextureSize;
        if (pixels.Width <= largest && pixels.Height <= largest)
        {
            using SKImage host = SKImage.FromPixels(pixels);
            return host.ToTextureImage(recorder);
        }

        double scale = Math.Min((double)largest / pixels.Width, (double)largest / pixels.Height);
        using SKBitmap smaller = new SKBitmap(new SKImageInfo(
            Math.Max(1, (int)(pixels.Width * scale)),
            Math.Max(1, (int)(pixels.Height * scale)),
            SKColorType.Bgra8888,
            SKAlphaType.Premul));
        using SKPixmap target = smaller.PeekPixels();
        if (!pixels.ScalePixels(target, BlitSampling)) return null;

        using SKImage scaled = SKImage.FromPixels(target);
        return scaled.ToTextureImage(recorder);
    }

    private void SubmitRecording()
    {
        if (!ownsRecorder)
        {
            SettleSurface();
            return;
        }

        using SKGraphiteRecording recording = recorder.Snap();
        try
        {
            Insert(recording);
        }
        catch (VideoPlaybackException)
        {
            // What was uploaded in that recording never reaches the device, so nothing may count on it.
            renderer.ReleaseUploads();
            overlayImages?.Dispose();
            throw;
        }

        recorderContext.Submit();
    }

    private void Insert(SKGraphiteRecording recording)
    {
        SKGraphiteInsertStatus status = recording == null
            ? SKGraphiteInsertStatus.InvalidRecording
            : InsertStatusForTests?.Invoke() ?? SKGraphiteInsertStatus.Success;
        if (status == SKGraphiteInsertStatus.Success) status = recorderContext.InsertRecording(recording);
        if (status == SKGraphiteInsertStatus.Success) return;

        throw new VideoPlaybackException(
            $"The graphics context would not take the composed frame ({status}). Set RenderPath to Cpu to use "
            + "the processor path instead.");
    }

    // Graphite keeps the last drawing of a surface on the surface until something needs it, and writes it into the
    // recorder's upload memory then - at the latest when the surface is disposed. That memory is gone when somebody has
    // destroyed the device, and a surface disposed after that ended the process. So nothing is left on the surface when a
    // composition ends. There is no call for it alone; a snapshot of one pixel does it, and copies that one pixel.
    private void SettleSurface()
    {
        if (surfaceBackend != VideoRenderBackend.Gpu || surfaceWidth * surfaceHeight <= 1) return;
        surface.Snapshot(new SKRectI(0, 0, 1, 1))?.Dispose();
    }

    // The application replaced its recorder, most likely because its device was lost - which Graphite on WebGPU does not
    // report, so it cannot be asked here. Disposing a surface still speaks to its recorder; once the application has
    // disposed that, it does not any more.
    private void RetireSurfaces()
    {
        if (surface != null) retiredSurfaces.Add((recorder, surface));
        if (restingSurface != null) retiredSurfaces.Add((recorder, restingSurface));
        surface = null;
        restingSurface = null;
    }

    private void DisposeRetiredSurfaces(bool all)
    {
        for (int i = retiredSurfaces.Count - 1; i >= 0; i--)
        {
            if (!all && retiredSurfaces[i].Recorder.Handle != IntPtr.Zero) continue;
            retiredSurfaces[i].Surface.Dispose();
            retiredSurfaces.RemoveAt(i);
        }
    }

    // An image of the composition that later compositions leave alone. It goes through a surface of its own
    // because Graphite does not let one surface be both drawn directly, as Draw does, and snapshotted.
    private SKImage CopyComposition()
    {
        RequireHostRecorderThread();

        SKImageInfo info = new SKImageInfo(surfaceWidth, surfaceHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using SKSurface copy = SKSurface.Create(recorder, info);
        if (copy == null) return null;

        using SKPaint replace = new SKPaint { BlendMode = SKBlendMode.Src };
        surface.Draw(copy.Canvas, 0f, 0f, SKSamplingOptions.Default, replace);
        SKImage image = copy.Snapshot();
        SubmitRecording();
        return image;
    }

    // Waits for the device: this is a screenshot, not something playback does.
    private SKImage ReadBack(SKImageInfo info)
    {
        if (!IsRecorderUsable()) return null;

        if (!ownsRecorder)
        {
            // The application may not have handed the composition over yet, and a read-back sees only what it has.
            RequireHostRecorderThread();
            using SKGraphiteRecording pending = recorder.Snap();
            if (pending != null) recorderContext.InsertRecording(pending);
        }

        SKImage copy = null;
        SKRectI everything = new SKRectI(0, 0, info.Width, info.Height);

        recorderContext.RequestReadPixels(surface, info, everything, result =>
        {
            if (result != null) copy = SKImage.FromPixelCopy(info, result.GetPlaneData(0), result.GetPlaneRowBytes(0));
        });

        recorderContext.Submit(new SKGraphiteSubmitInfo { Sync = true });
        recorderContext.CheckAsyncWorkCompletion();
        return copy;
    }

    // The recorder belongs to one context, and so does everything drawn or uploaded through it.
    // mayGoWithout: a context that will not make one is what sent the video to the processor. The picture then stays in
    // host memory, and the next composition asks the context again.
    private void EnsureRecorder(bool mayGoWithout)
    {
        if (retiredSurfaces.Count > 0) DisposeRetiredSurfaces(all: false);

        SKGraphiteContext wanted = HasUsableContext() ? graphiteContext : null;
        SKGraphiteRecorder lent = wanted == null ? null : hostRecorder;
        if (ReferenceEquals(wanted, recorderContext) && ReferenceEquals(lent, ownsRecorder ? null : recorder)) return;

        if (surfaceBackend == VideoRenderBackend.Gpu)
        {
            if (!ownsRecorder) RetireSurfaces();
            ReleaseSurface();
        }

        cachedImage?.Dispose();
        cachedImage = null;
        ReleaseRecorder();
        if (wanted == null) return;

        if (lent != null)
        {
            recorder = lent;
            recorderContext = wanted;
            return;
        }

        overlayImages = new OverlayImageCache();
        recorder = RecorderRefusalForTests?.Invoke() == true
            ? null
            : wanted.CreateRecorder(-1, overlayImages.FindOrCreate, overlayImages.Dispose);
        if (recorder == null)
        {
            overlayImages = null;
            if (mayGoWithout) return;
            throw new VideoPlaybackException(
                "The graphics context would not make a recorder, so there is nothing to compose the video with. "
                + "Set RenderPath to Cpu and supply no context to use the processor path instead.");
        }

        ownsRecorder = true;
        recorderContext = wanted;
    }

    private void ReleaseRecorder()
    {
        renderer.ReleaseUploads();

        // The recorder empties the overlay cache itself, while it is still alive.
        if (ownsRecorder) recorder?.Dispose();
        recorder = null;
        ownsRecorder = false;
        overlayImages = null;
        recorderContext = null;
    }

    private void RunOverlays(VideoRenderBackend backend)
    {
        EventHandler<VideoComposingEventArgs> composing = Composing;
        if (layers.Count == 0 && composing == null) return;

        VideoCompositionContext context = new VideoCompositionContext(
            VideoRectangle.Create(0f, 0f, surfaceWidth, surfaceHeight),
            surfaceWidth,
            surfaceHeight,
            displayWidth,
            displayHeight,
            lastTimestamp,
            lastFrameNumber,
            backend,
            effectsActive);

        SKCanvas canvas = surface.Canvas;

        foreach (IVideoLayer layer in layers)
        {
            if (layer == null) continue;
            canvas.Save();
            try
            {
                layer.Draw(canvas, context);
            }
            finally
            {
                canvas.Restore();
            }
        }

        if (composing != null)
        {
            canvas.Save();
            try
            {
                composing(this, new VideoComposingEventArgs(canvas, context));
            }
            finally
            {
                canvas.Restore();
            }
        }
    }

    private unsafe void ComposeOnCpu(VideoFrame frame)
    {
        // The converter writes into the surface's own memory rather than through its canvas, which is what
        // makes this path copy-free - and which means the canvas never learns the pixels changed. It caches the
        // image a snapshot handed back and reuses it until something draws, so without this the SECOND and
        // every later frame would be captured as the FIRST one. Discard says exactly what is about to happen:
        // every pixel is replaced, nothing needs preserving.
        surface.Canvas.Discard();

        if (frame.HasAlpha)
        {
            ComposeWithAlphaOnCpu(frame);
            return;
        }

        VideoFrameConverter.ToBgra32(frame, cpuSurfaceBuffer.AsSpan(), cpuSurfaceBuffer.Stride);

        if (!effectsActive || resultantLut == null) return;

        WarnOnceAboutEffectsOnCpu();
        CpuLutApplier.Apply(resultantLut, cpuSurfaceBuffer, effectInterpolation);
    }

    // A master file's frame: the colour is converted and graded while it is still STRAIGHT, and only then
    // multiplied by the alpha plane - a grade applied to premultiplied colour would darken every edge. What
    // lands on the surface is premultiplied BGRA with real opacity, which is what the canvas composites.
    private void ComposeWithAlphaOnCpu(VideoFrame frame)
    {
        Span<byte> pixels = cpuSurfaceBuffer.AsSpan();

        VideoFrameConverter.ToBgra32(
            frame.Y,
            frame.U,
            frame.V,
            frame.Width,
            frame.Height,
            frame.Layout,
            frame.BitDepth,
            frame.Color,
            pixels,
            cpuSurfaceBuffer.Stride);

        if (effectsActive && resultantLut != null)
        {
            WarnOnceAboutEffectsOnCpu();
            CpuLutApplier.Apply(resultantLut, cpuSurfaceBuffer, effectInterpolation);
        }

        VideoFrameConverter.PremultiplyByAlpha(
            frame.A,
            frame.BitDepth,
            frame.Width,
            frame.Height,
            pixels,
            cpuSurfaceBuffer.Stride,
            frame.IsAlphaPremultiplied);
    }

    private void ComposeOnGpu(VideoFrame frame)
    {
        bool useLookup = effectsActive && lookupAtlasImage != null;
        renderer.Render(
            frame,
            surface,
            recorder,
            useLookup ? lookupAtlasImage : null,
            useLookup ? composer.Size : 0,
            effectInterpolation);
    }

    private unsafe void ComposeEffectChain()
    {
        effectsChainDirty = false;
        if (composer == null || composer.Size != effectLutSize) composer = new EffectComposer(effectLutSize);
        else composer.Reset();

        composer.Interpolation = effectInterpolation;

        foreach (IVideoFrameEffect effect in effectsNow)
        {
            effect?.Compose(composer);
        }

        resultantLut = composer.ToLut3D();

        int width = LutAtlas.GetWidth(effectLutSize);
        int height = LutAtlas.GetHeight(effectLutSize);

        if (lookupAtlas == null || lookupAtlas.Width != width || lookupAtlas.Height != height)
        {
            lookupAtlas?.Dispose();
            lookupAtlas = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        }

        LutAtlas.Write(
            composer,
            new Span<byte>((void*)lookupAtlas.GetPixels(), lookupAtlas.ByteCount),
            lookupAtlas.RowBytes);

        lookupAtlas.NotifyPixelsChanged();

        lookupAtlasImage?.Dispose();
        lookupAtlasImage = SKImage.FromBitmap(lookupAtlas);

        effectCompositions++;
    }

    private void EnsureSurface(VideoFrame frame, VideoRenderBackend backend)
    {
        int width = frame.Width;
        int height = frame.Height;

        if (surface != null && surfaceWidth == width && surfaceHeight == height && surfaceBackend == backend)
        {
            // The second surface is made when a second picture is, so a still picture costs one.
            if (backend == VideoRenderBackend.Gpu && hasComposition)
            {
                (surface, restingSurface) = (restingSurface ?? CreateDeviceSurface(width, height), surface);
            }

            return;
        }

        ReleaseSurface();

        SKImageInfo info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);

        if (backend == VideoRenderBackend.Cpu)
        {
            cpuSurfaceBuffer = bgraPool.Rent(width, height);
            surface = SKSurface.Create(info, cpuSurfaceBuffer.Data, cpuSurfaceBuffer.Stride);

            if (surface == null)
            {
                bgraPool.Return(cpuSurfaceBuffer);
                cpuSurfaceBuffer = null;
                throw new VideoPlaybackException(
                    $"CodeBrix.GraphicsCore would not make a {width}x{height} BGRA raster surface over the pooled pixel "
                    + "buffer, so there is nothing to compose the video on.");
            }
        }
        else
        {
            surface = CreateDeviceSurface(width, height);
        }

        surfaceWidth = width;
        surfaceHeight = height;
        surfaceBackend = backend;
        surfaceAllocations++;
        hasComposition = false;
        bgraPool.Trim(width, height);
    }

    private SKSurface CreateDeviceSurface(int width, int height) =>
        SKSurface.Create(recorder, new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul))
        ?? throw new VideoPlaybackException(
            $"The graphics device would not make a {width}x{height} BGRA render target, so there is nothing to "
            + "compose the video on. Set RenderPath to GpuAuto to fall back to the processor path, or Cpu to use "
            + "it outright.");

    private void ReleaseSurface()
    {
        surface?.Dispose();
        surface = null;
        restingSurface?.Dispose();
        restingSurface = null;

        if (cpuSurfaceBuffer != null)
        {
            bgraPool.Return(cpuSurfaceBuffer);
            cpuSurfaceBuffer = null;
        }

        cachedImage?.Dispose();
        cachedImage = null;

        surfaceWidth = 0;
        surfaceHeight = 0;
        hasComposition = false;
    }

    // ONE line per start, written at the first composition - the moment the path is final - rather than when the
    // path is first resolved: a host that draws before it hands over its context resolves the processor path once
    // and then composes every frame on the graphics device, and a line written at that first resolution would name
    // the wrong path. A new context (UseGpu) or a new RenderPath is a new start and earns a new line.
    private void ReportRenderPathOnce(VideoRenderBackend backend)
    {
        if (renderPathReported) return;
        renderPathReported = true;

        string line;
        if (backend == VideoRenderBackend.Gpu)
        {
            line = "CodeBrix.VideoPlayback.GraphicsCore: composing on the GPU, because " + resolvedReason;
        }
        else
        {
            string effects = allowEffectsOnCpu ? "being applied on the processor" : "not being applied";

            line = renderPath == VideoRenderPath.Cpu
                ? "CodeBrix.VideoPlayback.GraphicsCore: composing on the CPU, because " + resolvedReason
                  + " Configured effects are " + effects + "."
                : "CodeBrix.VideoPlayback.GraphicsCore: composing on the CPU, because "
                  + processorCause
                  + ". Set RenderPath to GpuNoFallback if that should be an error instead. Configured effects are "
                  + effects + ".";
        }

        LastRenderPathReport = line;
        RenderPathReportCount++;
        Trace.TraceInformation(line);
    }

    private static void WarnOnceAboutEffectsOnCpu()
    {
        if (Interlocked.Exchange(ref cpuEffectWarningIssued, 1) != 0) return;

        Trace.TraceWarning(
            "CodeBrix.VideoPlayback.GraphicsCore: AllowEffectsOnCpu is set, so the composed colour lookup table is "
            + "being applied to every pixel of every frame on the processor. That costs roughly as much again "
            + "as the colour conversion itself and will lower the frame rate this machine can sustain. Supply "
            + "an SKGraphiteContext to move the effect chain onto the graphics device. This warning is issued once per "
            + "process.");
    }
}
