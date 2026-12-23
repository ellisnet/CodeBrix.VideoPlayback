using System;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.VideoPlayback.Frames;
using CodeBrix.VideoPlayback.Rendering;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.GraphicsCore.Tests;

/// <summary>
/// Checks what happens to a video the graphics device is there for but cannot compose: under GpuAuto it moves to the
/// processor and says why, and under GpuNoFallback it fails.
/// </summary>
public class DeviceRefusalTests
{
    private const int Size = 32;

    // Wider than any device's largest texture today.
    private const int TooWide = 40000;

    [Fact]
    public void GpuAuto_hands_a_video_the_device_cannot_compose_to_the_processor_and_says_why()
    {
        RequireGraphics();
        HeadlessGraphicsContext.Run(graphics =>
        {
            //Arrange
            using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
            using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter(graphics);
            using SKGraphiteRecorder recorder = graphics.CreateRecorder();
            using SKSurface window = SKSurface.Create(recorder, Info());
            using VideoFrame white = TestFrames.CreateFlat(pool, TooWide, 16, 235, 128, 128, TestFrames.Bt709Limited);
            int changes = 0;
            string reason = null;
            presenter.RenderPathChanged += (sender, args) =>
            {
                changes++;
                reason = args.Reason;
            };

            //Act
            presenter.Present(white);
            presenter.Draw(window.Canvas, SKRect.Create(Size, Size), VideoStretch.Fill);
            presenter.Present(white);
            presenter.Update();

            //Assert - the refused frame itself is shown, and the next one does not ask the device again
            presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Cpu);
            changes.Should().Be(2, "the device was chosen first, and the processor after the refusal");
            reason.Should().Contain("could not compose this video");
            presenter.LastRenderPathReport.Should().Contain("composing on the CPU").And.Contain("could not compose this video");
            presenter.ComposedWidth.Should().Be(TooWide);
            using SKGraphiteRecording recording = recorder.Snap();
            graphics.InsertRecording(recording).Should().Be(SKGraphiteInsertStatus.Success);
            byte[] pixels = HeadlessGraphicsContext.ReadPixels(graphics, window, Size, Size);
            byte middle = pixels[((Size / 2 * Size) + (Size / 2)) * 4];
            middle.Should().Be((byte)255);
            using SKImage captured = presenter.CaptureComposedFrame();
            captured.Width.Should().Be(TooWide);
        });
    }

    [Fact]
    public void The_device_is_tried_again_for_the_next_video()
    {
        RequireGraphics();
        HeadlessGraphicsContext.Run(graphics =>
        {
            //Arrange
            using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
            using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter(graphics);
            using VideoFrame tooWide = TestFrames.CreateFlat(pool, TooWide, 16, 235, 128, 128, TestFrames.Bt709Limited);
            using VideoFrame fine = TestFrames.CreateFlat(pool, Size, Size, 235, 128, 128, TestFrames.Bt709Limited);
            presenter.Present(tooWide);
            presenter.Update();
            VideoRenderBackend refused = presenter.ActiveRenderPath;

            //Act
            presenter.Present(fine);
            presenter.Update();

            //Assert
            refused.Should().Be(VideoRenderBackend.Cpu);
            presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Gpu);
        });
    }

    [Fact]
    public void GpuNoFallback_fails_for_a_video_the_device_cannot_compose()
    {
        RequireGraphics();
        HeadlessGraphicsContext.Run(graphics =>
        {
            //Arrange
            using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
            using GraphicsCoreVideoPresenter presenter =
                new GraphicsCoreVideoPresenter(graphics) { RenderPath = VideoRenderPath.GpuNoFallback };
            using VideoFrame tooWide = TestFrames.CreateFlat(pool, TooWide, 16, 235, 128, 128, TestFrames.Bt709Limited);
            presenter.Present(tooWide);

            //Act
            Action compose = () => presenter.Update();

            //Assert
            compose.Should().Throw<VideoPlaybackException>().WithMessage("*" + TooWide + "x16*");
        });
    }

    private static void RequireGraphics() =>
        Assert.SkipUnless(
            HeadlessGraphicsContext.IsAvailable,
            "No headless graphics context: " + HeadlessGraphicsContext.UnavailableReason);

    private static SKImageInfo Info() => new SKImageInfo(Size, Size, SKColorType.Bgra8888, SKAlphaType.Premul);
}
