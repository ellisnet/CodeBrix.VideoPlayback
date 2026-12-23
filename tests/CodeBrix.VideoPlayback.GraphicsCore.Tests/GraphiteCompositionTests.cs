using System;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.VideoPlayback.Frames;
using CodeBrix.VideoPlayback.GraphicsCore.Composition;
using CodeBrix.VideoPlayback.GraphicsCore.Internal;
using CodeBrix.VideoPlayback.Rendering;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.GraphicsCore.Tests;

/// <summary>
/// Checks what is particular to Graphite: work is recorded and must be handed over, a recorder draws only
/// images it can find on the device, and the application draws with a recorder of its own.
/// </summary>
public class GraphiteCompositionTests
{
    private const int Size = 32;

    [Theory]
    [InlineData(VideoRenderPath.GpuNoFallback)]
    [InlineData(VideoRenderPath.Cpu)]
    public void Draw_reaches_a_canvas_of_the_applications_own_recorder_on_either_path(VideoRenderPath path)
    {
        RequireGraphics();
        HeadlessGraphicsContext.Run(graphics =>
        {
            //Arrange
            using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
            using GraphicsCoreVideoPresenter presenter =
                new GraphicsCoreVideoPresenter(graphics) { RenderPath = path };

            foreach (byte luma in new byte[] { 235, 16, 235 })
            {
                using VideoFrame frame = TestFrames.CreateFlat(pool, Size, Size, luma, 128, 128, TestFrames.Bt709Limited);
                presenter.Present(frame);

                //Act
                byte[] pixels = DrawInto(graphics, presenter);

                //Assert
                Middle(pixels).Should().Be(luma == 235 ? (byte)255 : (byte)0);
            }
        });
    }

    [Fact]
    public void A_picture_drawn_but_not_submitted_is_not_changed_by_the_next_frame()
    {
        RequireGraphics();
        HeadlessGraphicsContext.Run(graphics =>
        {
            //Arrange
            using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
            using GraphicsCoreVideoPresenter presenter =
                new GraphicsCoreVideoPresenter(graphics);
            using VideoFrame white = TestFrames.CreateFlat(pool, Size, Size, 235, 128, 128, TestFrames.Bt709Limited);
            using VideoFrame black = TestFrames.CreateFlat(pool, Size, Size, 16, 128, 128, TestFrames.Bt709Limited);
            using SKGraphiteRecorder recorder = graphics.CreateRecorder();
            using SKSurface window = SKSurface.Create(recorder, Info());

            //Act - the application's recording of the white frame is handed over after the black one is composed
            presenter.Present(white);
            presenter.Draw(window.Canvas, new SKRect(0, 0, Size, Size), VideoStretch.Fill);
            using SKGraphiteRecording recording = recorder.Snap();
            presenter.Present(black);
            presenter.Update();
            graphics.InsertRecording(recording).Should().Be(SKGraphiteInsertStatus.Success);

            //Assert
            Middle(HeadlessGraphicsContext.ReadPixels(graphics, window, Size, Size)).Should().Be((byte)255);
        });
    }

    [Fact]
    public void CurrentImage_on_the_device_can_be_drawn_and_mixed_with_Draw()
    {
        RequireGraphics();
        HeadlessGraphicsContext.Run(graphics =>
        {
            //Arrange
            using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
            using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter(graphics);
            using SKGraphiteRecorder recorder = graphics.CreateRecorder();
            using SKSurface window = SKSurface.Create(recorder, Info());

            foreach (byte luma in new byte[] { 235, 16, 235 })
            {
                using VideoFrame frame = TestFrames.CreateFlat(pool, Size, Size, luma, 128, 128, TestFrames.Bt709Limited);
                presenter.Present(frame);
                presenter.Draw(window.Canvas, new SKRect(0, 0, Size, Size), VideoStretch.Fill);
                window.Canvas.Clear(SKColors.Green);

                //Act
                window.Canvas.DrawImage(presenter.CurrentImage, 0f, 0f, SKSamplingOptions.Default);
                using SKGraphiteRecording recording = recorder.Snap();
                graphics.InsertRecording(recording).Should().Be(SKGraphiteInsertStatus.Success);

                //Assert
                Middle(HeadlessGraphicsContext.ReadPixels(graphics, window, Size, Size))
                    .Should().Be(luma == 235 ? (byte)255 : (byte)0);
            }
        });
    }

