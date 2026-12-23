using CodeBrix.GraphicsCore.Skia;
using SilverAssertions;
using SimpleCbxVideoPlayer.GraphicsCore.Video.Playback;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SimpleCbxVideoPlayer.GraphicsCore.Core.Tests;

public class PlayerViewTests
{
    [Fact]
    public void Choosing_a_video_from_the_drop_down_selects_it_and_closes_the_list()
    {
        //Arrange
        using WindowHarness window = new WindowHarness();
        var second = window.Model.Videos[1];

        //Act
        window.Press("Video").Should().BeTrue();
        window.Press("Choice:" + second.DisplayName).Should().BeTrue();

        //Assert
        ReferenceEquals(window.Model.SelectedVideo, second).Should().BeTrue();
        window.View.Find("Choice:" + second.DisplayName).HasValue.Should().BeFalse();
    }

    [Fact]
    public void Pressing_outside_an_open_drop_down_only_closes_it()
    {
        //Arrange
        using WindowHarness window = new WindowHarness();
        window.Press("RenderPath");

        //Act - on the Play button, which must not start anything
        window.Press("Play");

        //Assert
        window.View.Find("Choice:CPU").HasValue.Should().BeFalse();
        window.Model.Controller.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void The_cpu_render_path_switches_the_lookup_table_panel_off()
    {
        //Arrange
        using WindowHarness window = new WindowHarness();
        var table = "Lut:" + window.Model.Luts[0].Entry.FileName;
        window.View.Find(table).HasValue.Should().BeTrue();

        //Act
        window.Press("RenderPath");
        window.Press("Choice:CPU");

        //Assert
        window.Model.SelectedRenderPath.Should().Be(VideoRenderPathOption.Cpu);
        window.View.Find(table).HasValue.Should().BeFalse();
    }

    [Fact]
    public void A_typed_percentage_is_taken_when_something_else_is_pressed()
    {
        //Arrange
        using WindowHarness window = new WindowHarness();
        var row = window.Model.Luts[0];

        //Act
        window.Press("Percent:" + row.Entry.FileName);
        window.View.IsEditing.Should().BeTrue();
        window.View.TypeText("4x");
        window.View.TypeText("59");
        window.View.Backspace();
        window.Press("Lut:" + row.Entry.FileName);

        //Assert
        row.Percent.Should().Be(45);
        row.IsChecked.Should().BeTrue();
        window.View.IsEditing.Should().BeFalse();
        window.Model.LutSummaryText.Should().Contain("press Play to apply");
    }

    [Fact]
    public async Task A_ticked_table_is_baked_to_the_file_the_person_chose()
    {
        //Arrange
        using WindowHarness window = new WindowHarness();
        var path = Path.Combine(Path.GetTempPath(), "SimpleCbxVideoPlayer-" + Guid.NewGuid().ToString("N") + ".cube");
        window.Model.PickSaveCubePathAsync = _ => Task.FromResult(path);
        window.View.Find("Bake chain to .cube").HasValue.Should().BeFalse("nothing is ticked");

        try
        {
            //Act
            window.Press("Lut:" + window.Model.Luts[0].Entry.FileName);
            window.Press("Bake chain to .cube").Should().BeTrue();
            await Task.Yield();

            //Assert
            File.Exists(path).Should().BeTrue();
            window.Model.BakeStatusText.Should().Contain(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Play_pause_scrub_and_stop_drive_the_player_and_the_picture_appears()
    {
        //Arrange
        using WindowHarness window = new WindowHarness();

        //Act & Assert
        window.Press("Play").Should().BeTrue();
        WaitUntil(window, () => window.Model.Controller.CurrentFrameNumber > 5);
        window.Model.Controller.TransportState.Should().Be(VideoTransportState.Playing);
        window.View.Find("Lut:" + window.Model.Luts[0].Entry.FileName).HasValue
            .Should().BeFalse("the panel is off while the picture runs");

        window.Press("Pause");
        window.Model.Controller.TransportState.Should().Be(VideoTransportState.Paused);

        using (SKImage shown = window.Read())
        using (SKPixmap pixels = shown.PeekPixels())
        {
            SKColor middle = pixels.GetPixelColor(410, 370);
            (middle.Red + middle.Green + middle.Blue).Should().BeGreaterThan(0, "the picture is there");
        }

        window.Press("Scrub");
        window.Model.PositionSeconds.Should().BeApproximately(window.Model.DurationSeconds / 2, 0.05);

        window.Press("Stop");
        window.Model.PositionSeconds.Should().Be(0);
    }

    private static void WaitUntil(WindowHarness window, Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            Thread.Sleep(10);
            window.Draw();
        }

        condition().Should().BeTrue("the player should have got there within a few seconds");
    }
}
