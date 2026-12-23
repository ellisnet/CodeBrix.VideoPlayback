using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using SimpleCbxVideoPlayer.GraphicsCore.Video;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Assets;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Diagnostics;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Playback;

namespace SimpleCbxVideoPlayer.GraphicsCore.ViewModels;

/// <summary>The unattended run: plays a file, measures it, writes a snapshot and reports on the console.</summary>
/// <remarks>It takes the same options and prints the same lines as the Skia player's, so the two can be compared.</remarks>
internal sealed class SmokeRun
{
    private readonly PlayerModel model;
    private readonly SmokeOptions options;
    private readonly VideoPlaybackController controller;
    private readonly TaskCompletionSource playbackEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int playbackEndedCount;

    /// <summary>Creates the run.</summary>
    /// <param name="model">The player to drive.</param>
    /// <param name="options">What the command line asked for.</param>
    internal SmokeRun(PlayerModel model, SmokeOptions options)
    {
        this.model = model;
        this.options = options;
        controller = model.Controller;
        model.PlaybackEnded += (_, _) =>
        {
            playbackEndedCount++;
            playbackEnded.TrySetResult();
        };
    }

    /// <summary>Starts it, on the window's thread.</summary>
    /// <param name="finished">
    /// Given the process's exit code: 0 when everything asked for happened, and 2 when something did not.
    /// </param>
    internal async void Start(Action<int> finished) => finished(await RunAsync());

    private async Task<int> RunAsync()
    {
        int exitCode;

        try
        {
            exitCode = await RunStepsAsync() ? 0 : 2;
        }
        catch (Exception exception)
        {
            Log($"FAIL {exception.GetType().Name}: {exception.Message}");
            exitCode = 2;
        }

        Log($"exit {exitCode}");
        return exitCode;
    }

    private async Task<bool> RunStepsAsync()
    {
        Log($"start video='{options.VideoName}' render-path={options.RenderPath} audio={options.PlayAudio} "
            + $"luts=[{string.Join(", ", options.Luts)}]");
        Log($"runtime {GraphicsCoreVideoRuntime.Summary}");
        Log($"corpus {model.CorpusText}");
        Log($"canvas {model.WindowDescription}");

        if (!string.IsNullOrWhiteSpace(options.ParseError)) { return Fail($"command line {options.ParseError}"); }

        if (!GraphicsCoreVideoRuntime.IsInitialized) { return Fail($"registration {GraphicsCoreVideoRuntime.ErrorMessage}"); }

        VideoCorpusItem video = FindVideo(options.VideoName);

        if (video == null) { return Fail($"no video in the corpus matches '{options.VideoName}'"); }

        model.SelectVideo(video);
        model.SelectRenderPath(options.RenderPath);

        if (!TickLuts()) { return false; }

        Log($"file {video.FullPath}");
        model.Play();

        if (!controller.IsOpen) { return Fail($"open {controller.LastError}"); }

        if (controller.LutEntries.Count != options.Luts.Count)
        {
            return Fail($"{options.Luts.Count} lookup table(s) were asked for but the applied chain holds "
                + $"{controller.LutEntries.Count}");
        }

        await (options.PlayUntilEnded
            ? Task.WhenAny(playbackEnded.Task, Task.Delay(controller.Duration + TimeSpan.FromSeconds(20)))
            : Task.Delay(options.PlayDuration));

        Log($"played position={controller.Position:mm\\:ss\\.fff} duration={controller.Duration:mm\\:ss\\.fff} "
            + $"playback-ended-events={playbackEndedCount}");
        Log($"active-render-path={controller.ActiveRenderPath} effects-active={controller.EffectsActive} "
            + $"display={controller.DisplayWidth}x{controller.DisplayHeight} frame={controller.CurrentFrameNumber}");
        Log($"statistics {controller.StatisticsText}");

        if (!string.IsNullOrWhiteSpace(controller.LastError)) { Log($"message {controller.LastError}"); }

        if (!string.IsNullOrWhiteSpace(options.BakePath) && !Bake()) { return false; }

        if (string.IsNullOrWhiteSpace(options.SnapshotPath))
        {
            return string.IsNullOrWhiteSpace(options.ComparePath) || Fail("--compare needs a --snapshot to compare");
        }

        //Pausing and seeking to a fixed position makes the captured picture the SAME picture on every run.
        model.Pause();
        controller.Seek(options.SnapshotPosition);
        await Task.Delay(TimeSpan.FromMilliseconds(1200));

        ComposedFrameSnapshot snapshot = controller.SaveComposedFrame(options.SnapshotPath);

        if (snapshot == null) { return Fail("nothing was composed, so there is no frame to capture"); }

        Log($"snapshot {snapshot}");
        Log($"orientation {(snapshot.IsPortrait ? "portrait" : "landscape")}");

        return string.IsNullOrWhiteSpace(options.ComparePath) || CompareSnapshot();
    }

