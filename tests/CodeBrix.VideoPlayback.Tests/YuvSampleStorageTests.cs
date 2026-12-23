using System;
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
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    public void Two_byte_storage_joins_every_plane_read_and_nothing_else(bool alpha, int planes)
    {
        //Arrange & Act
        string source = YuvShaderSource.Build(LutInterpolation.Tetrahedral, alpha, YuvSampleStorage.TwoByteChannels);

        //Assert
        (source.Split("joinBytes(").Length - 2).Should().Be(planes);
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

    [Fact]
    public void An_unknown_storage_is_refused()
    {
        //Arrange
        Action build = () => YuvShaderSource.Build(false, (YuvSampleStorage)9);

        //Act & Assert
        build.Should().Throw<ArgumentOutOfRangeException>();
    }
}
