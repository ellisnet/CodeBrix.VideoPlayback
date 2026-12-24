using System;
using System.Collections.Generic;
using CodeBrix.VideoPlayback.Color.Luts;
using CodeBrix.VideoPlayback.Decoding;
using CodeBrix.VideoPlayback.Frames;
using CodeBrix.VideoPlayback.Rendering;
using CodeBrix.GraphicsCore.Skia;

namespace CodeBrix.VideoPlayback.GraphicsCore.Internal;

/// <summary>
/// Draws one decoded frame onto a surface with the colour shader: three planes in, colour-converted and
/// effect-graded pixels out, in a single pass.
/// </summary>
/// <remarks>
/// <para>
/// It works with or without a Graphite recorder. WITH one, the planes are uploaded as textures and the shader
/// runs on the device - the shipping arrangement. WITHOUT one, the planes stay host images and the shader runs
/// on the raster backend, which is slower than the core's vector converter and is therefore never a render
/// path - but it IS the same shader, the same uniforms and the same bindings, which makes it exactly what a
/// test needs on a machine with no graphics device.
/// </para>
/// <para>
/// <b>High bit depths.</b> Graphite on WebGPU has no 16-bit single-channel texture, so a plane of 16-bit
/// samples is laid out as a two-channel 8-bit one - the same bytes, uploaded as they are - and the shader joins
/// the two bytes again (<see cref="YuvSampleStorage.TwoByteChannels" />).
/// </para>
/// <para>The compiled shaders are cached, so a steady stream of frames compiles nothing.</para>
/// </remarks>
internal sealed class YuvSurfaceRenderer : IDisposable
{
    private static readonly SKSamplingOptions LumaSampling =
        new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);

    private static readonly SKSamplingOptions SmoothSampling =
        new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);

    private static readonly SKSamplingOptions ExactSampling =
        new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);

    private readonly List<SKImage> images = new List<SKImage>(6);

    private readonly Dictionary<(bool Lookup, LutInterpolation Interpolation, bool Alpha, YuvSampleStorage Storage), SKRuntimeEffect>
        effects = new Dictionary<(bool, LutInterpolation, bool, YuvSampleStorage), SKRuntimeEffect>();

    private SKImage uploadedAtlasSource;
    private SKImage uploadedAtlas;

    /// <summary>
    /// How often the atlas has been uploaded. An upload is part of a recording, and is lost with one that never reaches the
    /// device: whoever drops a recording compares this and calls <see cref="ReleaseUploads" />.
    /// </summary>
    internal int AtlasUploads { get; private set; }

    /// <summary>Draws a frame onto a surface.</summary>
    /// <param name="frame">The frame to draw.</param>
    /// <param name="surface">The surface to draw onto, which must be the frame's coded size.</param>
    /// <param name="recorder">
    /// The recorder the surface was made on, which the planes are uploaded through, or null to run on the raster
    /// backend with host images. The work is only recorded: the caller snaps and inserts the recording.
    /// </param>
    /// <param name="lookupAtlas">The composed effect atlas, or null when there is no effect chain.</param>
    /// <param name="lookupSize">The number of nodes a side of the atlas, ignored when there is no atlas.</param>
    /// <param name="interpolation">
    /// How the atlas is read between its nodes, ignored when there is no atlas. Each way has its own
    /// compiled shader and its own atlas filter.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="frame" /> or <paramref name="surface" /> is null.</exception>
    /// <exception cref="CodeBrix.VideoPlayback.VideoPlaybackException">
    /// A shader would not compile, a plane would not upload, or the backend refused the shader.
    /// </exception>
    internal void Render(
        VideoFrame frame,
        SKSurface surface,
        SKGraphiteRecorder recorder,
        SKImage lookupAtlas,
        int lookupSize,
        LutInterpolation interpolation)
    {
        if (frame == null) throw new ArgumentNullException(nameof(frame));
        if (surface == null) throw new ArgumentNullException(nameof(surface));

        images.Clear();

        try
        {
            bool monochrome = frame.Layout == VideoPixelLayout.Gray || frame.U.IsEmpty || frame.V.IsEmpty;
            VideoColorInfo resolved = frame.Color.Resolve(frame.Height);
            YuvShaderUniforms numbers =
                YuvShaderUniforms.Create(resolved, frame.BitDepth, frame.Layout, monochrome);

            SKImage luma = PreparePlane(frame.Y, "luma", recorder);
            SKImage blueChroma = monochrome ? luma : PreparePlane(frame.U, "first chroma", recorder);
            SKImage redChroma = monochrome ? luma : PreparePlane(frame.V, "second chroma", recorder);

            bool useLookup = lookupAtlas != null;
            bool withAlpha = frame.HasAlpha;
            YuvSampleStorage storage =
                frame.Y.BytesPerSample >= 2 ? YuvSampleStorage.TwoByteChannels : YuvSampleStorage.SingleChannel;
            SKRuntimeEffect effect = EnsureEffect(useLookup, interpolation, withAlpha, storage);
            SKImage atlas = useLookup ? PrepareAtlas(lookupAtlas, recorder) : null;

            // The alpha plane samples exactly like the luma plane: one texel per pixel, never filtered.
            SKImage alphaPlane = withAlpha ? PreparePlane(frame.A, "alpha", recorder) : null;

            // Two-byte chroma is blended in the shader, from the texels themselves.
            SKSamplingOptions chromaSampling =
                storage == YuvSampleStorage.TwoByteChannels ? ExactSampling : SmoothSampling;

            using SKShader lumaShader =
                luma.ToRawShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, LumaSampling);
            using SKShader blueShader =
                blueChroma.ToRawShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, chromaSampling);
            using SKShader redShader =
                redChroma.ToRawShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, chromaSampling);
            // The trilinear variant LEANS ON the sampler's filter; the tetrahedral one fetches node values
            // and a filter would blend them into something that is not a node at all.
            using SKShader lookupShader = useLookup
                ? atlas.ToRawShader(
                    SKShaderTileMode.Clamp,
                    SKShaderTileMode.Clamp,
                    YuvShaderSource.NeedsFilteredAtlas(interpolation) ? SmoothSampling : ExactSampling)
                : null;

            using SKShader alphaShader = withAlpha
                ? alphaPlane.ToRawShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, LumaSampling)
                : null;

            using SKRuntimeEffectUniforms uniforms = new SKRuntimeEffectUniforms(effect);
            uniforms.Add("chromaShift", new[] { numbers.ChromaShiftX, numbers.ChromaShiftY });
            uniforms.Add("chromaCosited", new[] { numbers.ChromaCositedX, numbers.ChromaCositedY });
            uniforms.Add("planeMaximum", numbers.PlaneMaximum);
            uniforms.Add("sampleOffsets", new[] { numbers.LumaOffset, numbers.ChromaOffset, numbers.ChromaOffset });
            uniforms.Add("redRow", numbers.RedRow);
            uniforms.Add("greenRow", numbers.GreenRow);
            uniforms.Add("blueRow", numbers.BlueRow);
            if (useLookup) uniforms.Add("lookupSize", (float)lookupSize);
            if (withAlpha)
            {
                uniforms.Add("alphaScale", frame.A.BytesPerSample >= 2 ? 65535f / frame.MaxSampleValue : 1f);
                uniforms.Add("alphaPremultiplied", frame.IsAlphaPremultiplied ? 1f : 0f);
            }

            using SKRuntimeEffectChildren children = new SKRuntimeEffectChildren(effect);
            children.Add(YuvShaderSource.LumaChild, new SKRuntimeEffectChild(lumaShader));
            children.Add(YuvShaderSource.ChromaBlueChild, new SKRuntimeEffectChild(blueShader));
            children.Add(YuvShaderSource.ChromaRedChild, new SKRuntimeEffectChild(redShader));
            if (useLookup) children.Add(YuvShaderSource.LookupChild, new SKRuntimeEffectChild(lookupShader));
            if (withAlpha) children.Add(YuvShaderSource.AlphaChild, new SKRuntimeEffectChild(alphaShader));

            using SKShader shader = effect.ToShader(uniforms, children);
            if (shader == null)
            {
                throw new VideoPlaybackException(
                    "CodeBrix.GraphicsCore would not build the colour shader from its uniforms and planes. The graphics "
                    + "backend in use may not support runtime effects; set RenderPath to Cpu to use the "
                    + "processor path instead.");
            }

            using SKPaint paint = new SKPaint
            {
                Shader = shader,
                IsAntialias = false,
                BlendMode = SKBlendMode.Src,
            };

            surface.Canvas.DrawRect(SKRect.Create(0f, 0f, frame.Width, frame.Height), paint);
        }
        finally
        {
            for (int i = 0; i < images.Count; i++) images[i].Dispose();
            images.Clear();
        }
    }

    /// <summary>
    /// Lets go of what was uploaded, because the recorder it was uploaded through is going away or the recording that held
    /// the upload was dropped.
    /// </summary>
    internal void ReleaseUploads()
    {
        uploadedAtlas?.Dispose();
        uploadedAtlas = null;
        uploadedAtlasSource = null;
    }

    /// <summary>Releases the compiled shaders and the uploaded atlas.</summary>
    public void Dispose()
    {
        ReleaseUploads();
        foreach (SKRuntimeEffect effect in effects.Values) effect.Dispose();
        effects.Clear();
    }

    // The atlas changes only when the effect chain does, so it is uploaded once and not once a frame.
    private SKImage PrepareAtlas(SKImage atlas, SKGraphiteRecorder recorder)
    {
        if (recorder == null) return atlas;
        if (uploadedAtlas != null && ReferenceEquals(uploadedAtlasSource, atlas)) return uploadedAtlas;

        ReleaseUploads();
        uploadedAtlas = atlas.ToTextureImage(recorder)
            ?? throw new VideoPlaybackException(
                $"The graphics device would not accept the {atlas.Width}x{atlas.Height} lookup-table atlas as a "
                + "texture. Lower EffectLutSize, or set RenderPath to Cpu to use the processor path instead.");
        uploadedAtlasSource = atlas;
        AtlasUploads++;
        return uploadedAtlas;
    }

    private SKImage PreparePlane(in VideoFramePlane plane, string which, SKGraphiteRecorder recorder)
    {
        SKColorType type = plane.BytesPerSample >= 2 ? SKColorType.Rg88 : SKColorType.R8Unorm;
        SKImageInfo info = new SKImageInfo(plane.Width, plane.Height, type, SKAlphaType.Opaque);

        SKImage host;
        using (SKPixmap pixmap = new SKPixmap(info, plane.Data, plane.Stride))
        {
            // FromPixels BORROWS the memory rather than copying it: the samples the decoder wrote are read
            // exactly where they already are, which is the whole point of the pinned pool.
            host = SKImage.FromPixels(pixmap);
        }

        if (host == null)
        {
            throw new VideoPlaybackException(
                $"CodeBrix.GraphicsCore would not wrap this frame's {which} plane ({plane.Width}x{plane.Height}, "
                + $"{plane.BytesPerSample * 8}-bit samples, stride {plane.Stride}) as an image, so it cannot "
                + "be drawn. Set RenderPath to Cpu to use the processor path instead.");
        }

        images.Add(host);
        if (recorder == null) return host;

        SKImage texture = host.ToTextureImage(recorder);
        if (texture == null)
        {
            throw new VideoPlaybackException(
                $"The graphics device would not accept this frame's {which} plane as a texture "
                + $"({plane.Width}x{plane.Height}, {plane.BytesPerSample * 8}-bit samples). The picture may be "
                + "larger than the device's largest texture; set RenderPath to Cpu to use the processor path "
                + "instead.");
        }

        images.Add(texture);
        return texture;
    }

    private SKRuntimeEffect EnsureEffect(
        bool useLookup,
        LutInterpolation interpolation,
        bool withAlpha,
        YuvSampleStorage storage)
    {
        // The plain shader reads no table, so the interpolation is not part of what makes it different.
        (bool, LutInterpolation, bool, YuvSampleStorage) key =
            (useLookup, useLookup ? interpolation : LutInterpolation.Tetrahedral, withAlpha, storage);

        if (effects.TryGetValue(key, out SKRuntimeEffect known)) return known;

        string source = useLookup
            ? YuvShaderSource.Build(interpolation, withAlpha, storage)
            : YuvShaderSource.Build(withAlpha, storage);

        SKRuntimeEffect effect = SKRuntimeEffect.CreateShader(source, out string errors);
        if (effect == null)
        {
            throw new VideoPlaybackException(
                "CodeBrix.GraphicsCore would not compile the colour shader"
                + (useLookup
                    ? $" with its {interpolation.ToString().ToLowerInvariant()} lookup-table stage"
                    : string.Empty)
                + $": {errors}. Set RenderPath to Cpu to use the processor path instead.");
        }

        effects.Add(key, effect);
        return effect;
    }
}