    [Fact]
    public void A_context_supplied_while_paused_moves_the_picture_that_is_on_screen()
    {
        RequireGraphics();
        HeadlessGraphicsContext.Run(graphics =>
        {
            //Arrange
            using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
            using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter();
            using VideoFrame white = TestFrames.CreateFlat(pool, Size, Size, 235, 128, 128, TestFrames.Bt709Limited);
            presenter.Present(white);
            presenter.Update();

            //Act
            presenter.UseGpu(graphics);
            byte[] onDevice = DrawInto(graphics, presenter);
            VideoRenderBackend first = presenter.ActiveRenderPath;
            presenter.UseGpu(null);
            using SKSurface host = SKSurface.Create(Info());
            presenter.Draw(host.Canvas, new SKRect(0, 0, Size, Size), VideoStretch.Fill);

            //Assert
            Middle(onDevice).Should().Be((byte)255);
            first.Should().Be(VideoRenderBackend.Gpu);
            presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Cpu);
            using SKPixmap map = host.PeekPixels();
            map.GetPixelColor(Size / 2, Size / 2).Red.Should().Be((byte)255);
        });
    }

    [Fact]
    public void A_layer_can_draw_a_host_memory_image_over_the_video()
    {
        RequireGraphics();
        HeadlessGraphicsContext.Run(graphics =>
        {
            //Arrange
            using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
            using GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter(graphics);
            using VideoFrame white = TestFrames.CreateFlat(pool, Size, Size, 235, 128, 128, TestFrames.Bt709Limited);
            using SKBitmap bitmap = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Premul));
            bitmap.Erase(SKColors.Red);
            using SKImage logo = SKImage.FromBitmap(bitmap);
            presenter.Layers.Add(new ImageLayer(logo));

            //Act
            presenter.Present(white);
            presenter.Update();
            using SKImage composed = presenter.CaptureComposedFrame();

            //Assert
            using SKPixmap map = composed.PeekPixels();
            map.GetPixelColor(4, 4).Should().Be(SKColors.Red);
            map.GetPixelColor(20, 20).Red.Should().Be((byte)255);
            map.GetPixelColor(20, 20).Green.Should().Be((byte)255);
        });
    }

    [Fact]
    public void The_overlay_cache_uploads_an_image_once_and_never_holds_more_than_its_capacity()
    {
        RequireGraphics();
        HeadlessGraphicsContext.Run(graphics =>
        {
            //Arrange
            using SKGraphiteRecorder recorder = graphics.CreateRecorder();
            using OverlayImageCache cache = new OverlayImageCache();
            using SKBitmap bitmap = new SKBitmap(new SKImageInfo(4, 4, SKColorType.Bgra8888, SKAlphaType.Premul));

            //Act
            using SKImage same = SKImage.FromPixelCopy(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes);
            using SKImage first = cache.FindOrCreate(recorder, same, false);
            using SKImage second = cache.FindOrCreate(recorder, same, false);
            int afterTheSameImageTwice = cache.Count;
            int most = 0;
            for (int i = 0; i < OverlayImageCache.Capacity * 3; i++)
            {
                using SKImage another = SKImage.FromPixelCopy(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes);
                using SKImage uploaded = cache.FindOrCreate(recorder, another, false);
                (uploaded != null).Should().BeTrue();
                most = Math.Max(most, cache.Count);
            }

            //Assert
            afterTheSameImageTwice.Should().Be(1);
            most.Should().Be(OverlayImageCache.Capacity);
        });
    }

    private static void RequireGraphics() =>
        Assert.SkipUnless(
            HeadlessGraphicsContext.IsAvailable,
            "No headless graphics context: " + HeadlessGraphicsContext.UnavailableReason);

    private static SKImageInfo Info() => new SKImageInfo(Size, Size, SKColorType.Bgra8888, SKAlphaType.Premul);

    private static byte Middle(byte[] pixels) => pixels[((Size / 2 * Size) + (Size / 2)) * 4];

    private static byte[] DrawInto(SKGraphiteContext graphics, GraphicsCoreVideoPresenter presenter)
    {
        using SKGraphiteRecorder recorder = graphics.CreateRecorder();
        using SKSurface window = SKSurface.Create(recorder, Info());
        window.Canvas.Clear(SKColors.Green);
        presenter.Draw(window.Canvas, new SKRect(0, 0, Size, Size), VideoStretch.Fill);

        using SKGraphiteRecording recording = recorder.Snap();
        graphics.InsertRecording(recording).Should().Be(SKGraphiteInsertStatus.Success);
        return HeadlessGraphicsContext.ReadPixels(graphics, window, Size, Size);
    }

    private sealed class ImageLayer : IVideoLayer
    {
        private readonly SKImage image;

        internal ImageLayer(SKImage image) => this.image = image;

        public void Draw(SKCanvas canvas, VideoCompositionContext context) => canvas.DrawImage(image, 0f, 0f, SKSamplingOptions.Default);
    }
}
