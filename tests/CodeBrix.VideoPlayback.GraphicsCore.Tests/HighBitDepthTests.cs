using System;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.GraphicsCore.WebGpu.Native;
using CodeBrix.VideoPlayback.Color;
using CodeBrix.VideoPlayback.Color.Luts;
using CodeBrix.VideoPlayback.Decoding;
using CodeBrix.VideoPlayback.Frames;
using CodeBrix.VideoPlayback.GraphicsCore.Internal;
using CodeBrix.VideoPlayback.Rendering;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.GraphicsCore.Tests;

/// <summary>
/// Checks that 10- and 12-bit pictures, whose samples travel to the shader as two bytes each, come out as the
/// core converter's picture.
/// </summary>
public class HighBitDepthTests
{
    private const int Width = 64;
    private const int Height = 32;

    private readonly ITestOutputHelper output;

    /// <summary>Creates the fixture.</summary>
    /// <param name="output">Where the measurements are written.</param>
    public HighBitDepthTests(ITestOutputHelper output) => this.output = output;

    [Theory]
    [InlineData(VideoPixelLayout.I420, 10, false)]
    [InlineData(VideoPixelLayout.I420, 12, false)]
    [InlineData(VideoPixelLayout.I422, 10, false)]
    [InlineData(VideoPixelLayout.I444, 10, false)]
    [InlineData(VideoPixelLayout.Gray, 10, false)]
    [InlineData(VideoPixelLayout.I420, 10, true)]
    [InlineData(VideoPixelLayout.I420, 12, true)]
    [InlineData(VideoPixelLayout.I422, 10, true)]
    [InlineData(VideoPixelLayout.I444, 10, true)]
    [InlineData(VideoPixelLayout.Gray, 10, true)]
    public void A_high_bit_depth_picture_agrees_with_the_core_converter(
        VideoPixelLayout layout,
        int bitDepth,
        bool onDevice)
    {
        //Arrange
        if (onDevice) RequireGraphics();
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFrame frame = CreatePattern(pool, layout, bitDepth);
        byte[] expected = new byte[Width * Height * 4];
        VideoFrameConverter.ToBgra32(frame, expected, Width * 4);
        byte[] actual = null;

        //Act
        if (onDevice)
        {
            HeadlessGraphicsContext.Run(graphics =>
            {
                using GraphicsCoreVideoPresenter presenter =
                    new GraphicsCoreVideoPresenter(graphics) { RenderPath = VideoRenderPath.GpuNoFallback };
                presenter.Present(frame);
                presenter.Update();
                using SKImage composed = presenter.CaptureComposedFrame();
                actual = Pixels(composed);
            });
        }
        else
        {
            using YuvSurfaceRenderer renderer = new YuvSurfaceRenderer();
            using SKSurface surface =
                SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            renderer.Render(frame, surface, null, null, 0, default);
            using SKImage composed = surface.Snapshot();
            actual = Pixels(composed);
        }

        //Assert
        int worst = 0;
        for (int i = 0; i < expected.Length; i++) worst = Math.Max(worst, Math.Abs(expected[i] - actual[i]));
        output.WriteLine($"{layout} {bitDepth}-bit, device {onDevice}: worst channel difference {worst}.");
        worst.Should().BeLessThanOrEqualTo(3);
    }

