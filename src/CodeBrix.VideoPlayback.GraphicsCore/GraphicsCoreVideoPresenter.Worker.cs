using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.VideoPlayback.Effects;
using CodeBrix.VideoPlayback.Frames;
using CodeBrix.VideoPlayback.Presentation;
using CodeBrix.VideoPlayback.Rendering;

namespace CodeBrix.VideoPlayback.GraphicsCore;

// Composing on a thread of the presenter's own.
//
// The worker uploads the planes and records the colour shader on the presenter's own recorder, and snaps it. The drawing
// thread only inserts the finished recording and draws the surface. What each thread may touch:
//
//   recorderGate   the recorder and everything made with it: its surfaces, the uploads, the shaders, the lookup atlas.
//                  A recorder may be used by one thread at a time, not by one thread only. The worker holds the gate
//                  while it composes; the drawing thread takes it for the few things it does with the recorder itself,
//                  and taking it is how the drawing thread waits for the worker.
//   slotGate       the hand-over: the one finished picture, and the surfaces that are free. Taken inside recorderGate,
//                  never the other way round.
//   the context    the drawing thread only: making a recorder, inserting, submitting, reading back.
//
// A newer frame replaces a finished picture nobody has taken yet: between asking for a repaint and getting it a window
// takes up to two refreshes, and the picture shown should be the newest one then, not the newest one at the asking.
// After a few that nobody took the worker waits, so a window nobody draws costs nothing. A window that is drawn rarely
// does not get what was finished back then: the drawing thread composes the newest frame itself (see UpdateFromWorker).
public sealed partial class GraphicsCoreVideoPresenter
{
    private const int MostUntaken = 3;

    // Longer than between two paints of any window that follows a video.
    private static readonly TimeSpan RarelyDrawn = TimeSpan.FromMilliseconds(100);

    private readonly object recorderGate = new object();
    private readonly object slotGate = new object();
    private readonly AutoResetEvent wake = new AutoResetEvent(false);
    private readonly List<(SKSurface Surface, int Width, int Height)> freeSurfaces = new List<(SKSurface, int, int)>(4);

    private bool composeOffThread;
    private Thread worker;
    private volatile bool workerStops;
    private volatile bool workerMayCompose;       // written by the drawing thread, under recorderGate
    private Prepared ready;                       // under slotGate
    private int untaken;                          // under slotGate: finished pictures in a row that were replaced
    private long lastUpdate;                      // the drawing thread's
    private VideoFramePresenter keptFrom;         // the drawing thread's: composedFrame came from there and is not on screen
    private IVideoFrameEffect[] effectsNow = Array.Empty<IVideoFrameEffect>();
    private int effectsVersion;
    private int atlasOnDevice;                    // renderer.AtlasUploads in the newest recording that was inserted

    /// <summary>
    /// Whether frames are uploaded and composed on a thread of the presenter's own instead of the drawing thread.
    /// False by default.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It takes the copy of the picture's planes - nearly all of what a frame costs - off the drawing thread, which is
    /// left with inserting one finished recording and drawing one image. <see cref="Invalidated" /> is then raised when
    /// the picture is ready, on that thread. The drawing thread still composes a frame itself when there is no finished
    /// picture to show: the first one, and in a window that is drawn less than about ten times a second.
    /// </para>
    /// <para>
    /// It applies on the graphics path with a recorder of the presenter's own, and only while there is no layer and no
    /// <see cref="Composing" /> handler: those belong to the drawing thread, so with them everything is composed there
    /// as before. Adding and removing them while a video plays is fine. The WebGPU device must allow calls from two
    /// threads, as every device CodeBrix.GraphicsCore makes does.
    /// </para>
    /// <para>
    /// <b>An application's recorder comes first.</b> While the presenter has one
    /// (<see cref="UseGpu(SKGraphiteContext, SKGraphiteRecorder)" />), setting this changes nothing yet. It applies from the
    /// first paint after <see cref="UseGpu(SKGraphiteContext)" />.
    /// </para>
    /// <para>
    /// Set it on the drawing thread, at any time. The change takes effect at the next <see cref="Update" /> or
    /// <see cref="Draw" />, and neither the picture on screen nor a frame that has arrived is lost.
    /// </para>
    /// <para>
    /// A device that refuses a frame is dealt with in <see cref="Update" /> or <see cref="Draw" />, exactly as without
    /// this: <see cref="RenderPath" /> decides between the processor and an exception.
    /// </para>
    /// <para>
    /// <b>Say so before you destroy the device.</b> This is why it is off by default: the presenter cannot know whether its
    /// application does. Destroying a WebGPU device (<c>WebGpu.DeviceDestroy</c>) frees its
    /// upload memory at once, also while this thread writes into it, and that ends the process. No reference to the
    /// device prevents it, and WebGPU tells only whoever made the device. So call
    /// <see cref="UseGpu(SKGraphiteContext)" /> with null first, or dispose the presenter: both wait until this thread is
    /// done with the device. A device that is lost, and one whose last reference the application gives up, are no
    /// danger: the presenter's recorder keeps the memory alive.
    /// </para>
    /// </remarks>
    public bool ComposeOffThread
    {
        get => composeOffThread;
        set
        {
            if (composeOffThread == value) return;
            composeOffThread = value;
            if (!value) LeaveWorkerKeepingItsPicture();
        }
    }

