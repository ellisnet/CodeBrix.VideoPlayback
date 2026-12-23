using System;
using CodeBrix.VideoPlayback.Color;
using CodeBrix.VideoPlayback.Color.Luts;
using CodeBrix.VideoPlayback.Decoding;
using CodeBrix.VideoPlayback.Effects;
using CodeBrix.VideoPlayback.Frames;
using CodeBrix.VideoPlayback.Rendering;
using CodeBrix.VideoPlayback.Skia.Internal;
using SilverAssertions;
using SkiaSharp;
using Xunit;

namespace CodeBrix.VideoPlayback.Skia.Tests;

/// <summary>
/// Checks that 10- and 12-bit pictures, whose samples travel to the shader as two bytes each, come out as the
/// core converter's picture.
/// </summary>
/// <remarks>
/// A graphics context with no 16-bit single-channel texture makes SkiaSharp convert such a plane to 8 bits on the
/// processor, and a 10-bit sample in a 16-bit word then keeps only its top two bits: slow, and visibly the
/// wrong colours. These tests fail if the planes ever go up that way again.
/// </remarks>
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
                using SkiaVideoPresenter presenter =
                    new SkiaVideoPresenter(graphics) { RenderPath = VideoRenderPath.GpuNoFallback };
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
        for (int i = 0; i < expected.Length; i++)
        {
            worst = Math.Max(worst, Math.Abs(expected[i] - actual[i]));
        }

        output.WriteLine(
            $"{layout} {bitDepth}-bit, device {onDevice}: worst {worst}, mean {Mean(expected, actual):0.0000}");
        worst.Should().BeLessThanOrEqualTo(3);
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

    [Theory]
    [InlineData(10, LutInterpolation.Tetrahedral)]
    [InlineData(10, LutInterpolation.Trilinear)]
    [InlineData(12, LutInterpolation.Tetrahedral)]
    public void A_graded_high_bit_depth_picture_is_the_same_on_both_paths(int bitDepth, LutInterpolation interpolation)
    {
        //Arrange
        RequireGraphics();
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFrame frame = CreatePattern(pool, VideoPixelLayout.I420, bitDepth);
        byte[] cpu = null;
        byte[] gpu = null;

        //Act
        HeadlessGraphicsContext.Run(graphics =>
        {
            cpu = Compose(
                new SkiaVideoPresenter { RenderPath = VideoRenderPath.Cpu, AllowEffectsOnCpu = true },
                frame,
                interpolation);
            gpu = Compose(
                new SkiaVideoPresenter(graphics) { RenderPath = VideoRenderPath.GpuNoFallback },
                frame,
                interpolation);
        });

        //Assert
        int worst = 0;
        for (int i = 0; i < cpu.Length; i++)
        {
            worst = Math.Max(worst, Math.Abs(cpu[i] - gpu[i]));
        }

        output.WriteLine($"graded {bitDepth}-bit {interpolation}: worst {worst}, mean {Mean(cpu, gpu):0.0000}");
        worst.Should().BeLessThanOrEqualTo(3);
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(12, false)]
    [InlineData(10, true)]
    public void A_transparent_high_bit_depth_picture_is_the_same_on_both_paths(int bitDepth, bool graded)
    {
        //Arrange
        RequireGraphics();
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFrame frame = CreatePattern(pool, VideoPixelLayout.I420, bitDepth);
        VideoFrame alpha = CreatePattern(pool, VideoPixelLayout.Gray, bitDepth);
        int max = (1 << bitDepth) - 1;
        Fill(alpha.Y, (x, y) => ((x * 131) + (y * 77)) % (max + 1));
        frame.AttachAlpha(alpha);
        byte[] cpu = null;
        byte[] gpu = null;

        //Act
        HeadlessGraphicsContext.Run(graphics =>
        {
            cpu = Compose(
                new SkiaVideoPresenter { RenderPath = VideoRenderPath.Cpu, AllowEffectsOnCpu = true },
                frame,
                LutInterpolation.Tetrahedral,
                graded);
            gpu = Compose(
                new SkiaVideoPresenter(graphics) { RenderPath = VideoRenderPath.GpuNoFallback },
                frame,
                LutInterpolation.Tetrahedral,
                graded);
        });

        //Assert
        int worst = 0;
        for (int i = 0; i < cpu.Length; i++)
        {
            worst = Math.Max(worst, Math.Abs(cpu[i] - gpu[i]));
        }

        output.WriteLine($"alpha {bitDepth}-bit graded {graded}: worst {worst}, mean {Mean(cpu, gpu):0.0000}");
        worst.Should().BeLessThanOrEqualTo(3);
    }

    private static byte[] Compose(
        SkiaVideoPresenter presenter,
        VideoFrame frame,
        LutInterpolation interpolation,
        bool graded = true)
    {
        using (presenter)
        {
            presenter.EffectInterpolation = interpolation;
            if (graded) presenter.Effects.Add(new ColourMix());
            presenter.Present(frame);
            presenter.Update();
            using SKImage image = presenter.CaptureComposedFrame();
            return Pixels(image);
        }
    }

    private sealed class ColourMix : IVideoFrameEffect
    {
        public string Name => "colour mix";

        public void Compose(EffectComposer composer) =>
            composer.Apply((ref float r, ref float g, ref float b) =>
            {
                r = 1f - r;
                g *= 0.5f;
                b = (b + r) / 2f;
            });
    }

    private static double Mean(byte[] a, byte[] b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / a.Length;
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
