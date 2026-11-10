using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CodeBrix.VideoEncoding.Av1;
using CodeBrix.VideoPlayback.Authoring.Captions;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoPlayback.Authoring.Live;
using CodeBrix.VideoPlayback.Captions;
using CodeBrix.VideoProcessing.Core.Media;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// A live recording on disk: the small text file that describes it (the request it was started with, and whether
/// its master's alpha plane comes from the frames) and the intermediate files beside it. The live writer keeps it
/// up to date; <see cref="LiveAuthoringWriter.Recover" /> reads it back.
/// </summary>
/// <remarks>
/// The recording file is plain UTF-8 text, one <c>key=value</c> per line (backslash, tab and line breaks escaped),
/// written whole to a temporary name and moved into place, so a crash never leaves half of one. The intermediates
/// are named after the output, with <c>.live.</c> in the name so they never meet a file-fed run's.
/// </remarks>
internal sealed class LiveRecording
{
    /// <summary>The recording file's first line.</summary>
    internal const string FirstLine = "CodeBrix live recording 1";

    /// <summary>The recording file's extension.</summary>
    internal const string Extension = ".live-recording";

    /// <summary>The alpha state before the first frame decides it.</summary>
    internal const string AlphaPending = "pending";

    /// <summary>No alpha plane.</summary>
    internal const string AlphaNone = "none";

    /// <summary>An alpha plane made from the frames' own alpha planes, encoded as they arrive.</summary>
    internal const string AlphaFromFrames = "frames";

    /// <summary>A fully opaque alpha plane, made when the recording finishes.</summary>
    internal const string AlphaOpaque = "opaque";

    private LiveRecording(string path, LiveAuthoringRequest request, string alphaState)
    {
        Path = path;
        Request = request;
        AlphaState = alphaState;
        Folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        BaseName = System.IO.Path.GetFileName(path);
        BaseName = BaseName.Substring(0, BaseName.Length - Extension.Length);
    }

    /// <summary>The recording file.</summary>
    internal string Path { get; }

    /// <summary>The folder it and the intermediates are in.</summary>
    internal string Folder { get; }

    /// <summary>The name every file of the recording starts with: the output's, without its extension.</summary>
    internal string BaseName { get; }

    /// <summary>The request the recording was started with.</summary>
    internal LiveAuthoringRequest Request { get; }

    /// <summary>Where a master's alpha plane comes from: one of the <c>Alpha...</c> constants.</summary>
    internal string AlphaState { get; set; }

    /// <summary>The picture's IVF.</summary>
    internal string VideoPath => File("video.ivf");

    /// <summary>The alpha plane's IVF.</summary>
    internal string AlphaPath => File("alpha.ivf");

    /// <summary>The Vorbis sound's Ogg file.</summary>
    internal string OggPath => File("audio.ogg");

    /// <summary>The Opus or FLAC sound's packet journal.</summary>
    internal string JournalPath => File("audio.packets");

    /// <summary>Every intermediate file the recording can have.</summary>
    internal IEnumerable<string> Intermediates => new[] { VideoPath, AlphaPath, OggPath, JournalPath };