    private VideoCorpusItem FindVideo(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) { return null; }

        List<VideoCorpusItem> videos = model.Videos;
        return videos.FirstOrDefault(video => string.Equals(video.DisplayName, name, StringComparison.OrdinalIgnoreCase))
               ?? videos.FirstOrDefault(video => string.Equals(video.FullPath, name, StringComparison.Ordinal))
               ?? videos.FirstOrDefault(video => string.Equals(video.FileName, name, StringComparison.OrdinalIgnoreCase))
               ?? videos.FirstOrDefault(video => video.DisplayName.Contains(name, StringComparison.OrdinalIgnoreCase));
    }

    private bool TickLuts()
    {
        foreach (SmokeLutRequest request in options.Luts)
        {
            LutListItem row = FindOrAddLut(request.Name);

            if (row == null)
            {
                return Fail($"no lookup table matches '{request.Name}'. The catalogue holds: "
                    + string.Join(", ", model.Luts.Select(lut => lut.Entry.FileName)));
            }

            row.CommitPercent(request.ApplyAtPercent.ToString("0.#", CultureInfo.CurrentCulture));
            row.IsChecked = true;
            Log($"lut {row.Entry} at {row.Percent:0.#}%");
        }

        return true;
    }

    //A value that names a ".cube" file outside the corpus adds a row, so that a file one run baked can be
    //  handed straight to another.
    private LutListItem FindOrAddLut(string name)
    {
        var index = LutCatalog.MatchIndex(model.Luts.Select(lut => lut.Entry).ToList(), name);

        if (index >= 0) { return model.Luts[index]; }

        LutCatalogEntry external = LutCatalog.CreateExternalEntry(name);

        if (external == null) { return null; }

        model.Luts.Add(new LutListItem(external));
        Log($"lut-external {external.FullPath}");
        return model.Luts[^1];
    }

    private bool Bake()
    {
        BakedLut baked = controller.BakeChain(model.BuildPanelChain(), options.BakePath);

        if (baked == null) { return Fail($"bake {controller.LastError}"); }

        Log($"bake {baked.FilePath} title='{baked.Title}' size={baked.Size} tables={baked.TableCount}");
        return true;
    }

    private bool CompareSnapshot()
    {
        ImageComparisonResult comparison = ImageComparison.Compare(options.SnapshotPath, options.ComparePath);

        if (comparison == null) { return Fail($"compare could not read '{options.SnapshotPath}' or '{options.ComparePath}'"); }

        Log($"compare against={options.ComparePath} {comparison} tolerance={options.CompareTolerance}");

        return (comparison.SizesMatch && comparison.MaxChannelDelta <= options.CompareTolerance)
            || Fail($"compare max-channel-delta={comparison.MaxChannelDelta} is beyond the tolerance of "
                + $"{options.CompareTolerance}");
    }

    private static bool Fail(string message)
    {
        Log("FAIL " + message);
        return false;
    }

    private static void Log(string message)
    {
        Console.WriteLine($"SMOKE {message}");
        Console.Out.Flush();
    }
}
