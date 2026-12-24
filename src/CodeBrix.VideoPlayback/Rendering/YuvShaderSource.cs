using System;
using CodeBrix.VideoPlayback.Color.Luts;

namespace CodeBrix.VideoPlayback.Rendering;

/// <summary>
/// The one shader the graphics path runs: three planes in, one colour-managed pixel out, with the whole
/// effect chain folded into a single lookup.
/// </summary>
/// <remarks>
/// <para>
/// <b>What this class hands back is TEXT.</b> The text is written in SkSL, the shading language Skia
/// compiles, because that is the dialect every presenter in this family feeds to a runtime effect. That
/// makes the source content, not a dependency: this package references no drawing library, names no drawing
/// type, and never compiles anything. A presenter takes the string, compiles it with whatever library it is
/// built on, and binds the children named below. Keeping the text here rather than in a presenter package is
/// what stops every presenter from carrying its own copy of the one thing that IS the colour arithmetic.
/// </para>
/// <para>
/// THREE variants are built from the same body: one that stops at the colour conversion, and one for each
/// way of reading the resultant lookup table between its nodes. Building separate shaders rather than
/// binding an identity table to the plain one saves a texture sample per pixel in the common case, and
/// building one PER INTERPOLATION rather than branching on a uniform keeps the fetch count of each variant
/// down to what that variant actually needs - two for trilinear, four for tetrahedral - instead of the
/// larger of the two. The chain changes rarely and the shaders are cached, so compiling one more costs
/// nothing that is ever measured.
/// </para>
/// <para>
/// <b>The lookup atlas.</b> SkSL has no three-dimensional sampler, so the resultant table is laid out as a
/// two-dimensional strip: <c>n</c> tiles of <c>n</c> by <c>n</c> side by side, tile <c>b</c> holding the
/// slice for that blue index, with red running across a tile and green down it. Interpolation in red and
/// green comes free from the sampler; the shader interpolates between two tiles itself for blue. Clamping
/// the input to 0 to 1 before scaling by <c>n - 1</c> is what keeps a sample inside its own tile, so no tile
/// ever bleeds into its neighbour.
/// </para>
/// <para>
/// <b>Chroma siting.</b> A luma coordinate maps to a chroma coordinate one of three ways per axis: straight
/// through when the axis is not subsampled; snapped to the covering chroma texel's centre when the chroma
/// sample sits ON the luma sample; and simply halved when it sits BETWEEN two, which makes the sampler's own
/// linear filter produce the three-to-one blend the specification asks for. Halving is right because a pixel
/// centre at <c>x + 0.5</c> becomes <c>x / 2 + 0.25</c>, a quarter of a chroma texel from the near centre -
/// exactly the weights 3/4 and 1/4. For samples stored as two bytes
/// (<see cref="YuvSampleStorage.TwoByteChannels" />) the shader makes the same blend with fetches of its own,
/// because the sampler would blend the bytes before they are joined.
/// </para>
/// </remarks>
public static class YuvShaderSource
{
    /// <summary>The uniforms and helper both variants share.</summary>
    private const string Preamble = @"uniform shader yPlane;
uniform shader uPlane;
uniform shader vPlane;
uniform float2 chromaShift;
uniform float2 chromaCosited;
uniform float planeMaximum;
uniform float3 sampleOffsets;
uniform float3 redRow;
uniform float3 greenRow;
uniform float3 blueRow;
";

    /// <summary>The lookup-table uniforms, shared by both lookup variants.</summary>
    private const string LookupUniforms = @"uniform shader lookupTable;
uniform float lookupSize;
";

