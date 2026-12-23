using CodeBrix.GraphicsCore.Skia;
using CodeBrix.GraphicsCore.WebGpu.Native;
using SimpleCbxVideoPlayer.GraphicsCore.ViewModels;
using SimpleCbxVideoPlayer.GraphicsCore.Views;
using System;
using System.Collections.Concurrent;
using System.IO;
using Xunit;

namespace SimpleCbxVideoPlayer.GraphicsCore.Core.Tests;

/// <summary>
/// The player's window without a window: the real view and the real model on an off-screen graphics surface.
/// One test uses it, on one thread, from start to finish.
/// </summary>
internal sealed class WindowHarness : IDisposable
{
    internal const int Width = 1180;
    internal const int Height = 760;

    private readonly ConcurrentQueue<Action> work = new();
    private readonly WebGpuDevice gpu;
    private readonly SKGraphiteContext graphite;
    private readonly SKGraphiteImageCache images = new();
    private readonly SKGraphiteRecorder recorder;
    private readonly SKSurface surface;

    internal WindowHarness()
    {
        Assert.SkipUnless(WebGpuDevice.TryCreate(new WebGpuDeviceOptions(), out gpu, out string reason), "No WebGPU device: " + reason);

        using SKGraphiteDawnBackendContext backend = new SKGraphiteDawnBackendContext
            { WgpuInstance = gpu.Instance.Handle, WgpuDevice = gpu.Device.Handle, WgpuQueue = gpu.Queue.Handle };
        graphite = SKGraphiteContext.CreateDawn(backend);
        recorder = graphite.CreateRecorder(-1, images.FindOrCreate, images.Dispose);
        surface = SKSurface.Create(recorder, new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));

        Model = new PlayerModel(false, work.Enqueue, () => { });
        Model.Controller.SetGraphicsContext(graphite);
        View = new PlayerView(Model, Path.Combine(AppContext.BaseDirectory, "Fonts"));
        Draw();
    }

    internal PlayerModel Model { get; }

    internal PlayerView View { get; }

    /// <summary>Does the waiting work and draws the window.</summary>
    internal void Draw()
    {
        while (work.TryDequeue(out Action action)) { action(); }

        View.Draw(surface.Canvas, Width, Height, 1f);
        using SKGraphiteRecording recording = recorder.Snap();
        graphite.InsertRecording(recording);
        graphite.Submit(new SKGraphiteSubmitInfo { Sync = true });
    }

    /// <summary>Presses a control and draws again. False when it is not there or is switched off.</summary>
    internal bool Press(string name)
    {
        if (View.Find(name) is not { } at) { return false; }

        View.PointerPressed(at);
        View.PointerReleased();
        Draw();
        return true;
    }

    public void Dispose()
    {
        View.Dispose();
        Model.Dispose();
        surface.Dispose();
        recorder.Dispose();
        graphite.Dispose();
        gpu.Dispose();
    }

    /// <summary>Reads the window's pixels.</summary>
    internal SKImage Read()
    {
        SKImage picture = null;
        SKImageInfo info = new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        graphite.RequestReadPixels(surface, info, new SKRectI(0, 0, Width, Height),
            result => picture = SKImage.FromPixelCopy(info, result.GetPlaneData(0), result.GetPlaneRowBytes(0)));
        graphite.Submit(new SKGraphiteSubmitInfo { Sync = true });
        graphite.CheckAsyncWorkCompletion();
        return picture;
    }
}
