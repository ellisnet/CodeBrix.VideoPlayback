using System;
using System.Collections.Generic;
using CodeBrix.VideoPlayback.Authoring.Live;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.Authoring.Tests.Live;

/// <summary>
/// The live writer's real-time report - <see cref="LiveAuthoringWriter.Status" /> and
/// <see cref="LiveAuthoringRequest.RealTimeStatusChanged" /> - driven by a clock the test steps, so every figure is
/// exact: each write call reads the clock twice, and so costs exactly one step.
/// </summary>
public class LiveRealTimeTests
{
    [Fact]
    public void Encoding_faster_than_real_time_is_reported_as_keeping_up()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-realtime-fast");
        SteppedClock clock = new SteppedClock(TimeSpan.FromMilliseconds(20));
        using LiveAuthoringWriter writer = Writer(work, clock, false, new List<LiveAuthoringStatus>());

        //Act
        WriteFrames(writer, 15);
        LiveAuthoringStatus status = writer.Status;

        //Assert
        status.FramesWritten.Should().Be(15);
        status.FrameDuration.Should().Be(TimeSpan.FromMilliseconds(100));
        status.WindowFrames.Should().Be(10);
        status.RecentFrameProcessingTime.Should().Be(TimeSpan.FromMilliseconds(20));
        status.AverageFrameProcessingTime.Should().Be(TimeSpan.FromMilliseconds(20));
        status.ProcessingTime.Should().Be(TimeSpan.FromMilliseconds(300));
        status.RealTimeFactor.Should().Be(5d);
        status.IsBehindRealTime.Should().BeFalse();
        status.TimesFellBehind.Should().Be(0);
    }

    [Fact]
    public void Falling_behind_and_catching_up_are_both_reported_and_no_frame_is_dropped()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-realtime-behind");
        SteppedClock clock = new SteppedClock(TimeSpan.FromMilliseconds(20));
        List<LiveAuthoringStatus> changes = new List<LiveAuthoringStatus>();
        using LiveAuthoringWriter writer = Writer(work, clock, false, changes);

        //Act
        WriteFrames(writer, 10);
        bool behindBefore = writer.Status.IsBehindRealTime;
        clock.Step = TimeSpan.FromMilliseconds(200);
        WriteFrames(writer, 4);
        int changesAfterFour = changes.Count;
        WriteFrames(writer, 1);
        LiveAuthoringStatus behind = writer.Status;
        WriteFrames(writer, 5);
        clock.Step = TimeSpan.FromMilliseconds(10);
        WriteFrames(writer, 10);
        LiveAuthoringStatus caughtUp = writer.Status;
        LiveAuthoringResult result = writer.Finish();

        //Assert
        behindBefore.Should().BeFalse();
        changesAfterFour.Should().Be(0);
        behind.IsBehindRealTime.Should().BeTrue();
        behind.RealTimeFactor.Should().BeLessThan(1d);
        behind.LongestFrameProcessingTime.Should().Be(TimeSpan.FromMilliseconds(200));
        changes.Count.Should().Be(2);
        changes[0].IsBehindRealTime.Should().BeTrue();
        changes[0].FramesWritten.Should().Be(15);
        changes[0].TimesFellBehind.Should().Be(1);
        changes[1].IsBehindRealTime.Should().BeFalse();
        caughtUp.IsBehindRealTime.Should().BeFalse();
        caughtUp.TimesFellBehind.Should().Be(1);
        result.Status.FramesWritten.Should().Be(30);
        result.Status.TimesFellBehind.Should().Be(1);
    }

    [Fact]
    public void The_sound_counts_against_the_pictures_budget()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-realtime-sound");
        SteppedClock clock = new SteppedClock(TimeSpan.FromMilliseconds(40));
        List<LiveAuthoringStatus> changes = new List<LiveAuthoringStatus>();
        using LiveAuthoringWriter writer = Writer(work, clock, true, changes);
        float[] halfFrame = LiveTestMedia.Tone(2400, 2, 0);

        //Act - each frame costs 40 ms itself and 80 ms of sound: 120 ms against a 100 ms budget.
        for (int i = 0; i < 10; i++)
        {
            writer.WriteFrame(LiveTestMedia.Frame(64, 36, i));
            writer.WriteAudio(halfFrame);
            writer.WriteAudio(halfFrame);
        }

        //Assert - the window only fills on the tenth frame, which is charged the sound written before it
        LiveAuthoringStatus status = writer.Status;
        status.ProcessingTime.Should().Be(TimeSpan.FromMilliseconds(1200));
        status.AudioFramesWritten.Should().Be(48000);
        status.AudioDuration.Should().Be(TimeSpan.FromSeconds(1));
        changes.Count.Should().Be(1);
        changes[0].FramesWritten.Should().Be(10);
        status.IsBehindRealTime.Should().BeTrue();
    }

    [Fact]
    public void Nothing_is_judged_before_the_window_has_filled()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-realtime-window");
        SteppedClock clock = new SteppedClock(TimeSpan.FromMilliseconds(500));
        List<LiveAuthoringStatus> changes = new List<LiveAuthoringStatus>();
        using LiveAuthoringWriter writer = Writer(work, clock, false, changes);

        //Act
        WriteFrames(writer, 9);
        bool beforeFull = writer.Status.IsBehindRealTime;
        double factor = writer.Status.RealTimeFactor;
        WriteFrames(writer, 1);

        //Assert
        beforeFull.Should().BeFalse();
        factor.Should().Be(0.2d);
        changes.Count.Should().Be(1);
        writer.Status.IsBehindRealTime.Should().BeTrue();
    }

    [Fact]
    public void Before_any_frame_the_status_is_empty()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-realtime-empty");
        using LiveAuthoringWriter writer = Writer(work, new SteppedClock(TimeSpan.Zero), false, new List<LiveAuthoringStatus>());

        //Act
        LiveAuthoringStatus status = writer.Status;

        //Assert
        status.FramesWritten.Should().Be(0);
        status.RealTimeFactor.Should().Be(0d);
        status.AverageFrameProcessingTime.Should().Be(TimeSpan.Zero);
        status.IsBehindRealTime.Should().BeFalse();
        status.ToString().Should().Be("0 frame(s), 00:00:00, 0.00x real time");
    }

    private static LiveAuthoringWriter Writer(
        WorkFolder work,
        SteppedClock clock,
        bool sound,
        List<LiveAuthoringStatus> changes)
    {
        LiveAuthoringRequest request = LiveTestMedia.Request(
            work, VideoAuthoringFlavour.Bespoke, "clip.cbv", 64, 36);
        request.Audio.Include = sound;
        request.RealTimeStatusChanged = changes.Add;

        LiveAuthoringWriter.ClockOverride.Value = clock.Read;
        try
        {
            return new LiveAuthoringWriter(request);
        }
        finally
        {
            LiveAuthoringWriter.ClockOverride.Value = null;
        }
    }

    private static void WriteFrames(LiveAuthoringWriter writer, int count)
    {
        long start = writer.FramesWritten;
        for (long i = start; i < start + count; i++) writer.WriteFrame(LiveTestMedia.Frame(64, 36, i));
    }

    // A clock that moves on by Step every time it is read.
    private sealed class SteppedClock
    {
        private TimeSpan now;

        internal SteppedClock(TimeSpan step)
        {
            Step = step;
        }

        internal TimeSpan Step { get; set; }

        internal TimeSpan Read()
        {
            now += Step;
            return now;
        }
    }
}