    /// <summary>
    /// The TRILINEAR atlas read: two fetches, and the sampler's own filter does red and green.
    /// </summary>
    /// <remarks>
    /// The atlas is bound with a LINEAR filter for this variant, so a fetch part way across a tile already
    /// comes back blended in red and green; only blue needs mixing, because that axis crosses whole tiles.
    /// Clamping to 0 to 1 before scaling by <c>n - 1</c> keeps a fetch inside its own tile, so no tile ever
    /// bleeds into its neighbour. This is what a graphics card's texture unit does natively and it is the
    /// cheapest correct read there is.
    /// </remarks>
    private const string TrilinearLookup = @"
float3 sampleLookupTable(float3 colour) {
    float nodes = lookupSize;
    float3 position = clamp(colour, 0.0, 1.0) * (nodes - 1.0);
    float lowerBlue = floor(position.b);
    float upperBlue = min(lowerBlue + 1.0, nodes - 1.0);
    float blueFraction = position.b - lowerBlue;
    float2 within = float2(position.r + 0.5, position.g + 0.5);
    float3 lower = float3(lookupTable.eval(float2((lowerBlue * nodes) + within.x, within.y)).rgb);
    float3 upper = float3(lookupTable.eval(float2((upperBlue * nodes) + within.x, within.y)).rgb);
    return mix(lower, upper, blueFraction);
}
";

    /// <summary>
    /// The TETRAHEDRAL atlas read: four exact node fetches and the wedge the colour falls in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The cell the colour lands in is split into six tetrahedra around its black-to-white diagonal. Which
    /// one the colour is in is decided by the ORDER of the three fractional parts, and the answer is the
    /// cell's black corner plus three steps taken in that order - so four corners are read, never eight, and
    /// every weight is non-negative and they sum to one. It is what colour-grading tools and FFmpeg's
    /// <c>lut3d</c> filter do, and it holds the neutral axis exactly.
    /// </para>
    /// <para>
    /// The atlas is bound with a NEAREST filter for this variant, because these fetches must be the node
    /// values themselves and not a blend of them. Every coordinate is a texel centre - an integer plus a
    /// half - which is what makes the fetch exact.
    /// </para>
    /// </remarks>
    private const string TetrahedralLookup = @"
float3 lookupNode(float red, float green, float blue) {
    return float3(lookupTable.eval(float2((blue * lookupSize) + red + 0.5, green + 0.5)).rgb);
}

float3 sampleLookupTable(float3 colour) {
    float nodes = lookupSize;
    float3 position = clamp(colour, 0.0, 1.0) * (nodes - 1.0);
    float3 origin = min(floor(position), nodes - 2.0);
    float3 fraction = position - origin;

    float3 black = lookupNode(origin.r, origin.g, origin.b);
    float3 white = lookupNode(origin.r + 1.0, origin.g + 1.0, origin.b + 1.0);

    float3 first;
    float3 second;
    float firstWeight;
    float secondWeight;
    float thirdWeight;

    if (fraction.r > fraction.g) {
        if (fraction.g > fraction.b) {
            first = lookupNode(origin.r + 1.0, origin.g, origin.b);
            second = lookupNode(origin.r + 1.0, origin.g + 1.0, origin.b);
            firstWeight = fraction.r; secondWeight = fraction.g; thirdWeight = fraction.b;
        } else if (fraction.r > fraction.b) {
            first = lookupNode(origin.r + 1.0, origin.g, origin.b);
            second = lookupNode(origin.r + 1.0, origin.g, origin.b + 1.0);
            firstWeight = fraction.r; secondWeight = fraction.b; thirdWeight = fraction.g;
        } else {
            first = lookupNode(origin.r, origin.g, origin.b + 1.0);
            second = lookupNode(origin.r + 1.0, origin.g, origin.b + 1.0);
            firstWeight = fraction.b; secondWeight = fraction.r; thirdWeight = fraction.g;
        }
    } else {
        if (fraction.b > fraction.g) {
            first = lookupNode(origin.r, origin.g, origin.b + 1.0);
            second = lookupNode(origin.r, origin.g + 1.0, origin.b + 1.0);
            firstWeight = fraction.b; secondWeight = fraction.g; thirdWeight = fraction.r;
        } else if (fraction.b > fraction.r) {
            first = lookupNode(origin.r, origin.g + 1.0, origin.b);
            second = lookupNode(origin.r, origin.g + 1.0, origin.b + 1.0);
            firstWeight = fraction.g; secondWeight = fraction.b; thirdWeight = fraction.r;
        } else {
            first = lookupNode(origin.r, origin.g + 1.0, origin.b);
            second = lookupNode(origin.r + 1.0, origin.g + 1.0, origin.b);
            firstWeight = fraction.g; secondWeight = fraction.r; thirdWeight = fraction.b;
        }
    }

    return black
        + (firstWeight * (first - black))
        + (secondWeight * (second - first))
        + (thirdWeight * (white - second));
}
";