    private bool MayUseWorker() =>
        composeOffThread && !disposed && hostRecorder == null && activeBackend == VideoRenderBackend.Gpu && backendResolved
        && deviceRefusal == null && layers.Count == 0 && Composing == null;

    // Drawing thread. Takes the finished picture, if there is one, and lets the worker go on.
    private bool UpdateFromWorker()
    {
        long now = Stopwatch.GetTimestamp();
        bool drawnRarely = !hasComposition || Stopwatch.GetElapsedTime(lastUpdate, now) > RarelyDrawn;
        lastUpdate = now;

        Prepared prepared = TakeReady(out bool workerWaited);
        if (drawnRarely || workerWaited)
        {
            // No paint may come for a long time, so this one shows the newest frame there is. Taking the gate waits for
            // the one the worker is composing, which costs no more than composing it here.
            lock (recorderGate)
            {
                if (TakeReady(out _) is Prepared finished)
                {
                    Drop(prepared);
                    prepared = finished;
                }

                VideoFramePresenter from = source;
                if (from.TryTakeAhead(out VideoFrame newest, out long clearedBefore))
                {
                    Drop(prepared);
                    prepared = Prepare(newest, from, clearedBefore);
                }
            }
        }

        if (prepared != null && IsOutOfDate(prepared))
        {
            Drop(prepared);
            prepared = null;
        }

        wake.Set();
        if (prepared == null) return false;

        ReportRenderPathOnce(VideoRenderBackend.Gpu);
        prepared.From.NotifyPresented(prepared.Frame);
        if (prepared.Failure != null || prepared.EffectsVersion != Volatile.Read(ref effectsVersion))
        {
            // Refused by the device, or graded with a chain that is out of date: once more, where it can be reported.
            using (VideoFrame frame = prepared.Frame)
            {
                prepared.Discard();
                GiveBack(prepared.Surface, frame.Width, frame.Height);
                ComposeOrFallBack(frame);
            }
        }
        else
        {
            using VideoFrame frame = prepared.Frame.Retain();
            try
            {
                Adopt(prepared);
            }
            catch (VideoPlaybackException refusal)
            {
                if (renderPath == VideoRenderPath.GpuAuto)
                {
                    FallBack(frame, refusal);
                    return true;
                }

                // As on the drawing thread: the failure goes out, and Recompose can still build this frame.
                SettleKeptPicture(frame);
                VideoFrame previous = composedFrame;
                composedFrame = frame.Retain();
                previous?.Dispose();
                throw;
            }
        }

        return true;
    }

    private Prepared TakeReady(out bool workerWaited)
    {
        lock (slotGate)
        {
            Prepared taken = ready;
            ready = null;
            workerWaited = untaken >= MostUntaken;
            untaken = 0;
            return taken;
        }
    }

    // A seek or another file emptied the mailbox after the frame was taken, or the presenter reads another mailbox now.
    private bool IsOutOfDate(Prepared prepared) =>
        prepared.From != null
        && (!ReferenceEquals(prepared.From, source) || prepared.ClearedBefore != prepared.From.ClearCount);

    // Either thread. A finished picture nobody will see. Its recording was never inserted, which Graphite allows.
    private void Drop(Prepared prepared)
    {
        if (prepared == null) return;
        prepared.Discard();
        GiveBack(prepared.Surface, prepared.Frame.Width, prepared.Frame.Height);
        prepared.Frame.Dispose();
        prepared.From?.NotifySuperseded();
    }

