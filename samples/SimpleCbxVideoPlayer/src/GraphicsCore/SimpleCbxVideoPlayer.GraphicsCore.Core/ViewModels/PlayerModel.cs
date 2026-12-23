using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CodeBrix.GraphicsCore.Skia;
using SimpleCbxVideoPlayer.GraphicsCore.Video;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Assets;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Diagnostics;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Effects;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Playback;

namespace SimpleCbxVideoPlayer.GraphicsCore.ViewModels;

/// <summary>
/// What the window shows and what its controls do: the video list, the render path, the transport and the
/// lookup-table panel. Everything here belongs to the window's thread.
/// </summary>
internal sealed class PlayerModel : IDisposable
{
    private readonly Action<Action> runOnMainThread;
    private readonly Action repaint;

    /// <summary>Creates the model, reads the corpus and registers the decoders.</summary>
    /// <param name="playAudio">Whether to play soundtracks.</param>
    /// <param name="runOnMainThread">Runs work on the window's thread. Called from any thread.</param>
    /// <param name="repaint">Asks for the window to be drawn again. Called from any thread.</param>
    internal PlayerModel(bool playAudio, Action<Action> runOnMainThread, Action repaint)
    {
        this.runOnMainThread = runOnMainThread;
        this.repaint = repaint;

        //One call registers the AV1 decoder, the Opus audio decoder and the ".cube" reader.
        GraphicsCoreVideoRuntime.Initialize();

        Controller = new VideoPlaybackController(playAudio);
        Controller.Invalidated += (_, _) => repaint();
        Controller.MediaOpened += (_, _) => OnMainThread(OnMediaOpened);
        Controller.PlaybackEnded += (_, _) => OnMainThread(() => PlaybackEnded?.Invoke(this, EventArgs.Empty));
        Controller.PositionChanged += (_, args) => OnMainThread(() => OnPositionChanged(args));
        Controller.Failed += (_, args) => OnMainThread(() => MessageText = args.Message);
        Controller.RenderPathChanged += (_, _) => repaint();

        LoadCorpus();

        if (!GraphicsCoreVideoRuntime.IsInitialized) { MessageText = GraphicsCoreVideoRuntime.ErrorMessage; }
    }

    /// <summary>Playback reached the end of the file.</summary>
    internal event EventHandler PlaybackEnded;

    /// <summary>The three render paths, in the order they are offered.</summary>
    internal static IReadOnlyList<(VideoRenderPathOption Option, string Label)> RenderPaths { get; } =
    [
        (VideoRenderPathOption.GpuAuto, "GPU (auto)"),
        (VideoRenderPathOption.GpuNoFallback, "GPU only (no fallback)"),
        (VideoRenderPathOption.Cpu, "CPU"),
    ];

    /// <summary>The player.</summary>
    internal VideoPlaybackController Controller { get; }

    /// <summary>What the window is drawn with, for the status line.</summary>
    internal string WindowDescription { get; set; } = string.Empty;

    /// <summary>Every playable file the corpus scan found.</summary>
    internal List<VideoCorpusItem> Videos { get; } = [];

    /// <summary>Every ".cube" table the corpus scan found.</summary>
    internal List<LutListItem> Luts { get; } = [];

    /// <summary>The file the drop-down shows, or null when the corpus is empty.</summary>
    internal VideoCorpusItem SelectedVideo { get; private set; }

    /// <summary>The render path the drop-down shows.</summary>
    internal VideoRenderPathOption SelectedRenderPath => Controller.RenderPath;

    /// <summary>Where playback has reached, in seconds.</summary>
    internal double PositionSeconds { get; private set; }

    /// <summary>How long the open file is, in seconds.</summary>
    internal double DurationSeconds { get; private set; } = 1;

    /// <summary>The clock beside the scrub bar.</summary>
    internal string TimeText =>
        $"{TimeSpan.FromSeconds(PositionSeconds):mm\\:ss} / {TimeSpan.FromSeconds(DurationSeconds):mm\\:ss}";