    /// <summary>The colour conversion itself, identical in both variants.</summary>
    private const string Body = @"
float2 chromaCoordinate(float2 lumaCoordinate) {
    float2 snapped = floor(floor(lumaCoordinate) * 0.5) + 0.5;
    float2 halfway = lumaCoordinate * 0.5;
    float2 subsampled = mix(halfway, snapped, chromaCosited);
    return mix(lumaCoordinate, subsampled, chromaShift);
}

half4 main(float2 coordinate) {
    float2 chroma = chromaCoordinate(coordinate);
    float3 samples = float3(
        yPlane.eval(coordinate).r,
        uPlane.eval(chroma).r,
        vPlane.eval(chroma).r) * planeMaximum;
    float3 centred = samples - sampleOffsets;
    float3 colour = clamp(
        float3(dot(redRow, centred), dot(greenRow, centred), dot(blueRow, centred)) * (1.0 / 255.0),
        0.0,
        1.0);
";

    private const string PlainTail = @"    return half4(half3(colour), 1.0);
}
";

    private const string LookupTail = @"    colour = clamp(sampleLookupTable(colour), 0.0, 1.0);
    return half4(half3(colour), 1.0);
}
";

    /// <summary>The alpha-plane uniforms, shared by both alpha variants.</summary>
    private const string AlphaUniforms = @"uniform shader aPlane;
