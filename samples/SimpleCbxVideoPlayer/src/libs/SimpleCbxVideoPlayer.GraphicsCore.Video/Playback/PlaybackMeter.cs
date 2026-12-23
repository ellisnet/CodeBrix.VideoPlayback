using System;
using System.Collections.Generic;
using System.Globalization;

namespace SimpleCbxVideoPlayer.GraphicsCore.Video.Playback;

/// <summary>
/// Measures how playback is going, over the last second: how many frames were shown, how many were dropped,
/// and how long the player took to draw one.
/// </summary>
/// <remarks>
/// This sample's two players measure the same things in the same way and show them in the same words, so that
/// they can be run side by side and compared. The time per frame is what the drawing THREAD spends handing a
/// new frame over; the graphics device goes on working after that, and its own time is not in the number.
/// </remarks>
public sealed class PlaybackMeter
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(1);

    private readonly Queue<(TimeSpan At, TimeSpan Drawing)> frames = new();
    private long droppedAtStart;
    private long droppedNow;
    private TimeSpan drawingTotal;
    private TimeSpan newest;

    /// <summary>Frames shown a second, or zero before two have been shown.</summary>
    public double FramesPerSecond
    {
        get
        {
            if (frames.Count < 2) { return 0; }

            var span = (newest - frames.Peek().At).TotalSeconds;
            return span <= 0 ? 0 : (frames.Count - 1) / span;
        }
    }

    /// <summary>Frames that were decoded but never shown, since the measuring started.</summary>
    public long DroppedFrames => Math.Max(0, droppedNow - droppedAtStart);

    /// <summary>The mean time the drawing thread took for a new frame, in milliseconds.</summary>
    public double MillisecondsPerFrame => frames.Count == 0 ? 0 : drawingTotal.TotalMilliseconds / frames.Count;

    /// <summary>The three numbers in one line, or an empty string before the first frame.</summary>
    public string Text => frames.Count == 0
        ? string.Empty
        : string.Create(
            CultureInfo.CurrentCulture,
            $"{FramesPerSecond:0.0} frames/s · {DroppedFrames} dropped · {MillisecondsPerFrame:0.00} ms per frame");

    /// <summary>Forgets everything and starts again.</summary>
    /// <param name="droppedSoFar">The player's running count of dropped frames, which is counted from here.</param>
    public void Restart(long droppedSoFar)
    {
        frames.Clear();
        drawingTotal = TimeSpan.Zero;
        droppedAtStart = droppedSoFar;
        droppedNow = droppedSoFar;
    }

    /// <summary>Records one new frame that was drawn.</summary>
    /// <param name="at">When it was drawn, on any clock that only goes forward.</param>
    /// <param name="drawing">How long the drawing took.</param>
    /// <param name="droppedSoFar">The player's running count of dropped frames.</param>
    public void Record(TimeSpan at, TimeSpan drawing, long droppedSoFar)
    {
        frames.Enqueue((at, drawing));
        drawingTotal += drawing;
        newest = at;
        droppedNow = droppedSoFar;

        while (at - frames.Peek().At > Window) { drawingTotal -= frames.Dequeue().Drawing; }
    }
}
