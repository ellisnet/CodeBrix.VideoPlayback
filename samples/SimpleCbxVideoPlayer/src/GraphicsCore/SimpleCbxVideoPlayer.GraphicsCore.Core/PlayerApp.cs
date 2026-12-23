using System;
using System.IO;
using System.Threading;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.Sdl3;
using SimpleCbxVideoPlayer.GraphicsCore.Hosting;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Diagnostics;
using SimpleCbxVideoPlayer.GraphicsCore.ViewModels;
using SimpleCbxVideoPlayer.GraphicsCore.Views;
using static CodeBrix.Sdl3.SDL3;

namespace SimpleCbxVideoPlayer.GraphicsCore;

/// <summary>The program: opens the window and runs it until it is closed. Every head calls it.</summary>
public static unsafe class PlayerApp
{
    private static readonly AutoResetEvent Awake = new(false);

    private static uint wakeEvent;
    private static int wakePending;
    private static int repaintPending = 1;

    /// <summary>Runs the program.</summary>
    /// <param name="platform">The head's platform.</param>
    /// <returns>The exit code: 0, 1 when the window could not be opened, or 2 when a smoke run failed.</returns>
    public static int Run(HeadPlatform platform)
    {
        if (!SdlVideo.Init(platform)) { return 1; }

        try
        {
            wakeEvent = SDL_RegisterEvents(1);
            using GraphicsWindow window = new GraphicsWindow(platform, "SimpleCbxVideoPlayer - GraphicsCore", 1180, 760);
            return RunWindow(window);
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        finally
        {
            SDL_Quit();
        }
    }

    private static int RunWindow(GraphicsWindow window)
    {
        MainThreadQueue queue = new MainThreadQueue(Wake);
        SynchronizationContext.SetSynchronizationContext(queue);

        SmokeOptions smoke = SmokeOptions.FromCommandLine();
        using PlayerModel model = new PlayerModel(smoke.PlayAudio, queue.Add, Repaint);
        using PlayerView view = new PlayerView(model, Path.Combine(AppContext.BaseDirectory, "Fonts"));

        model.WindowDescription = window.Description;
        model.PickSaveCubePathAsync = name => SaveCubeDialog.ShowAsync(window.Handle, name);
        model.Controller.SetGraphicsContext(window.Graphite);

        int? exitCode = null;

        if (smoke.IsSmokeRun) { queue.Add(() => new SmokeRun(model, smoke).Start(code => exitCode = code)); }

        var isTyping = false;

        while (exitCode == null)
        {
            SDL_Event e;

            //Nothing to do: sleep until there is. While the picture runs the wait is on this program's own signal,
            //  which the decoder's thread sets for every frame, and SDL is asked for its events in between. SDL's
            //  wait can miss a wake-up from another thread when the graphics driver reads the same X11 connection,
            //  and one missed wake-up is a visible hitch.
            if (Volatile.Read(ref repaintPending) == 0 && queue.IsEmpty)
            {
                if (model.Controller.IsPlaying) { Awake.WaitOne(8); }
                else if (SDL_WaitEventTimeout(&e, 100) && !Handle(ref e, window, view)) { break; }
            }

            var running = true;
            while (running && SDL_PollEvent(&e)) { running = Handle(ref e, window, view); }

            if (!running) { break; }

            queue.Drain();

            if (view.IsEditing != isTyping)
            {
                isTyping = view.IsEditing;
                if (isTyping) { SDL_StartTextInput(window.Handle); }
                else { SDL_StopTextInput(window.Handle); }
            }

            if (Interlocked.Exchange(ref repaintPending, 0) == 0) { continue; }

            var scale = window.Scale;

            if (!window.Render((canvas, width, height) => view.Draw(canvas, width, height, scale)))
            {
                //Minimised, or between two sizes: try again shortly rather than at once.
                SDL_Delay(20);
                Volatile.Write(ref repaintPending, 1);
            }
        }

        return exitCode ?? 0;
    }

    private static bool Handle(ref SDL_Event e, GraphicsWindow window, PlayerView view)
    {
        if (e.type == wakeEvent)
        {
            Volatile.Write(ref wakePending, 0);
            return true;
        }

        //The pointer is reported in the window's own units.
        var toLogical = window.PixelDensity / window.Scale;

        switch ((SDL_EventType)e.type)
        {
            case SDL_EventType.SDL_EVENT_QUIT:
            case SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED:
                return false;

            case SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED:
                window.Resize();
                break;

            case SDL_EventType.SDL_EVENT_WINDOW_EXPOSED:
            case SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED:
                break;

            case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
                view.PointerMoved(new SKPoint(e.motion.x * toLogical, e.motion.y * toLogical));
                break;

            case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN when e.button.button == 1:
                view.PointerPressed(new SKPoint(e.button.x * toLogical, e.button.y * toLogical));
                break;

            case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP when e.button.button == 1:
                view.PointerReleased();
                break;

            case SDL_EventType.SDL_EVENT_MOUSE_WHEEL:
                view.Wheel(e.wheel.y);
                break;

            case SDL_EventType.SDL_EVENT_TEXT_INPUT:
                view.TypeText(e.text.GetText());
                break;

            case SDL_EventType.SDL_EVENT_KEY_DOWN:
                switch (e.key.key)
                {
                    case SDL_Keycode.SDLK_BACKSPACE:
                        view.Backspace();
                        break;
                    case SDL_Keycode.SDLK_RETURN:
                    case SDL_Keycode.SDLK_KP_ENTER:
                    case SDL_Keycode.SDLK_TAB:
                        view.CommitEditing();
                        break;
                    case SDL_Keycode.SDLK_ESCAPE:
                        view.Cancel();
                        break;
                    default:
                        return true;
                }

                break;

            default:
                return true;
        }

        Repaint();
        return true;
    }

    //Called from any thread.
    private static void Repaint()
    {
        Volatile.Write(ref repaintPending, 1);
        Wake();
    }

    //Called from any thread. One event in SDL's queue is enough, however many things are waiting.
    private static void Wake()
    {
        Awake.Set();

        if (Interlocked.Exchange(ref wakePending, 1) == 1) { return; }

        SDL_Event e = default;
        e.type = wakeEvent;
        SDL_PushEvent(&e);
    }
}