uniform float alphaScale;
uniform float alphaPremultiplied;
";

    /// <summary>The end of an alpha variant: opacity from the alpha plane, colour premultiplied by it.</summary>
    private const string AlphaPlainTail = @"    float opacity = clamp(aPlane.eval(coordinate).r * alphaScale, 0.0, 1.0);
    return half4(half3(colour * mix(opacity, 1.0, alphaPremultiplied)), half(opacity));
}
";

    /// <summary>The end of an alpha variant that reads the lookup table first.</summary>
    private const string AlphaLookupTail = @"    colour = clamp(sampleLookupTable(colour), 0.0, 1.0);
    float opacity = clamp(aPlane.eval(coordinate).r * alphaScale, 0.0, 1.0);
    return half4(half3(colour * mix(opacity, 1.0, alphaPremultiplied)), half(opacity));
}
";

    /// <summary>The reads of a plane that is never filtered, as they are spelled in the source.</summary>
    private static readonly string[] ExactReads =
    {
        "yPlane.eval(coordinate)",
        "aPlane.eval(coordinate)",
    };

    /// <summary>The planes that are read between their samples.</summary>
    private static readonly string[] BlendedPlanes = { ChromaBlueChild, ChromaRedChild };

    /// <summary>Where the functions of the two-byte storage go: after the uniforms, before their first use.</summary>
    private const string BodyStart = "\nfloat2 chromaCoordinate(";

    /// <summary>Joins a sample's two bytes into what a 16-bit single-channel texture would have returned.</summary>
    /// <remarks>
    /// On OpenGL ES a <c>half</c> is <c>mediump</c>, which phone and tablet graphics processors really do compute in
    /// 16 bits, and <c>float(texel.r) * 255.0</c> is still <c>mediump</c>: a conversion and a literal do not raise the
    /// precision. A factor as small as 1/65535 is then flushed to zero and the picture is solid green. So the bytes go
    /// into <c>float</c> variables first, which does raise it, and no factor is too small for 16 bits.
    /// </remarks>
    private const string JoinBytes = @"float joinBytes(half4 texel) {
    float low = texel.r;
    float high = texel.g;
    return (low * (255.0 / 65535.0)) + (high * (65280.0 / 65535.0));
}
";

    /// <summary>
    /// The name of the child the alpha plane is bound to, in the alpha variants. The variant also takes two
    /// uniforms: <c>alphaScale</c>, which turns the plane's normalised sample into opacity (1 for an 8-bit
    /// plane in an 8-bit texture; 65535 / 1023 for a 10-bit plane in a 16-bit texture), and
    /// <c>alphaPremultiplied</c>, 1 when the colours are already premultiplied and 0 - the usual case - when
    /// they are straight.
    /// </summary>
    public const string AlphaChild = "aPlane";

    /// <summary>The name of the child the luma plane is bound to.</summary>
    public const string LumaChild = "yPlane";

    /// <summary>The name of the child the first chroma plane is bound to.</summary>
    public const string ChromaBlueChild = "uPlane";

    /// <summary>The name of the child the second chroma plane is bound to.</summary>
    public const string ChromaRedChild = "vPlane";

    /// <summary>The name of the child the resultant lookup atlas is bound to.</summary>
    public const string LookupChild = "lookupTable";

    /// <summary>Builds the shader source for the variant that stops at the colour conversion.</summary>
    /// <returns>SkSL source, ready for a runtime-effect compiler.</returns>
    public static string Build() => Preamble + Body + PlainTail;

    /// <summary>Builds the shader source for a variant that reads the resultant lookup table.</summary>
    /// <param name="interpolation">How the table is read between its nodes.</param>
    /// <returns>SkSL source, ready for a runtime-effect compiler.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The interpolation is not one this shader knows.</exception>
    public static string Build(LutInterpolation interpolation)
    {
        string lookup = interpolation switch
        {
            LutInterpolation.Tetrahedral => TetrahedralLookup,
            LutInterpolation.Trilinear => TrilinearLookup,
            _ => throw new ArgumentOutOfRangeException(
                nameof(interpolation),
                interpolation,
                "The colour shader reads a lookup table tetrahedrally or trilinearly."),
        };

        return Preamble + LookupUniforms + lookup + Body + LookupTail;
    }

    /// <summary>
    /// Builds the shader source for the plain variant, with or without an alpha plane.
    /// </summary>
    /// <param name="withAlpha">
    /// True for the variant that reads <see cref="AlphaChild" /> and returns PREMULTIPLIED colour with real
    /// opacity; false for exactly what <see cref="Build()" /> returns.
    /// </param>
    /// <returns>The SkSL source.</returns>
    public static string Build(bool withAlpha) =>
        withAlpha ? Preamble + AlphaUniforms + Body + AlphaPlainTail : Build();

    /// <summary>
    /// Builds the shader source for a lookup-table variant, with or without an alpha plane.
    /// </summary>
    /// <param name="interpolation">How the lookup table is read between its nodes.</param>
    /// <param name="withAlpha">
    /// True for the variant that also reads <see cref="AlphaChild" /> and returns PREMULTIPLIED colour; false
    /// for exactly what <see cref="Build(LutInterpolation)" /> returns.
    /// </param>
    /// <returns>The SkSL source.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="interpolation" /> is not a known mode.</exception>
    public static string Build(LutInterpolation interpolation, bool withAlpha)
    {
        if (!withAlpha) return Build(interpolation);

        string withoutAlpha = Build(interpolation);
        string head = withoutAlpha.Substring(0, withoutAlpha.Length - LookupTail.Length);
        return Preamble + AlphaUniforms + head.Substring(Preamble.Length) + AlphaLookupTail;
    }

    /// <summary>
    /// Builds the shader source for the plain variant, for planes stored the way the presenter's graphics
    /// library can hold them.
    /// </summary>
    /// <param name="withAlpha">True for the variant that reads <see cref="AlphaChild" />.</param>
    /// <param name="storage">How the plane samples are stored in the textures the shader reads.</param>
    /// <returns>
    /// The SkSL source: for <see cref="YuvSampleStorage.SingleChannel" />, exactly what
    /// <see cref="Build(bool)" /> returns.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="storage" /> is not a known storage.</exception>
    public static string Build(bool withAlpha, YuvSampleStorage storage) =>
        ForStorage(Build(withAlpha), storage);

    /// <summary>
    /// Builds the shader source for a lookup-table variant, for planes stored the way the presenter's graphics
    /// library can hold them.
    /// </summary>
    /// <param name="interpolation">How the lookup table is read between its nodes.</param>
    /// <param name="withAlpha">True for the variant that also reads <see cref="AlphaChild" />.</param>
    /// <param name="storage">How the plane samples are stored in the textures the shader reads.</param>
    /// <returns>
    /// The SkSL source: for <see cref="YuvSampleStorage.SingleChannel" />, exactly what
    /// <see cref="Build(LutInterpolation, bool)" /> returns.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="interpolation" /> is not a known mode, or <paramref name="storage" /> is not a known
    /// storage.
    /// </exception>
    public static string Build(LutInterpolation interpolation, bool withAlpha, YuvSampleStorage storage) =>
        ForStorage(Build(interpolation, withAlpha), storage);

    /// <summary>Whether a variant needs the atlas bound with a smoothing filter.</summary>
    /// <param name="interpolation">How the table is read between its nodes.</param>
    /// <returns>
    /// True when the sampler's own filter does part of the work - trilinear - and false when the shader
    /// fetches node values itself and a filter would corrupt them.
    /// </returns>
    public static bool NeedsFilteredAtlas(LutInterpolation interpolation) =>
        interpolation == LutInterpolation.Trilinear;

    // Reads one two-byte plane between its samples: the bytes of each texel are joined FIRST and the samples blended
    // after. The sampler's own filter would blend the bytes, one at a time, and the high byte of a 10-bit sample is
    // only 0 to 3: a device that blends 8-bit texels in 8 bits rounds that away. An axis whose chroma sits on the luma
    // samples lands on texel centres and needs no second fetch.
    //
    // It keeps the reduced-precision rule of JoinBytes. The position, the weights, every joined sample and every blend
    // are float variables of their own, so nothing but the texel itself is ever a half (a half coordinate could not
    // even tell the texels of a wide plane apart), and the only factors are the weights, which are quarters.
    private static string JoinedRead(string plane) => $@"