    /// <summary>The folder a request's recording goes in: its temporary folder, else the output's own folder.</summary>
    /// <param name="outputPath">The output.</param>
    /// <param name="temporaryFolder">The temporary folder, or null.</param>
    /// <returns>The folder, fully qualified.</returns>
    internal static string FolderFor(string outputPath, string temporaryFolder) =>
        !string.IsNullOrWhiteSpace(temporaryFolder)
            ? System.IO.Path.GetFullPath(temporaryFolder)
            : System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(outputPath));

    /// <summary>The recording file of a request.</summary>
    /// <param name="outputPath">The output.</param>
    /// <param name="temporaryFolder">The temporary folder, or null.</param>
    /// <returns>The path.</returns>
    internal static string PathFor(string outputPath, string temporaryFolder) =>
        System.IO.Path.Combine(
            FolderFor(outputPath, temporaryFolder),
            System.IO.Path.GetFileNameWithoutExtension(outputPath) + Extension);

    /// <summary>A recording for a request that has not been written yet.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The recording, alpha pending.</returns>
    internal static LiveRecording For(LiveAuthoringRequest request) =>
        new LiveRecording(PathFor(request.OutputPath, request.TemporaryFolder), request, AlphaPending);

    /// <summary>Writes (or rewrites) the recording file, whole.</summary>
    internal void Save()
    {
        string temporary = Path + ".tmp";
        System.IO.File.WriteAllText(temporary, Format(Request, AlphaState), new System.Text.UTF8Encoding(false));
        System.IO.File.Move(temporary, Path, true);
    }

    /// <summary>Reads a recording file back.</summary>
    /// <param name="path">The recording file.</param>
    /// <returns>The recording.</returns>
    /// <exception cref="VideoAuthoringException">The file is not a live recording, or is damaged.</exception>
    internal static LiveRecording Load(string path)
    {
        if (!path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
        {
            throw new VideoAuthoringException(
                "'" + path + "' is not a live recording file: its name does not end in '" + Extension + "'.");
        }

        string[] lines = System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8);
        if (lines.Length == 0 || lines[0] != FirstLine)
        {
            throw new VideoAuthoringException("'" + path + "' is not a live recording file: it does not begin '" + FirstLine + "'.");
        }

        Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);
        List<string> captions = new List<string>();
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Length == 0) continue;
            int equals = line.IndexOf('=');
            if (equals <= 0) throw Damaged(path, "line " + (i + 1).ToString(CultureInfo.InvariantCulture) + " has no key");
            string key = line.Substring(0, equals);
            string value = line.Substring(equals + 1);
            if (key == "caption") captions.Add(value);
            else values[key] = value;
        }

        try
        {
            LiveAuthoringRequest request = Parse(values, captions);
            return new LiveRecording(path, request, Get(values, "alpha-state") ?? AlphaPending);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or KeyNotFoundException or OverflowException)
        {
            throw Damaged(path, ex.Message);
        }
    }

    private string File(string suffix) => System.IO.Path.Combine(Folder, BaseName + ".live." + suffix);

    private static VideoAuthoringException Damaged(string path, string why) =>
        new VideoAuthoringException("The live recording file '" + path + "' is damaged: " + why + ".");

    private static string Format(LiveAuthoringRequest request, string alphaState)
    {
        StringBuilder text = new StringBuilder();
        text.Append(FirstLine).Append('\n');

        void Put(string key, string value)
        {
            if (value == null) return;
            text.Append(key).Append('=').Append(Escape(value)).Append('\n');
        }

        void PutNumber(string key, long value) => Put(key, value.ToString(CultureInfo.InvariantCulture));
        void PutFlag(string key, bool value) => Put(key, value ? "true" : "false");

        Put("flavour", request.Flavour.ToString());
        Put("output", System.IO.Path.GetFullPath(request.OutputPath));
        PutNumber("width", request.Width);
        PutNumber("height", request.Height);
        PutNumber("rate-numerator", request.FrameRate.Numerator);
        PutNumber("rate-denominator", request.FrameRate.Denominator);
        Put("color-range", request.ColorRange.ToString());
        Put("color-matrix", request.ColorMatrix.ToString());
        Put("color-primaries", request.ColorPrimaries.ToString());
        Put("color-transfer", request.ColorTransfer.ToString());

        LiveVideoSettings video = request.Video;
        Put("video.usage", video.Usage.ToString());
        PutNumber("video.cpu-used", video.CpuUsed);
        PutNumber("video.threads", video.Threads);
        PutNumber("video.crf", video.ConstantRateFactor);
        PutNumber("video.keyint", video.KeyframeIntervalFrames);
        Put("video.track-name", video.TrackName);
        Put("video.alpha", video.Alpha.ToString());
        PutFlag("video.fill", video.FillTransparentPixels);
        if (video.AlphaConstantRateFactor.HasValue) PutNumber("video.alpha-crf", video.AlphaConstantRateFactor.Value);
        PutNumber("video.bit-depth", video.BitDepth);

        AuthoringAudioSettings audio = request.Audio;
        Put("audio.codec", audio.Codec.ToString());
        PutFlag("audio.include", audio.Include);
        PutNumber("audio.bitrate", audio.BitrateKilobitsPerSecond);
        if (audio.VorbisQuality.HasValue) Put("audio.vorbis-quality", audio.VorbisQuality.Value.ToString("R", CultureInfo.InvariantCulture));
        PutNumber("audio.sample-rate", audio.SampleRateHz);
        PutNumber("audio.channels", audio.Channels);
        Put("audio.language", audio.Language);
        Put("audio.name", audio.Name);
        PutNumber("audio.flac-bit-depth", audio.FlacBitDepth);
        PutFlag("audio.silent", audio.Silent);

        foreach (AuthoringCaptionInput caption in request.Captions)
        {
            // Each field escaped on its own (a tab inside one included), then joined with raw tabs.
            text.Append("caption=")
                .Append(EscapeField(System.IO.Path.GetFullPath(caption.Path))).Append('\t')
                .Append(EscapeField(caption.Language)).Append('\t')
                .Append(EscapeField(caption.Name ?? string.Empty)).Append('\t')
                .Append(((int)caption.Flags).ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        Put("chapters", string.IsNullOrWhiteSpace(request.ChaptersPath) ? null : System.IO.Path.GetFullPath(request.ChaptersPath));
        Put("title", request.Title);
        Put("container", request.Container.ToString());
        PutFlag("cues-to-front", request.CuesToFront);
        PutFlag("require-no-extra-playback-packages", request.RequireNoExtraPlaybackPackages);
        PutFlag("validate-profile", request.ValidateProfile);
        PutFlag("fail-when-profile-fails", request.FailWhenProfileFails);
        PutNumber("real-time-window-ticks", request.RealTimeWindow.Ticks);
        Put("alpha-state", alphaState);
        return text.ToString();
    }

    private static LiveAuthoringRequest Parse(Dictionary<string, string> values, List<string> captions)
    {
        LiveAuthoringRequest request = new LiveAuthoringRequest
        {
            Flavour = Enum.Parse<VideoAuthoringFlavour>(Require(values, "flavour")),
            OutputPath = Require(values, "output"),
            Width = Int(values, "width"),
            Height = Int(values, "height"),
            FrameRate = new FrameRate(Int(values, "rate-numerator"), Int(values, "rate-denominator")),
            ColorRange = Enum.Parse<VideoColorRange>(Require(values, "color-range")),
            ColorMatrix = Enum.Parse<VideoColorMatrix>(Require(values, "color-matrix")),
            ColorPrimaries = Enum.Parse<VideoColorPrimaries>(Require(values, "color-primaries")),
            ColorTransfer = Enum.Parse<VideoColorTransfer>(Require(values, "color-transfer")),
            ChaptersPath = Get(values, "chapters"),
            Title = Get(values, "title"),
            Container = Enum.Parse<AuthoringContainerFormat>(Require(values, "container")),
            CuesToFront = Flag(values, "cues-to-front"),
            RequireNoExtraPlaybackPackages = Flag(values, "require-no-extra-playback-packages"),
            ValidateProfile = Flag(values, "validate-profile"),
            FailWhenProfileFails = Flag(values, "fail-when-profile-fails"),
            RealTimeWindow = TimeSpan.FromTicks(long.Parse(Require(values, "real-time-window-ticks"), CultureInfo.InvariantCulture)),
        };

        LiveVideoSettings video = request.Video;
        video.Usage = Enum.Parse<Av1EncoderUsage>(Require(values, "video.usage"));
        video.CpuUsed = Int(values, "video.cpu-used");
        video.Threads = Int(values, "video.threads");
        video.ConstantRateFactor = Int(values, "video.crf");
        video.KeyframeIntervalFrames = Int(values, "video.keyint");
        video.TrackName = Get(values, "video.track-name");
        video.Alpha = Enum.Parse<AuthoringAlphaMode>(Require(values, "video.alpha"));
        video.FillTransparentPixels = Flag(values, "video.fill");
        video.AlphaConstantRateFactor = Get(values, "video.alpha-crf") != null ? Int(values, "video.alpha-crf") : null;
        video.BitDepth = Int(values, "video.bit-depth");

        AuthoringAudioSettings audio = request.Audio;
        audio.Codec = Enum.Parse<AuthoringAudioCodec>(Require(values, "audio.codec"));
        audio.Include = Flag(values, "audio.include");
        audio.BitrateKilobitsPerSecond = Int(values, "audio.bitrate");
        string quality = Get(values, "audio.vorbis-quality");
        audio.VorbisQuality = quality != null ? double.Parse(quality, CultureInfo.InvariantCulture) : null;
        audio.SampleRateHz = Int(values, "audio.sample-rate");
        audio.Channels = Int(values, "audio.channels");
        audio.Language = Get(values, "audio.language");
        audio.Name = Get(values, "audio.name");
        audio.FlacBitDepth = Int(values, "audio.flac-bit-depth");
        audio.Silent = Flag(values, "audio.silent");

        foreach (string line in captions)
        {
            string[] parts = line.Split('\t');
            if (parts.Length != 4) throw new FormatException("a caption line does not have four fields");
            request.Captions.Add(new AuthoringCaptionInput(
                Unescape(parts[0]),
                Unescape(parts[1]),
                parts[2].Length == 0 ? null : Unescape(parts[2]),
                (CaptionTrackFlags)int.Parse(parts[3], CultureInfo.InvariantCulture)));
        }

        return request;
    }

    private static string Get(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out string value) ? Unescape(value) : null;

    private static string Require(Dictionary<string, string> values, string key) =>
        Get(values, key) ?? throw new KeyNotFoundException("it has no '" + key + "' line");

    private static int Int(Dictionary<string, string> values, string key) =>
        int.Parse(Require(values, key), CultureInfo.InvariantCulture);

    private static bool Flag(Dictionary<string, string> values, string key) =>
        Require(values, key) switch
        {
            "true" => true,
            "false" => false,
            _ => throw new FormatException("its '" + key + "' line is neither true nor false"),
        };

    // Backslash first, then the characters a line or a caption field cannot hold. A caption line's own field
    // separator is a raw tab, so the fields are escaped before they are joined and unescaped after the split.
    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal);

    private static string EscapeField(string value) => Escape(value).Replace("\t", "\\t", StringComparison.Ordinal);

    private static string Unescape(string value)
    {
        if (value.IndexOf('\\') < 0) return value;

        StringBuilder text = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c != '\\' || i == value.Length - 1)
            {
                text.Append(c);
                continue;
            }

            char next = value[++i];
            text.Append(next switch
            {
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                _ => next,
            });
        }

        return text.ToString();
    }
}
