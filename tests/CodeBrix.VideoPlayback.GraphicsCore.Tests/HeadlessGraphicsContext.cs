using System;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Threading;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.GraphicsCore.WebGpu.Native;
using SilverAssertions;

namespace CodeBrix.VideoPlayback.GraphicsCore.Tests;

/// <summary>
/// Makes one WebGPU device and one Graphite context with no window behind them, so that the graphics render
/// path is tested rather than merely compiled.
/// </summary>
/// <remarks>
/// A Graphite context belongs to one thread and a test runner does not promise which thread a test runs on, so
/// every piece of work is marshalled onto this class's own thread through <see cref="Run" />. When no device can
/// be had, <see cref="IsAvailable" /> is false and the tests that need one skip themselves;
/// <see cref="UnavailableReason" /> says why.
/// </remarks>
public static class HeadlessGraphicsContext
{
    private static readonly BlockingCollection<Action> Work = new BlockingCollection<Action>();
    private static readonly Lazy<bool> Started = new Lazy<bool>(Start);

    private static SKGraphiteContext context;
    private static string unavailableReason;

    /// <summary>True when a graphics context could be created on this machine.</summary>
    public static bool IsAvailable => Started.Value;

    /// <summary>Why no graphics context could be created, or null when one could.</summary>
    public static string UnavailableReason => Started.Value ? null : unavailableReason;

    /// <summary>Runs work on the graphics thread and waits for it, passing on whatever it throws.</summary>
    /// <param name="action">The work, which is given the context.</param>
    public static void Run(Action<SKGraphiteContext> action)
    {
        if (!IsAvailable) throw new InvalidOperationException(unavailableReason);

        using ManualResetEventSlim done = new ManualResetEventSlim();
        ExceptionDispatchInfo failure = null;
        Work.Add(() =>
        {
            try
            {
                action(context);
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                done.Set();
            }
        });

        done.Wait();
        failure?.Throw();
    }

    /// <summary>Submits what the context holds, waits for it, and reads a device surface back.</summary>
    /// <param name="graphics">The context the surface belongs to.</param>
    /// <param name="surface">The surface to read.</param>
    /// <param name="width">The surface's width in pixels.</param>
    /// <param name="height">The surface's height in pixels.</param>
    /// <returns>The pixels, as tightly packed premultiplied BGRA.</returns>
    public static byte[] ReadPixels(SKGraphiteContext graphics, SKSurface surface, int width, int height)
    {
        byte[] pixels = null;
        SKImageInfo info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);

        graphics.RequestReadPixels(surface, info, new SKRectI(0, 0, width, height), result =>
        {
            if (result == null) return;

            pixels = new byte[width * height * 4];
            for (int row = 0; row < height; row++)
            {
                result.GetPlaneData(0)
                    .Slice(row * result.GetPlaneRowBytes(0), width * 4)
                    .CopyTo(pixels.AsSpan(row * width * 4));
            }
        });
        graphics.Submit(new SKGraphiteSubmitInfo { Sync = true });
        graphics.CheckAsyncWorkCompletion();

        (pixels != null).Should().BeTrue("the rendered surface has to be readable back to the host");
        return pixels;
    }

    private static bool Start()
    {
        using ManualResetEventSlim ready = new ManualResetEventSlim();
        Thread thread = new Thread(() => RunThread(ready)) { IsBackground = true, Name = "Headless WebGPU" };
        thread.Start();
        ready.Wait();
        return context != null;
    }

    private static void RunThread(ManualResetEventSlim ready)
    {
        try
        {
            WebGpuDeviceOptions options = new WebGpuDeviceOptions { Label = "CodeBrix.VideoPlayback.GraphicsCore.Tests" };
            if (WebGpuDevice.TryCreate(options, out WebGpuDevice gpu, out string reason))
            {
                using SKGraphiteDawnBackendContext backend = new SKGraphiteDawnBackendContext
                {
                    WgpuInstance = (IntPtr)gpu.Instance.Handle,
                    WgpuDevice = (IntPtr)gpu.Device.Handle,
                    WgpuQueue = (IntPtr)gpu.Queue.Handle,
                };
                context = SKGraphiteContext.CreateDawn(backend);
                if (context == null) unavailableReason = "Graphite would not start on the WebGPU device.";
            }
            else
            {
                unavailableReason = reason;
            }
        }
        catch (Exception exception)
        {
            unavailableReason = exception.Message;
        }

        ready.Set();
        if (context == null) return;

        // Device and context live as long as the test process, on this thread.
        foreach (Action action in Work.GetConsumingEnumerable()) action();
    }
}
