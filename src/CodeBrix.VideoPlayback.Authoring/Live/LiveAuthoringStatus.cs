using System;
using System.Globalization;

namespace CodeBrix.VideoPlayback.Authoring.Live;

/// <summary>
/// A snapshot of a live recording: how much has been written, how long the writing took, and whether encoding is
/// keeping up with real time. Read it from <see cref="LiveAuthoringWriter.Status" /> at any moment; it is also
/// handed to <see cref="LiveAuthoringRequest.RealTimeStatusChanged" />.
/// </summary>
/// <remarks>
/// <para>
/// PROCESSING TIME is the time spent inside <see cref="LiveAuthoringWriter.WriteFrame" /> and
/// <see cref="LiveAuthoringWriter.WriteAudio" /> - encoding and writing the intermediates. Each frame is charged
/// the time of its own <c>WriteFrame</c> call plus every <c>WriteAudio</c> call since the previous frame, so the
/// sound's cost counts against the picture's real-time budget.
/// </para>
/// <para>
/// BEHIND REAL TIME means: over the last <see cref="WindowFrames" /> frames (the request's
/// <see cref="LiveAuthoringRequest.RealTimeWindow" />, one second by default), the frames took longer to process
/// than they last. It is judged once the window has filled, and re-judged on every frame. The writer NEVER drops
/// a frame because of it - a frame handed over is a frame written. What to do about it is the caller's decision:
/// drop frames before they reach the writer, lower the frame size, raise <see cref="LiveVideoSettings.CpuUsed" />,
/// or record now and author later.
/// </para>
/// </remarks>
public sealed class LiveAuthoringStatus
{
    /// <summary>Creates a snapshot.</summary>
    /// <param name="framesWritten">The frames written so far.</param>
    /// <param name="audioFramesWritten">The audio sample frames (one sample per channel) written so far.</param>
    /// <param name="frameDuration">The duration of one frame at the request's frame rate.</param>
    /// <param name="recordedDuration">The picture recorded so far.</param>
    /// <param name="audioDuration">The sound recorded so far.</param>
    /// <param name="processingTime">The time spent writing, in total.</param>
    /// <param name="recentFrameProcessingTime">The average time per frame over the window.</param>
    /// <param name="longestFrameProcessingTime">The longest time any one frame took.</param>
    /// <param name="realTimeFactor">How many times faster than real time the window was processed.</param>
    /// <param name="isBehindRealTime">Whether the window took longer to process than it lasts.</param>
    /// <param name="timesFellBehind">How many times the recording has fallen behind.</param>
    /// <param name="windowFrames">How many frames the window holds when full.</param>
    public LiveAuthoringStatus(
        long framesWritten,
        long audioFramesWritten,
        TimeSpan frameDuration,
        TimeSpan recordedDuration,
        TimeSpan audioDuration,
        TimeSpan processingTime,
        TimeSpan recentFrameProcessingTime,
        TimeSpan longestFrameProcessingTime,
        double realTimeFactor,
        bool isBehindRealTime,
        int timesFellBehind,
        int windowFrames)
    {
        FramesWritten = framesWritten;
        AudioFramesWritten = audioFramesWritten;
        FrameDuration = frameDuration;
        RecordedDuration = recordedDuration;
        AudioDuration = audioDuration;
        ProcessingTime = processingTime;
        RecentFrameProcessingTime = recentFrameProcessingTime;
        LongestFrameProcessingTime = longestFrameProcessingTime;
        RealTimeFactor = realTimeFactor;
        IsBehindRealTime = isBehindRealTime;
        TimesFellBehind = timesFellBehind;
        WindowFrames = windowFrames;
    }

    /// <summary>The frames written so far.</summary>
    public long FramesWritten { get; }

    /// <summary>The audio sample frames (one sample per channel) written so far.</summary>
    public long AudioFramesWritten { get; }

    /// <summary>The duration of one frame at the request's frame rate: the real-time budget per frame.</summary>
    public TimeSpan FrameDuration { get; }

    /// <summary>The picture recorded so far: <see cref="FramesWritten" /> frames at the request's frame rate.</summary>
    public TimeSpan RecordedDuration { get; }

    /// <summary>The sound recorded so far.</summary>
    public TimeSpan AudioDuration { get; }

    /// <summary>The time spent inside the writer's write calls, in total.</summary>
    public TimeSpan ProcessingTime { get; }

    /// <summary>The average processing time per frame over the whole recording.</summary>
    public TimeSpan AverageFrameProcessingTime =>
        FramesWritten == 0 ? TimeSpan.Zero : TimeSpan.FromTicks(ProcessingTime.Ticks / FramesWritten);

    /// <summary>The average processing time per frame over the recent window.</summary>
    public TimeSpan RecentFrameProcessingTime { get; }

    /// <summary>The longest processing time any one frame took.</summary>
    public TimeSpan LongestFrameProcessingTime { get; }

    /// <summary>
    /// How many times faster than real time the recent window was processed: above 1 keeps up, below 1 falls
    /// behind. Positive infinity when the window took no measurable time; 0 before any frame.
    /// </summary>
    public double RealTimeFactor { get; }

    /// <summary>
    /// True when the recent window took longer to process than it lasts - encoding is slower than real time. Never
    /// true before the window has filled.
    /// </summary>
    public bool IsBehindRealTime { get; }

    /// <summary>How many times the recording has fallen behind real time.</summary>
    public int TimesFellBehind { get; }

    /// <summary>How many frames the real-time window holds when full.</summary>
    public int WindowFrames { get; }

    /// <summary>A one-line summary.</summary>
    /// <returns>For example <c>300 frame(s), 00:00:10, 3.20x real time</c>.</returns>
    public override string ToString() =>
        FramesWritten.ToString(CultureInfo.InvariantCulture) + " frame(s), " + RecordedDuration.ToString("c", CultureInfo.InvariantCulture)
        + ", " + RealTimeFactor.ToString("0.00", CultureInfo.InvariantCulture) + "x real time"
        + (IsBehindRealTime ? ", BEHIND real time" : string.Empty);
}
