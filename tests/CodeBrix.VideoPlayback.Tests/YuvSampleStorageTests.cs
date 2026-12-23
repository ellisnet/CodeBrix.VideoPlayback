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
    public void An_unknown_storage_is_refused()
    {
        //Arrange
        Action build = () => YuvShaderSource.Build(false, (YuvSampleStorage)9);

        //Act & Assert
        build.Should().Throw<ArgumentOutOfRangeException>();
    }
}
