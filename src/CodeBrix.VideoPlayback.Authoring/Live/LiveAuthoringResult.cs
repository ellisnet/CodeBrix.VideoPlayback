using System;
using System.Collections.Generic;

namespace CodeBrix.VideoPlayback.Authoring.Live;

/// <summary>
/// What a live recording produced - returned by <see cref="LiveAuthoringWriter.Finish" /> and by
/// <see cref="LiveAuthoringWriter.Recover" />: the authored file, described exactly as a file-fed run describes
/// it, and the recording's own figures.
/// </summary>
public sealed class LiveAuthoringResult
{
    /// <summary>Creates a result.</summary>
    /// <param name="authoring">The authored file, as <see cref="CbvAuthor.Write" /> describes one.</param>
    /// <param name="status">The recording's final figures.</param>
    /// <param name="recovered">True when the file was completed from a recording's leftover intermediates.</param>
    /// <exception cref="ArgumentNullException"><paramref name="authoring" /> or <paramref name="status" /> is null.</exception>
    public LiveAuthoringResult(VideoAuthoringResult authoring, LiveAuthoringStatus status, bool recovered)
    {
        Authoring = authoring ?? throw new ArgumentNullException(nameof(authoring));
        Status = status ?? throw new ArgumentNullException(nameof(status));
        Recovered = recovered;
    }

    /// <summary>
    /// The authored file: its path and size, the passes that ran (as settings lines), the streamable-profile
    /// report, the muxer's summary and the notes - the same type <see cref="CbvAuthor.Write" /> returns.
    /// </summary>
    public VideoAuthoringResult Authoring { get; }

    /// <summary>
    /// The recording's final figures. For a recovered file, the frames and sound that were whole; the timing
    /// figures are zero, because the process that measured them is gone.
    /// </summary>
    public LiveAuthoringStatus Status { get; }

    /// <summary>True when the file was completed by <see cref="LiveAuthoringWriter.Recover" />.</summary>
    public bool Recovered { get; }

    /// <summary>Where the file was written.</summary>
    public string OutputPath => Authoring.OutputPath;

    /// <summary>True when the file was checked against the streamable profile and passed.</summary>
    public bool PassesProfile => Authoring.PassesProfile;

    /// <summary>What the run wants the caller to know.</summary>
    public IReadOnlyList<string> Notes => Authoring.Notes;

    /// <summary>A one-line summary.</summary>
    /// <returns>The file's summary, the recording's, and whether it was recovered.</returns>
    public override string ToString() =>
        Authoring + "; " + Status + (Recovered ? "; recovered" : string.Empty);
}