    /// <summary>What the render path is doing, in one line.</summary>
    internal string RenderPathText =>
        $"Render path: {(Controller.ActiveRenderPath == VideoRenderBackendOption.Gpu ? "GPU" : "CPU")} · effects "
        + $"{(Controller.EffectsActive ? "applied" : "off")} · {WindowDescription}";

    /// <summary>The frame rate, the dropped frames and the drawing time of the last second.</summary>
    internal string StatisticsText { get; private set; } = string.Empty;

    /// <summary>Where the sample corpus was found.</summary>
    internal string CorpusText { get; private set; } = string.Empty;

    /// <summary>The most recent message from the video libraries, word for word.</summary>
    internal string MessageText { get; set; } = string.Empty;

    /// <summary>What the last bake wrote, and where.</summary>
    internal string BakeStatusText { get; private set; } = string.Empty;

    /// <summary>Whether the lookup-table panel accepts input.</summary>
    internal bool IsLutPanelEnabled =>
        LutPanelPolicy.IsEditable(Controller.ActiveRenderPath, Controller.TransportState);

    /// <summary>Why the lookup-table panel does not accept input, or an empty string when it does.</summary>
    internal string LutPanelNote => LutPanelPolicy.GetNote(Controller.ActiveRenderPath, Controller.TransportState);

    /// <summary>Whether what is ticked can be baked now. Counts what is TICKED, not what is applied.</summary>
    internal bool CanBake => LutPanelPolicy.CanBake(
        Luts.Count(lut => lut.IsChecked), Controller.ActiveRenderPath, Controller.TransportState);

    /// <summary>Set by the window: asks where to write a baked file; null when the person cancels.</summary>
    internal Func<string, Task<string>> PickSaveCubePathAsync { get; set; }

    /// <summary>What the panel holds, and whether it is waiting for Play.</summary>
    internal string LutSummaryText
    {
        get
        {
            var selected = Luts.Count(lut => lut.IsChecked);
            var applied = Controller.LutEntries.Count;
            var pending = !string.Equals(
                LutChain.ComputeSignature(BuildPanelChain()),
                LutChain.ComputeSignature(Controller.LutEntries),
                StringComparison.Ordinal);

            if (pending)
            {
                return selected == 0
                    ? $"Nothing ticked · press Play to drop the {applied} applied table(s)"
                    : $"{selected} ticked · press Play to apply (in list order)";
            }

            return applied == 0
                ? "No lookup tables applied"
                : $"{applied} lookup table{(applied == 1 ? string.Empty : "s")} applied, in list order";
        }
    }

    /// <summary>Chooses a file. It opens when Play is pressed.</summary>
    /// <param name="video">The file.</param>
    internal void SelectVideo(VideoCorpusItem video)
    {
        if (video == null || ReferenceEquals(video, SelectedVideo)) { return; }

        SelectedVideo = video;
        Controller.Stop();
        Controller.Close();
        PositionSeconds = 0;
        DurationSeconds = 1;
        repaint();
    }

    /// <summary>Chooses a render path, which takes effect at once.</summary>
    /// <param name="option">The render path.</param>
    internal void SelectRenderPath(VideoRenderPathOption option)
    {
        Controller.RenderPath = option;
        repaint();
    }

    /// <summary>Opens the selected file, if it is not open already, applies the panel's chain and plays.</summary>
    internal void Play()
    {
        if (SelectedVideo == null) { return; }

        if (!string.Equals(Controller.CurrentFilePath, SelectedVideo.FullPath, StringComparison.Ordinal)
            && !Controller.Open(SelectedVideo.FullPath))
        {
            return;
        }

        ApplyPanelChain();
        MessageText = string.Empty;
        Controller.Play();
        repaint();
    }