    private bool TryEnterWorker()
    {
        try
        {
            EnterWorker();
            return true;
        }
        catch (VideoPlaybackException)
        {
            return false;
        }
    }

    private void EnterWorker()
    {
        if (workerMayCompose) return;

        lock (recorderGate)
        {
            EnsureRecorder(mayGoWithout: false);
            workerMayCompose = true;
        }

        if (worker == null)
        {
            worker = new Thread(Work) { IsBackground = true, Name = "CodeBrix video composition" };
            worker.Start();
        }

        wake.Set();
    }

    // Drawing thread. After this the recorder is the drawing thread's alone. Hands back what the worker had finished but
    // nobody had taken, without its picture, or null.
    private Prepared LeaveWorker()
    {
        if (!workerMayCompose) return null;

        lock (recorderGate)
        {
            workerMayCompose = false;
            Prepared left = TakeReady(out _);
            if (left != null)
            {
                left.Discard();
                left.Surface?.Dispose();
                left.Surface = null;
            }

            ForgetLostAtlas();
            lock (slotGate)
            {
                foreach ((SKSurface free, _, _) in freeSurfaces) free.Dispose();
                freeSurfaces.Clear();
            }

            return left;
        }
    }

    // Drawing thread. The same, when the presenter goes on: what the worker had finished is newer than what is on screen,
    // so it is what the picture is built from again. The view is asked for a repaint, also for a frame that arrived while
    // the worker was still in charge of asking. True when there was such a picture: composedFrame is its frame now.
    private bool LeaveWorkerKeepingItsPicture()
    {
        if (!workerMayCompose) return false;

        Prepared left = LeaveWorker();
        if (left != null && IsOutOfDate(left))
        {
            Drop(left);
            left = null;
        }

        if (left != null)
        {
            VideoFrame previous = composedFrame;
            composedFrame = left.Frame;
            previous?.Dispose();
            contextChanged = true;
            keptFrom?.NotifySuperseded();
            keptFrom = left.From;
        }

        if (left != null || source.HasFrame) Invalidated?.Invoke(this, EventArgs.Empty);
        return left != null;
    }

    // Under recorderGate. The upload of the lookup atlas is part of the recording it was made for. When that one was
    // dropped, or is not inserted yet and still may be dropped, the next recording has to bring its own.
    private void ForgetLostAtlas()
    {
        if (renderer.AtlasUploads != Volatile.Read(ref atlasOnDevice)) renderer.ReleaseUploads();
    }

    // Drawing thread. A picture was built from a frame: the one that was kept, or one that takes its place.
    private void SettleKeptPicture(VideoFrame shown)
    {
        if (keptFrom == null) return;
        if (ReferenceEquals(shown, composedFrame)) keptFrom.NotifyPresented(shown);
        else keptFrom.NotifySuperseded();
        keptFrom = null;
    }

    private void StopWorker()
    {
        if (LeaveWorker() is Prepared left) Drop(left);
        SettleKeptPicture(null);
        workerStops = true;
        wake.Set();
        worker?.Join();
        worker = null;

        // "wake" is left to the garbage collector: the decode thread may be about to set it, for a frame it posted just
        // before this presenter let go of the mailbox.
    }

    private void Work()
    {
        while (true)
        {
            wake.WaitOne();
            if (workerStops) return;

            Prepared replaced;
            lock (recorderGate)
            {
                bool waits;
                lock (slotGate) waits = ready != null && untaken >= MostUntaken;
                VideoFramePresenter from = source;
                if (waits || !workerMayCompose || !from.TryTakeAhead(out VideoFrame frame, out long clearedBefore)) continue;

                Prepared prepared = Prepare(frame, from, clearedBefore);
                lock (slotGate)
                {
                    replaced = ready;
                    ready = prepared;
                    if (replaced != null) untaken++;
                }

                // Inside the gate: its surface goes back to those of this recorder.
                Drop(replaced);
            }

            Invalidated?.Invoke(this, EventArgs.Empty);
        }
    }

    // Drawing thread: the same work, now. For a picture that is on screen already: a new grade, a new device.
    private void ComposeHere(VideoFrame frame)
    {
        EnterWorker();

        Prepared prepared;
        lock (recorderGate) prepared = Prepare(frame.Retain(), null, 0);
        if (prepared.Failure != null)
        {
            Drop(prepared);
            ExceptionDispatchInfo.Throw(prepared.Failure);
        }

        Adopt(prepared);
    }

