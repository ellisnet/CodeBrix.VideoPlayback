using System;
using System.Text.RegularExpressions;
using CodeBrix.VideoPlayback.Color.Luts;
using CodeBrix.VideoPlayback.Rendering;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.Tests;

/// <summary>Checks the shader source built for samples stored as two bytes.</summary>
public class YuvSampleStorageTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Single_channel_storage_is_exactly_the_source_there_always_was(bool alpha)
    {
        YuvShaderSource.Build(alpha, YuvSampleStorage.SingleChannel).Should().Be(YuvShaderSource.Build(alpha));
        YuvShaderSource.Build(LutInterpolation.Trilinear, alpha, YuvSampleStorage.SingleChannel)
            .Should().Be(YuvShaderSource.Build(LutInterpolation.Trilinear, alpha));
    }

    [Theory]
    [InlineData(false, 9)]
    [InlineData(true, 10)]
    public void Two_byte_storage_joins_every_plane_read_and_nothing_else(bool alpha, int joins)
    {
        // One join for luma, four for each chroma plane, one for alpha.
        //Arrange & Act
        string source = YuvShaderSource.Build(LutInterpolation.Tetrahedral, alpha, YuvSampleStorage.TwoByteChannels);

        //Assert
        (source.Split("joinBytes(").Length - 2).Should().Be(joins);
        source.Should().Contain("joinBytes(yPlane.eval(coordinate))");
        source.Should().Contain("uPlaneJoined(chroma)").And.Contain("vPlaneJoined(chroma)");
        source.Contains("joinBytes(aPlane.eval(coordinate))").Should().Be(alpha);
        source.Should().NotContain("Plane.eval(coordinate).r");
        source.Should().NotContain("Plane.eval(chroma).r");
        source.Should().NotContain("joinBytes(lookupTable");
    }

    [Fact]
    public void The_two_bytes_are_joined_with_full_precision_and_no_tiny_factor()
    {
        // Reduced-precision graphics processors (OpenGL ES on phones and tablets) flush a factor of 1/65535 to zero and
        // draw solid green; desktop ones do not, so only the text can be checked here.
        //Arrange & Act
        string source = YuvShaderSource.Build(false, YuvSampleStorage.TwoByteChannels);

        //Assert
        source.Should().Contain("float low = texel.r;");
        source.Should().Contain("float high = texel.g;");
        source.Should().NotContain("1.0 / 65535.0");
        source.Should().NotContain("float(texel.");
    }

    [Theory]
    [InlineData("uPlane")]
    [InlineData("vPlane")]
    public void Chroma_is_blended_with_full_precision_after_the_join(string plane)
    {
        // The same rule as above for the functions that blend chroma: every joined sample goes into a float variable
        // before it is blended, and nothing is a half.
        //Arrange & Act
        string source = YuvShaderSource.Build(false, YuvSampleStorage.TwoByteChannels);
        int start = source.IndexOf($"float {plane}Joined(float2 at) {{", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        string function = source.Substring(start, source.IndexOf("\n}", start, StringComparison.Ordinal) - start);

        //Assert
        int fetches = Regex.Count(function, @"\.eval\(");
        fetches.Should().Be(4);
        Regex.Count(function, $@"float \w+ = joinBytes\({plane}\.eval\(").Should().Be(fetches);
        function.Should().Contain("float2 cell = ").And.Contain("float2 blend = ").And.Contain("float2 centre = ");
        function.Should().NotContain("half");
        function.Should().NotContain(" / ");
    }

    [Fact]
    public void An_unknown_storage_is_refused()
    {
        //Arrange
        Action build = () => YuvShaderSource.Build(false, (YuvSampleStorage)9);

        //Act & Assert
        build.Should().Throw<ArgumentOutOfRangeException>();
    }
}