    /// <summary>Pauses playback, leaving the last frame on screen.</summary>
    internal void Pause()
    {
        Controller.Pause();
        repaint();
    }

    /// <summary>Stops playback and returns to the beginning.</summary>
    internal void Stop()
    {
        Controller.Stop();
        PositionSeconds = 0;
        repaint();
    }

    /// <summary>Moves playback, because a person moved the scrub bar.</summary>
    /// <param name="seconds">Where to.</param>
    internal void Seek(double seconds)
    {
        PositionSeconds = Math.Clamp(seconds, 0, DurationSeconds);

        if (Controller.IsOpen) { Controller.Seek(TimeSpan.FromSeconds(PositionSeconds)); }

        repaint();
    }

    /// <summary>Hands the panel's ticked tables to the player.</summary>
    internal void ApplyPanelChain()
    {
        Controller.ApplyLutChain(BuildPanelChain());
        repaint();
    }

    /// <summary>The panel's ticked tables, in list order.</summary>
    /// <returns>The chain.</returns>
    internal List<LutChainEntry> BuildPanelChain() =>
        Luts.Where(lut => lut.IsChecked).Select(lut => new LutChainEntry(lut.Entry.FullPath, lut.Percent)).ToList();

    /// <summary>Asks for a file name and writes the panel's ticked tables there as one ".cube" file.</summary>
    /// <returns>A task that finishes when the file is written or the person has cancelled.</returns>
    internal async Task BakeAsync()
    {
        if (!CanBake || PickSaveCubePathAsync == null) { return; }

        try
        {
            var path = await PickSaveCubePathAsync(BakeLocations.CreateFileName(DateTime.Now));

            //Cancelled: nothing is written and nothing is said.
            if (string.IsNullOrWhiteSpace(path)) { return; }

            BakedLut baked = Controller.BakeChain(BuildPanelChain(), path);

            if (baked != null)
            {
                BakeStatusText = $"Baked {baked.TableCount} table(s) into a {baked.Size}-node table: {baked.FilePath}";
            }
        }
        catch (InvalidOperationException exception)
        {
            MessageText = exception.Message;
        }

        repaint();
    }

    /// <summary>Draws the newest frame.</summary>
    /// <param name="canvas">The window's canvas.</param>
    /// <param name="bounds">Where the picture goes, in the canvas's own units.</param>
    internal void DrawVideo(SKCanvas canvas, SKRect bounds) => Controller.Draw(canvas, bounds);

    /// <inheritdoc />
    public void Dispose() => Controller.Dispose();

    private void OnMainThread(Action action) => runOnMainThread(() =>
    {
        action();
        repaint();
    });

    private void OnMediaOpened() => DurationSeconds = Math.Max(Controller.Duration.TotalSeconds, 0.001);

    private void OnPositionChanged(VideoPositionEventArgs args)
    {
        if (args.Duration > TimeSpan.Zero) { DurationSeconds = args.Duration.TotalSeconds; }

        PositionSeconds = args.Position.TotalSeconds;
        StatisticsText = Controller.StatisticsText;
    }

    private void LoadCorpus()
    {
        var repositoryRoot = RepositoryAssets.FindRepositoryRoot();

        if (repositoryRoot == null)
        {
            CorpusText = "The sample corpus was not found. This sample plays the files under "
                + $"{RepositoryAssets.AuthoringRelativePath} in the CodeBrix.VideoPlayback repository, so it "
                + "has to run from inside a clone of it.";
            return;
        }

        Videos.AddRange(VideoCorpus.Scan(RepositoryAssets.GetAuthoringFolder(repositoryRoot)));
        Luts.AddRange(LutCatalog.Scan(RepositoryAssets.GetLutsFolder(repositoryRoot)).Select(entry => new LutListItem(entry)));
        CorpusText = $"{Videos.Count} videos and {Luts.Count} lookup tables from {repositoryRoot}";
        SelectedVideo = Videos.FirstOrDefault();
    }
}
