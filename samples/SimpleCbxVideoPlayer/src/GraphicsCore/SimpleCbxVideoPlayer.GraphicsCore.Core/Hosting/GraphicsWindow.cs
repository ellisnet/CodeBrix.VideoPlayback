using System;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.GraphicsCore.WebGpu.Native;
using CodeBrix.Sdl3;
using static CodeBrix.Sdl3.SDL3;

namespace SimpleCbxVideoPlayer.GraphicsCore.Hosting;

/// <summary>
/// The window and everything needed to draw in it: SDL opens it, Dawn makes the WebGPU device and the window's
/// surface, and Skia's Graphite renderer draws into the surface's texture.
/// </summary>
internal sealed unsafe class GraphicsWindow : IDisposable
{
    private readonly SDL_Window* window;
    private readonly IntPtr metalView;
    private readonly WebGpuDevice gpu;
    private readonly Surface surface;
    private readonly TextureFormat format;
    private readonly SKGraphiteImageCache images = new();
    private readonly SKGraphiteRecorder recorder;
    private int width;
    private int height;

    /// <summary>Opens the window.</summary>
    /// <param name="platform">The head's platform.</param>
    /// <param name="title">The window's title.</param>
    /// <param name="logicalWidth">The window's width, before the display's scale.</param>
    /// <param name="logicalHeight">The window's height, before the display's scale.</param>
    /// <exception cref="InvalidOperationException">The window or the graphics device could not be had.</exception>
    internal GraphicsWindow(HeadPlatform platform, string title, int logicalWidth, int logicalHeight)
    {
        window = SDL_CreateWindow(title, logicalWidth, logicalHeight,
            SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY | SdlVideo.WindowFlags(platform));

        if (window == null) { throw new InvalidOperationException("SDL_CreateWindow failed: " + SDL_GetError()); }

        //Where the window's own units are pixels (X11, Windows), a scaled display needs a larger window.
        var enlarge = Scale / PixelDensity;

        if (enlarge > 1.01f) { SDL_SetWindowSize(window, (int)(logicalWidth * enlarge), (int)(logicalHeight * enlarge)); }

        SDL_SetWindowMinimumSize(window, (int)(820 * enlarge), (int)(480 * enlarge));

        IntPtr metalLayer = IntPtr.Zero;

        if (platform == HeadPlatform.MacOS)
        {
            metalView = SDL_Metal_CreateView(window);
            metalLayer = metalView == IntPtr.Zero ? IntPtr.Zero : SDL_Metal_GetLayer(metalView);

            if (metalLayer == IntPtr.Zero) { throw new InvalidOperationException("SDL_Metal_CreateView failed: " + SDL_GetError()); }
        }

        WebGpuDeviceOptions options = new WebGpuDeviceOptions
        {
            Label = title,
            UncapturedError = (type, message) => Console.Error.WriteLine($"WebGPU {type}: {message}"),
        };

        if (!WebGpuDevice.TryCreate(options, out gpu, out string reason))
        {
            throw new InvalidOperationException("There is no WebGPU device: " + reason);
        }

        surface = CreateSurface(gpu.Instance, metalLayer);
        format = ChooseFormat();
        Resize();

        using SKGraphiteDawnBackendContext backend = new SKGraphiteDawnBackendContext
        {
            WgpuInstance = gpu.Instance.Handle,
            WgpuDevice = gpu.Device.Handle,
            WgpuQueue = gpu.Queue.Handle,
        };

        Graphite = SKGraphiteContext.CreateDawn(backend)
            ?? throw new InvalidOperationException("Skia's Graphite renderer would not start on the WebGPU device.");
        recorder = Graphite.CreateRecorder(-1, images.FindOrCreate, images.Dispose);
    }

    /// <summary>The Graphite context, which the video presenter composes with too.</summary>
    internal SKGraphiteContext Graphite { get; }

    /// <summary>What is drawing, for the status line.</summary>
    internal string Description =>
        $"{SDL_GetCurrentVideoDriver()} window on {gpu.AdapterInfo.Name} ({gpu.ActiveRenderPath})";

    /// <summary>Pixels to one logical unit: the display's scale.</summary>
    internal float Scale
    {
        get
        {
            var scale = SDL_GetWindowDisplayScale(window);
            return scale > 0 ? scale : 1f;
        }
    }

    /// <summary>Pixels to one of the window's own units, which is what the pointer is reported in.</summary>
    internal float PixelDensity
    {
        get
        {
            var density = SDL_GetWindowPixelDensity(window);
            return density > 0 ? density : 1f;
        }
    }

    /// <summary>SDL's window, for the save dialog and text input.</summary>
    internal SDL_Window* Handle => window;

    /// <summary>Fits the surface to the window's size in pixels.</summary>
    internal void Resize()
    {
        int pixelWidth, pixelHeight;
        SDL_GetWindowSizeInPixels(window, &pixelWidth, &pixelHeight);
        width = pixelWidth;
        height = pixelHeight;

        if (width <= 0 || height <= 0) { return; }

        SurfaceConfiguration configuration = new SurfaceConfiguration
        {
            Device = gpu.Device,
            Format = format,
            Usage = TextureUsage.RenderAttachment,
            Width = (uint)width,
            Height = (uint)height,
            AlphaMode = CompositeAlphaMode.Auto,
            PresentMode = PresentMode.Fifo,
        };
        WebGpu.SurfaceConfigure(surface, &configuration);
    }