float {plane}Joined(float2 at) {{
    float2 cell = floor(at - 0.5);
    float2 blend = at - 0.5 - cell;
    float2 centre = cell + 0.5;
    float value = joinBytes({plane}.eval(centre));
    if (blend.x > 0.0) {{
        float right = joinBytes({plane}.eval(centre + float2(1.0, 0.0)));
        value = mix(value, right, blend.x);
    }}
    if (blend.y > 0.0) {{
        float below = joinBytes({plane}.eval(centre + float2(0.0, 1.0)));
        if (blend.x > 0.0) {{
            float belowRight = joinBytes({plane}.eval(centre + float2(1.0, 1.0)));
            below = mix(below, belowRight, blend.x);
        }}
        value = mix(value, below, blend.y);
    }}
    return value;
}}
";

    // Every plane read in the shader is one of those spelled out above, so the two-byte source is the single-channel
    // source with each read replaced. The atlas is not a plane and is left alone.
    private static string ForStorage(string source, YuvSampleStorage storage)
    {
        switch (storage)
        {
            case YuvSampleStorage.SingleChannel:
                return source;

            case YuvSampleStorage.TwoByteChannels:
                string joined = source;
                foreach (string read in ExactReads)
                {
                    joined = joined.Replace(read + ".r", "joinBytes(" + read + ")", StringComparison.Ordinal);
                }

                string functions = string.Empty;
                foreach (string plane in BlendedPlanes)
                {
                    joined = joined.Replace(plane + ".eval(chroma).r", plane + "Joined(chroma)", StringComparison.Ordinal);
                    functions += JoinedRead(plane);
                }

                return JoinBytes + joined.Replace(BodyStart, functions + BodyStart, StringComparison.Ordinal);

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(storage),
                    storage,
                    "A plane sample is stored in a single channel or in two byte channels.");
        }
    }
}
