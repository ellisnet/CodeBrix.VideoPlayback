using System;
using System.Collections.Generic;
using CodeBrix.VideoPlayback.Authoring.Live;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// Keeps a live recording's processing-time account and judges whether it is keeping up with real time: each
/// frame is charged its own write plus the sound written since the previous frame, and the recording is behind
/// when the last window of frames took longer to process than it lasts.
/// </summary>
internal sealed class RealTimeMeter
{
    private readonly TimeSpan frameDuration;
    private readonly int windowFrames;
    private readonly Queue<TimeSpan> window = new Queue<TimeSpan>();
    private TimeSpan windowSum;
    private TimeSpan pendingAudio;

    /// <summary>Creates a meter.</summary>
    /// <param name="frameDuration">One frame's duration - the budget per frame.</param>
    /// <param name="windowFrames">How many frames the judgement looks at.</param>
    internal RealTimeMeter(TimeSpan frameDuration, int windowFrames)
    {
        this.frameDuration = frameDuration;
        this.windowFrames = Math.Max(1, windowFrames);
    }

    /// <summary>The frames charged so far.</summary>
    internal long Frames { get; private set; }

    /// <summary>All the processing time charged so far.</summary>
    internal TimeSpan Total { get; private set; }

    /// <summary>The longest any one frame took.</summary>
    internal TimeSpan Longest { get; private set; }

    /// <summary>Whether the last full window took longer than it lasts.</summary>
    internal bool IsBehind { get; private set; }

    /// <summary>How many times the recording has fallen behind.</summary>
    internal int TimesFellBehind { get; private set; }

    /// <summary>How many frames the window holds when full.</summary>
    internal int WindowFrames => windowFrames;

    /// <summary>Charges the time one sound write took; it counts against the next frame.</summary>
    /// <param name="cost">The time.</param>
    internal void AddAudio(TimeSpan cost)
    {
        pendingAudio += cost;
        Total += cost;
    }

    /// <summary>Charges the time one frame's write took, and re-judges.</summary>
    /// <param name="cost">The time the frame's own write took.</param>
    /// <returns>True when <see cref="IsBehind" /> changed.</returns>
    internal bool AddFrame(TimeSpan cost)
    {
        TimeSpan charged = cost + pendingAudio;
        pendingAudio = TimeSpan.Zero;
        Total += cost;
        Frames++;
        if (charged > Longest) Longest = charged;

        window.Enqueue(charged);
        windowSum += charged;
        if (window.Count > windowFrames) windowSum -= window.Dequeue();

        bool behind = window.Count == windowFrames && windowSum > frameDuration * windowFrames;
        if (behind == IsBehind) return false;

        IsBehind = behind;
        if (behind) TimesFellBehind++;
        return true;
    }

    /// <summary>A snapshot of the account.</summary>
    /// <param name="audioFrames">The audio sample frames written.</param>
    /// <param name="audioSampleRate">Their rate, or 0 without sound.</param>
    /// <param name="recordedDuration">The picture recorded so far.</param>
    /// <returns>The status.</returns>
    internal LiveAuthoringStatus Snapshot(long audioFrames, int audioSampleRate, TimeSpan recordedDuration)
    {
        TimeSpan recent = window.Count == 0 ? TimeSpan.Zero : TimeSpan.FromTicks(windowSum.Ticks / window.Count);
        double factor = window.Count == 0
            ? 0d
            : windowSum <= TimeSpan.Zero
                ? double.PositiveInfinity
                : (frameDuration.Ticks * (double)window.Count) / windowSum.Ticks;
        TimeSpan audioDuration = audioSampleRate > 0
            ? TimeSpan.FromTicks(audioFrames * TimeSpan.TicksPerSecond / audioSampleRate)
            : TimeSpan.Zero;

        return new LiveAuthoringStatus(
            Frames,
            audioFrames,
            frameDuration,
            recordedDuration,
            audioDuration,
            Total,
            recent,
            Longest,
            factor,
            IsBehind,
            TimesFellBehind,
            windowFrames);
    }
}