    /// <summary>Draws one picture of the window and shows it.</summary>
    /// <param name="draw">Draws, given the canvas and the size of the window in pixels.</param>
    /// <returns>False when the window had nothing to draw into just now - minimised, or being resized.</returns>
    internal bool Render(Action<SKCanvas, int, int> draw)
    {
        if (width <= 0 || height <= 0) { return false; }

        SurfaceTexture frame = default;
        WebGpu.SurfaceGetCurrentTexture(surface, &frame);

        if (frame.Status != SurfaceGetCurrentTextureStatus.SuccessOptimal &&
            frame.Status != SurfaceGetCurrentTextureStatus.SuccessSuboptimal)
        {
            if (frame.Texture.Handle != 0) { WebGpu.TextureRelease(frame.Texture); }

            Resize();
            return false;
        }

        using (SKGraphiteBackendTexture target = SKGraphiteBackendTexture.CreateDawn(frame.Texture.Handle))
        using (SKSurface canvas = SKSurface.Create(
                   recorder, target, format == TextureFormat.BGRA8Unorm ? SKColorType.Bgra8888 : SKColorType.Rgba8888))
        {
            draw(canvas.Canvas, width, height);

            using SKGraphiteRecording recording = recorder.Snap();
            Graphite.InsertRecording(recording);
            Graphite.Submit();
        }

        WebGpu.SurfacePresent(surface);
        WebGpu.TextureRelease(frame.Texture);
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        recorder?.Dispose();
        Graphite?.Dispose();
        WebGpu.SurfaceUnconfigure(surface);
        WebGpu.SurfaceRelease(surface);
        gpu?.Dispose();

        if (metalView != IntPtr.Zero) { SDL_Metal_DestroyView(metalView); }

        SDL_DestroyWindow(window);
    }

    private Surface CreateSurface(Instance instance, IntPtr metalLayer)
    {
        SDLNativeWindowHandles handles = SDLNativeWindowHandles.FromWindow(window);
        SurfaceDescriptor descriptor = default;

        switch (handles.System)
        {
            case SDLNativeWindowSystem.X11:
                SurfaceSourceXlibWindow xlib = new SurfaceSourceXlibWindow
                    { Display = (void*)handles.X11Display, Window = handles.X11Window };
                xlib.Chain.SType = SurfaceSourceXlibWindow.StructType;
                descriptor.NextInChain = &xlib.Chain;
                return WebGpu.InstanceCreateSurface(instance, &descriptor);

            case SDLNativeWindowSystem.Wayland:
                SurfaceSourceWaylandSurface wayland = new SurfaceSourceWaylandSurface
                    { Display = (void*)handles.WaylandDisplay, Surface = (void*)handles.WaylandSurface };
                wayland.Chain.SType = SurfaceSourceWaylandSurface.StructType;
                descriptor.NextInChain = &wayland.Chain;
                return WebGpu.InstanceCreateSurface(instance, &descriptor);

            case SDLNativeWindowSystem.Windows:
                SurfaceSourceWindowsHWND win32 = new SurfaceSourceWindowsHWND
                    { Hinstance = (void*)handles.Win32Instance, Hwnd = (void*)handles.Win32Hwnd };
                win32.Chain.SType = SurfaceSourceWindowsHWND.StructType;
                descriptor.NextInChain = &win32.Chain;
                return WebGpu.InstanceCreateSurface(instance, &descriptor);

            case SDLNativeWindowSystem.Cocoa when metalLayer != IntPtr.Zero:
                SurfaceSourceMetalLayer metal = new SurfaceSourceMetalLayer { Layer = (void*)metalLayer };
                metal.Chain.SType = SurfaceSourceMetalLayer.StructType;
                descriptor.NextInChain = &metal.Chain;
                return WebGpu.InstanceCreateSurface(instance, &descriptor);

            default:
                throw new InvalidOperationException($"There is no WebGPU surface for the SDL video driver '{handles.VideoDriver}'.");
        }
    }

    //BGRA8Unorm or RGBA8Unorm, whichever the surface lists first: Graphite refuses the sRGB formats.
    private TextureFormat ChooseFormat()
    {
        SurfaceCapabilities capabilities = default;
        WebGpu.SurfaceGetCapabilities(surface, gpu.Adapter, &capabilities);
        TextureFormat chosen = TextureFormat.BGRA8Unorm;

        for (nuint i = 0; i < capabilities.FormatCount; i++)
        {
            if (capabilities.Formats[i] is TextureFormat.BGRA8Unorm or TextureFormat.RGBA8Unorm)
            {
                chosen = capabilities.Formats[i];
                break;
            }
        }

        WebGpu.SurfaceCapabilitiesFreeMembers(capabilities);
        return chosen;
    }
}