    // Under recorderGate, on either thread. Owns the frame it is given and passes it on. Never throws.
    private Prepared Prepare(VideoFrame frame, VideoFramePresenter from, long clearedBefore)
    {
        Prepared prepared = new Prepared
        {
            Frame = frame,
            From = from,
            ClearedBefore = clearedBefore,
            EffectsVersion = Volatile.Read(ref effectsVersion),
        };
        GpuUploadFence fence = new GpuUploadFence();
        frame.Buffer.Tag = fence;
        try
        {
            prepared.EffectsActive = effectsNow.Length > 0;
            if (prepared.EffectsActive && (effectsChainDirty || composer == null || composer.Size != effectLutSize)) ComposeEffectChain();

            prepared.Surface = TakeSurface(frame.Width, frame.Height);
            bool useLookup = prepared.EffectsActive && lookupAtlasImage != null;
            ForgetLostAtlas();
            renderer.Render(
                frame,
                prepared.Surface,
                recorder,
                useLookup ? lookupAtlasImage : null,
                useLookup ? composer.Size : 0,
                effectInterpolation);

            prepared.Recording = recorder.Snap()
                ?? throw new VideoPlaybackException("The graphics device would not take the composed frame.");
            prepared.AtlasUploads = renderer.AtlasUploads;
        }
        catch (Exception failure)
        {
            prepared.Failure = failure;
        }
        finally
        {
            // The planes were copied while the textures were made, so the decoder may have its memory back.
            fence.Signal();
        }

        return prepared;
    }

    private SKSurface TakeSurface(int width, int height)
    {
        lock (slotGate)
        {
            for (int i = freeSurfaces.Count - 1; i >= 0; i--)
            {
                (SKSurface free, int freeWidth, int freeHeight) = freeSurfaces[i];
                freeSurfaces.RemoveAt(i);
                if (freeWidth == width && freeHeight == height) return free;
                free.Dispose();
            }
        }

        SKSurface made = CreateDeviceSurface(width, height);
        Interlocked.Increment(ref surfaceAllocations);
        return made;
    }

    private void GiveBack(SKSurface unused, int width, int height)
    {
        if (unused == null) return;
        lock (slotGate) freeSurfaces.Add((unused, width, height));
    }

    // Drawing thread. The finished picture becomes the one on screen. When the context refuses it, nothing has changed.
    private void Adopt(Prepared prepared)
    {
        try
        {
            Insert(prepared.Recording);
        }
        catch (VideoPlaybackException)
        {
            GiveBack(prepared.Surface, prepared.Frame.Width, prepared.Frame.Height);
            prepared.Frame.Dispose();
            throw;
        }
        finally
        {
            prepared.Discard();
        }

        Volatile.Write(ref atlasOnDevice, prepared.AtlasUploads);
        cachedImage?.Dispose();
        cachedImage = null;
        if (surfaceBackend == VideoRenderBackend.Gpu && surface != null)
        {
            GiveBack(surface, surfaceWidth, surfaceHeight);
            GiveBack(restingSurface, surfaceWidth, surfaceHeight);
            surface = null;
            restingSurface = null;
        }
        else
        {
            ReleaseSurface();
        }

        VideoFrame frame = prepared.Frame;
        SettleKeptPicture(frame);
        surface = prepared.Surface;
        surfaceBackend = VideoRenderBackend.Gpu;
        surfaceWidth = frame.Width;
        surfaceHeight = frame.Height;
        displayWidth = frame.DisplayWidth > 0 ? frame.DisplayWidth : frame.Width;
        displayHeight = frame.DisplayHeight > 0 ? frame.DisplayHeight : frame.Height;
        lastTimestamp = frame.Timestamp;
        lastFrameNumber = frame.FrameNumber;
        effectsActive = prepared.EffectsActive;
        hasComposition = true;
        contextChanged = false;
        framesComposed++;

        VideoFrame previous = composedFrame;
        composedFrame = frame;
        previous?.Dispose();
    }

    private sealed class Prepared
    {
        internal VideoFrame Frame;
        internal VideoFramePresenter From;        // null for a picture that is built again
        internal long ClearedBefore;
        internal SKSurface Surface;
        internal SKGraphiteRecording Recording;
        internal bool EffectsActive;
        internal int EffectsVersion;
        internal int AtlasUploads;
        internal Exception Failure;

        internal void Discard()
        {
            Recording?.Dispose();
            Recording = null;
        }
    }
}
