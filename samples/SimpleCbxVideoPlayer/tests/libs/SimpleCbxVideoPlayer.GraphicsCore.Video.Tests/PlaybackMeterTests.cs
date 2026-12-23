using SilverAssertions;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Playback;
using System;
using Xunit;

namespace SimpleCbxVideoPlayer.GraphicsCore.Video.Tests;

public class PlaybackMeterTests
{
    [Fact]
    public void Nothing_is_said_before_the_first_frame()
    {
        new PlaybackMeter().Text.Should().BeEmpty();
    }

    [Fact]
    public void The_rate_and_the_drawing_time_cover_the_last_second_only()
    {
        //Arrange
        PlaybackMeter meter = new PlaybackMeter();

        //Act - two slow seconds, then two at fifty frames a second
        for (var i = 0; i < 20; i++) { meter.Record(TimeSpan.FromMilliseconds(i * 100), TimeSpan.FromMilliseconds(9), 0); }
        for (var i = 0; i < 100; i++) { meter.Record(TimeSpan.FromMilliseconds(2000 + (i * 20)), TimeSpan.FromMilliseconds(2), 0); }

        //Assert
        meter.FramesPerSecond.Should().BeApproximately(50, 0.01);
        meter.MillisecondsPerFrame.Should().BeApproximately(2, 0.001);
    }

    [Fact]
    public void Dropped_frames_are_counted_from_the_restart()
    {
        //Arrange
        PlaybackMeter meter = new PlaybackMeter();
        meter.Record(TimeSpan.Zero, TimeSpan.FromMilliseconds(1), 5);

        //Act
        meter.Restart(5);
        meter.Record(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(1), 8);

        //Assert
        meter.DroppedFrames.Should().Be(3);
    }
}
