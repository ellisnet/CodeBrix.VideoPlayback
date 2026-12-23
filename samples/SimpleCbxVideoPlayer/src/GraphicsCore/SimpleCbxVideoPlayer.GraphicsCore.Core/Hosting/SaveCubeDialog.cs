using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using CodeBrix.Sdl3;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Playback;
using static CodeBrix.Sdl3.SDL3;

namespace SimpleCbxVideoPlayer.GraphicsCore.Hosting;

/// <summary>Asks where to write a baked lookup table, with the desktop's own save dialog.</summary>
internal static unsafe class SaveCubeDialog
{
    /// <summary>Shows the dialog. Call it on the window's thread.</summary>
    /// <param name="window">The window the dialog belongs to.</param>
    /// <param name="suggestedFileName">The file name to offer.</param>
    /// <returns>The full path that was chosen, or null when the person cancelled.</returns>
    /// <exception cref="InvalidOperationException">The desktop could not show a dialog.</exception>
    internal static Task<string> ShowAsync(SDL_Window* window, string suggestedFileName)
    {
        Request request = new Request();
        SDL_ShowSaveFileDialog(&OnChosen, GCHandle.ToIntPtr(GCHandle.Alloc(request)), window, request.Filter, 1, suggestedFileName);
        return request.Chosen.Task;
    }

    //SDL may call this from a thread of its own.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnChosen(IntPtr userdata, byte** files, int filter)
    {
        GCHandle handle = GCHandle.FromIntPtr(userdata);
        Request request = (Request)handle.Target;
        handle.Free();
        request.Free();

        if (files == null)
        {
            request.Chosen.TrySetException(new InvalidOperationException("The save dialog could not be shown: " + SDL_GetError()));
            return;
        }

        var path = files[0] == null ? null : Marshal.PtrToStringUTF8((IntPtr)files[0]);

        if (!string.IsNullOrEmpty(path) && !Path.HasExtension(path)) { path += BakeLocations.LutFileExtension; }

        request.Chosen.TrySetResult(path);
    }

    //SDL reads the filter until the dialog is answered, so it lives in memory that does not move.
    private sealed class Request
    {
        private readonly IntPtr name = Marshal.StringToCoTaskMemUTF8("Cube lookup table");
        private readonly IntPtr pattern = Marshal.StringToCoTaskMemUTF8(BakeLocations.LutFileExtension.TrimStart('.'));

        internal Request()
        {
            Filter = (SDL_DialogFileFilter*)Marshal.AllocCoTaskMem(sizeof(SDL_DialogFileFilter));
            Filter->name = (byte*)name;
            Filter->pattern = (byte*)pattern;
        }

        internal SDL_DialogFileFilter* Filter { get; }

        internal TaskCompletionSource<string> Chosen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Free()
        {
            Marshal.FreeCoTaskMem((IntPtr)Filter);
            Marshal.FreeCoTaskMem(name);
            Marshal.FreeCoTaskMem(pattern);
        }
    }
}