    [Theory]
    [InlineData(VideoPixelLayout.I420, 10)]
    [InlineData(VideoPixelLayout.I420, 12)]
    [InlineData(VideoPixelLayout.I422, 10)]
    public unsafe void Chroma_is_right_on_an_adapter_that_blends_eight_bit_texels_in_eight_bits(VideoPixelLayout layout, int bitDepth)
    {
        //Arrange - the platform's software adapter
        WebGpuDeviceOptions options = new WebGpuDeviceOptions { RenderPath = WebGpuRenderPath.Cpu, Label = "software adapter" };
        bool made = WebGpuDevice.TryCreate(options, out WebGpuDevice device, out string reason);
        Assert.SkipUnless(made, "No software adapter: " + reason);
        using (device)
        {
            using SKGraphiteDawnBackendContext backend = new SKGraphiteDawnBackendContext
            {
                WgpuInstance = (IntPtr)device.Instance.Handle,
                WgpuDevice = (IntPtr)device.Device.Handle,
                WgpuQueue = (IntPtr)device.Queue.Handle,
            };
            using SKGraphiteContext graphics = SKGraphiteContext.CreateDawn(backend);
            using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
            using VideoFrame frame = CreatePattern(pool, layout, bitDepth);
            byte[] expected = new byte[Width * Height * 4];
            VideoFrameConverter.ToBgra32(frame, expected, Width * 4);

            //Act
            byte[] actual;
            using (GraphicsCoreVideoPresenter presenter =
                new GraphicsCoreVideoPresenter(graphics) { RenderPath = VideoRenderPath.GpuNoFallback })
            {
                presenter.Present(frame);
                presenter.Update();
                using SKImage composed = presenter.CaptureComposedFrame();
                actual = Pixels(composed);
            }

            //Assert
            int worst = 0;
            for (int i = 0; i < expected.Length; i++) worst = Math.Max(worst, Math.Abs(expected[i] - actual[i]));
            output.WriteLine($"{layout} {bitDepth}-bit, software adapter: worst channel difference {worst}.");
            worst.Should().BeLessThanOrEqualTo(3);
        }
    }

    [Fact]
    public void Every_shader_variant_compiles_for_two_byte_samples()
    {
        foreach (bool alpha in new[] { false, true })
        {
            //Arrange
            string[] sources =
            {
                YuvShaderSource.Build(alpha, YuvSampleStorage.TwoByteChannels),
                YuvShaderSource.Build(LutInterpolation.Tetrahedral, alpha, YuvSampleStorage.TwoByteChannels),
                YuvShaderSource.Build(LutInterpolation.Trilinear, alpha, YuvSampleStorage.TwoByteChannels),
            };

            foreach (string source in sources)
            {
                //Act
                using SKRuntimeEffect effect = SKRuntimeEffect.CreateShader(source, out string errors);

                //Assert
                (effect != null).Should().BeTrue(errors ?? string.Empty);
            }
        }
    }

    private static void RequireGraphics() =>
        Assert.SkipUnless(
            HeadlessGraphicsContext.IsAvailable,
            "No headless graphics context: " + HeadlessGraphicsContext.UnavailableReason);

    private static byte[] Pixels(SKImage image)
    {
        byte[] pixels = new byte[Width * Height * 4];
        using SKPixmap map = image.PeekPixels();
        for (int row = 0; row < Height; row++)
        {
            map.GetPixelSpan().Slice(row * map.RowBytes, Width * 4).CopyTo(pixels.AsSpan(row * Width * 4));
        }

        return pixels;
    }

    private static VideoFrame CreatePattern(PinnedFrameBufferPool pool, VideoPixelLayout layout, int bitDepth)
    {
        VideoFrameBuffer buffer = pool.Rent(new VideoFrameBufferDescriptor(Width, Height, layout, bitDepth));
        int scale = 1 << (bitDepth - 8);

        // The low byte changes with every sample, so a shader that lost it would be seen at once.
        Fill(buffer.Y, (x, y) => (16 * scale) + (((x * 37) + (y * 53)) % (219 * scale)));
        Fill(buffer.U, (x, y) => (16 * scale) + (((x * 29) + (y * 17)) % (224 * scale)));
        Fill(buffer.V, (x, y) => (16 * scale) + (((x * 13) + (y * 41)) % (224 * scale)));

        return VideoFrame.Create(
            buffer,
            new VideoFrameInfo(
                Width, Height, Width, Height, layout, bitDepth, TimeSpan.Zero, 0, 0, true, TestFrames.Bt709Limited, null),
            pool);
    }

    private static unsafe void Fill(VideoFramePlane plane, Func<int, int, int> sample)
    {
        if (plane.IsEmpty) return;

        for (int y = 0; y < plane.Height; y++)
        {
            ushort* row = (ushort*)((byte*)plane.Data + ((long)y * plane.Stride));
            for (int x = 0; x < plane.Width; x++) row[x] = (ushort)sample(x, y);
        }
    }
}
