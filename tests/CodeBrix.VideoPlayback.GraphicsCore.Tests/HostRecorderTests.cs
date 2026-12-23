using System;
using System.Threading;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.GraphicsCore.WebGpu.Native;
using CodeBrix.VideoPlayback.Effects;
using CodeBrix.VideoPlayback.Color.Luts;
using CodeBrix.VideoPlayback.Frames;
using CodeBrix.VideoPlayback.Rendering;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.GraphicsCore.Tests;

/// <summary>
/// Checks composing on the application's own recorder: the work is part of the application's recording, and
/// nothing is snapped, inserted or submitted behind its back.
/// </summary>
public class HostRecorderTests
{
    private const int Size = 32;

    [Theory]
    [InlineData(VideoRenderPath.GpuNoFallback)]
    [InlineData(VideoRenderPath.Cpu)]
    public void The_picture_arrives_with_the_applications_own_recording(VideoRenderPath path) => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using SKSurface window = SKSurface.Create(recorder, Info());
        using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter { RenderPath = path };
        presenter.UseGpu(graphics, recorder);

        foreach (byte luma in new byte[] { 235, 16, 235 })
        {
            using VideoFrame frame = Flat(pool, luma);
            presenter.Present(frame);

            //Act
            presenter.Draw(window.Canvas, Everything, VideoStretch.Fill);
            HandOver(graphics, recorder);

            //Assert
            Middle(graphics, window).Should().Be(luma == 235 ? (byte)255 : (byte)0);
        }

        presenter.GraphicsRecorder.Should().BeSameAs(recorder);
    });

    [Fact]
    public void Nothing_reaches_the_device_until_the_application_hands_its_recording_over() => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using SKSurface window = SKSurface.Create(recorder, Info());
        window.Canvas.Clear(SKColors.Black);
        HandOver(graphics, recorder);
        using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();
        presenter.UseGpu(graphics, recorder);
        using VideoFrame white = Flat(pool, 235);

        //Act - the recording that holds the composition is thrown away
        presenter.Present(white);
        presenter.Update();
        using (SKGraphiteRecording abandoned = recorder.Snap()) (abandoned != null).Should().BeTrue();
        presenter.DrawComposedFrame(window.Canvas, Everything, VideoStretch.Fill);
        HandOver(graphics, recorder);

        //Assert - so the surface it was composed on was never drawn
        Middle(graphics, window).Should().NotBe((byte)255);
    });

    [Fact]
    public void A_capture_sees_a_frame_the_application_has_not_handed_over_yet() => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using SKSurface window = SKSurface.Create(recorder, Info());
        using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();
        presenter.UseGpu(graphics, recorder);
        using VideoFrame white = Flat(pool, 235);
        presenter.Present(white);
        presenter.Draw(window.Canvas, Everything, VideoStretch.Fill);

        //Act
        using SKImage before = presenter.CaptureComposedFrame();
        HandOver(graphics, recorder);
        using SKImage after = presenter.CaptureComposedFrame();

        //Assert - and the application's frame is not disturbed
        Red(before).Should().Be((byte)255);
        Red(after).Should().Be((byte)255);
        Middle(graphics, window).Should().Be((byte)255);
    });

    [Fact]
    public void A_picture_recorded_for_later_is_not_changed_by_the_next_frame() => OnDevice(graphics =>
    {
        //Arrange - a host that records its window as a picture and draws that picture afterwards
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using SKSurface window = SKSurface.Create(recorder, Info());
        using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();
        presenter.UseGpu(graphics, recorder);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);

        //Act
        presenter.Present(white);
        using SKPicture picture = Record(presenter);
        presenter.Present(black);
        presenter.Update();
        window.Canvas.DrawPicture(picture);
        HandOver(graphics, recorder);

        //Assert
        Middle(graphics, window).Should().Be((byte)255);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_new_recorder_gets_the_picture_that_is_on_screen(bool oldOneIsGone) => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        SKGraphiteRecorder old = graphics.CreateRecorder();
        using SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using SKSurface window = SKSurface.Create(recorder, Info());
        using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();
        presenter.Effects.Add(new LutEffect(Lut3D.CreateIdentity(5)));
        presenter.UseGpu(graphics, old);
        using VideoFrame white = Flat(pool, 235);
        presenter.Present(white);
        presenter.Update();
        if (oldOneIsGone) old.Dispose();

        //Act
        presenter.UseGpu(graphics, recorder);
        presenter.Draw(window.Canvas, Everything, VideoStretch.Fill);
        HandOver(graphics, recorder);
        old.Dispose();

        //Assert
        Middle(graphics, window).Should().BeGreaterThan((byte)250);
        presenter.GetStatistics().FramesComposed.Should().Be(2L);
    });

    [Fact]
    public void Going_back_to_a_recorder_of_its_own_and_to_the_processor_works() => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using SKSurface window = SKSurface.Create(recorder, Info());
        using SKSurface host = SKSurface.Create(Info());
        using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();
        using VideoFrame white = Flat(pool, 235);
        presenter.UseGpu(graphics, recorder);
        presenter.Present(white);
        presenter.Update();

        //Act
        presenter.UseGpu(graphics);
        presenter.Draw(window.Canvas, Everything, VideoStretch.Fill);
        HandOver(graphics, recorder);
        byte own = Middle(graphics, window);
        presenter.UseGpu(null);
        presenter.Draw(host.Canvas, Everything, VideoStretch.Fill);

        //Assert
        own.Should().Be((byte)255);
        (presenter.GraphicsRecorder == null).Should().BeTrue();
        presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Cpu);
        using SKPixmap map = host.PeekPixels();
        map.GetPixelColor(Size / 2, Size / 2).Red.Should().Be((byte)255);
        using SKImage stillUsable = window.Snapshot();
        (stillUsable != null).Should().BeTrue("the application's recorder is not the presenter's to dispose");
    });

    [Fact]
    public void Overlays_and_CurrentImage_work_on_the_applications_recorder() => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        SKGraphiteImageCache images = new SKGraphiteImageCache();
        using SKGraphiteRecorder recorder = graphics.CreateRecorder(-1, images.FindOrCreate, images.Dispose);
        using SKSurface window = SKSurface.Create(recorder, Info());
        using SKBitmap bitmap = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Blue);
        using SKImage logo = SKImage.FromBitmap(bitmap);
        using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();
        presenter.Composing += (sender, args) => args.Canvas.DrawImage(logo, 0f, 0f, SKSamplingOptions.Default);
        presenter.UseGpu(graphics, recorder);
        using VideoFrame white = Flat(pool, 235);
        presenter.Present(white);
        presenter.Update();

        //Act
        window.Canvas.DrawImage(presenter.CurrentImage, 0f, 0f, SKSamplingOptions.Default);
        HandOver(graphics, recorder);
        byte[] pixels = HeadlessGraphicsContext.ReadPixels(graphics, window, Size, Size);

        //Assert
        pixels[((4 * Size) + 4) * 4].Should().Be((byte)255);
        pixels[(((4 * Size) + 4) * 4) + 2].Should().Be((byte)0);
        pixels[(((20 * Size) + 20) * 4) + 2].Should().Be((byte)255);
    });

    [Fact]
    public void A_disposed_recorder_counts_as_a_lost_device() => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();
        presenter.UseGpu(graphics, recorder);
        using VideoFrame white = Flat(pool, 235);
        presenter.Present(white);
        presenter.Update();
        recorder.Dispose();

        //Act
        SKImage image = presenter.CurrentImage;
        Action capture = () => presenter.CaptureComposedFrame();
        capture.Should().Throw<VideoPlaybackException>();
        presenter.Present(white);
        presenter.Update();
        VideoRenderBackend fallback = presenter.ActiveRenderPath;
        presenter.RenderPath = VideoRenderPath.GpuNoFallback;
        Action insist = () => presenter.Update();

        //Assert
        (image == null).Should().BeTrue();
        fallback.Should().Be(VideoRenderBackend.Cpu);
        insist.Should().Throw<VideoPlaybackException>().WithMessage("*lost or closed*");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_device_that_dies_with_an_unsubmitted_frame_does_not_take_the_process_with_it(bool disposed) => OnDevice(graphics =>
    {
        //Arrange - a device of this test's own, to destroy
        WebGpuDevice.TryCreate(new WebGpuDeviceOptions { Label = "to be destroyed" }, out WebGpuDevice device, out string reason)
            .Should().BeTrue(reason ?? string.Empty);
        SKGraphiteContext lost = Context(device);
        SKGraphiteRecorder old = lost.CreateRecorder();
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using SKSurface window = SKSurface.Create(recorder, Info());
        GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();
        presenter.UseGpu(lost, old);
        using VideoFrame white = Flat(pool, 235);
        for (int i = 0; i < 3; i++)
        {
            presenter.Present(white);
            presenter.Update();
        }

        //Act - its upload memory goes with the device, and the frames are still waiting in the recorder
        CodeBrix.GraphicsCore.WebGpu.Native.WebGpu.DeviceDestroy(device.Device);
        if (disposed)
        {
            presenter.Dispose();
        }
        else
        {
            presenter.UseGpu(graphics, recorder);
            presenter.Draw(window.Canvas, Everything, VideoStretch.Fill);
            HandOver(graphics, recorder);
        }

        old.Dispose();
        lost.Dispose();
        device.Dispose();

        //Assert
        if (!disposed)
        {
            Middle(graphics, window).Should().Be((byte)255);
            presenter.Present(white);
            presenter.Update();
        }

        presenter.Dispose();
    });

    [Fact]
    public void Composing_on_another_thread_is_refused_until_the_recorder_is_handed_over_again() => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();
        presenter.UseGpu(graphics, recorder);
        using VideoFrame white = Flat(pool, 235);
        presenter.Present(white);
        presenter.Update();

        //Act
        presenter.Present(white);
        Exception refused = OnAnotherThread(() => presenter.Update());
        presenter.UseGpu(graphics, recorder);
        presenter.Present(white);
        Exception allowed = OnAnotherThread(() => presenter.Update());

        //Assert
        (refused is InvalidOperationException).Should().BeTrue();
        refused.Message.Should().Contain("one thread");
        (allowed == null).Should().BeTrue();
    });

    [Fact]
    public void A_recorder_needs_a_context_and_a_context_a_recorder() => OnDevice(graphics =>
    {
        //Arrange
        using SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();

        //Act
        Action noContext = () => presenter.UseGpu(null, recorder);
        Action noRecorder = () => presenter.UseGpu(graphics, null);

        //Assert
        noContext.Should().Throw<ArgumentNullException>();
        noRecorder.Should().Throw<ArgumentNullException>();
    });

    private static SKRect Everything => SKRect.Create(Size, Size);

    private static SKImageInfo Info() => new SKImageInfo(Size, Size, SKColorType.Bgra8888, SKAlphaType.Premul);

    private static VideoFrame Flat(PinnedFrameBufferPool pool, byte luma) =>
        TestFrames.CreateFlat(pool, Size, Size, luma, 128, 128, TestFrames.Bt709Limited);

    private static void HandOver(SKGraphiteContext graphics, SKGraphiteRecorder recorder)
    {
        using SKGraphiteRecording recording = recorder.Snap();
        graphics.InsertRecording(recording).Should().Be(SKGraphiteInsertStatus.Success);
        graphics.Submit();
    }

    private static SKPicture Record(GraphicsCoreVideoPresenter presenter)
    {
        using SKPictureRecorder pictures = new SKPictureRecorder();
        presenter.Draw(pictures.BeginRecording(Everything), Everything, VideoStretch.Fill);
        return pictures.EndRecording();
    }

    private static unsafe SKGraphiteContext Context(WebGpuDevice device)
    {
        using SKGraphiteDawnBackendContext backend = new SKGraphiteDawnBackendContext
        {
            WgpuInstance = (IntPtr)device.Instance.Handle,
            WgpuDevice = (IntPtr)device.Device.Handle,
            WgpuQueue = (IntPtr)device.Queue.Handle,
        };
        return SKGraphiteContext.CreateDawn(backend);
    }

    private static byte Middle(SKGraphiteContext graphics, SKSurface window) =>
        HeadlessGraphicsContext.ReadPixels(graphics, window, Size, Size)[((Size / 2 * Size) + (Size / 2)) * 4];

    private static byte Red(SKImage image)
    {
        using SKPixmap map = image.PeekPixels();
        return map.GetPixelColor(Size / 2, Size / 2).Red;
    }

    private static Exception OnAnotherThread(Action action)
    {
        Exception thrown = null;
        Thread thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                thrown = exception;
            }
        });
        thread.Start();
        thread.Join();
        return thrown;
    }

    private static void OnDevice(Action<SKGraphiteContext> test)
    {
        Assert.SkipUnless(
            HeadlessGraphicsContext.IsAvailable,
            "No headless graphics context: " + HeadlessGraphicsContext.UnavailableReason);
        HeadlessGraphicsContext.Run(test);
    }
}
