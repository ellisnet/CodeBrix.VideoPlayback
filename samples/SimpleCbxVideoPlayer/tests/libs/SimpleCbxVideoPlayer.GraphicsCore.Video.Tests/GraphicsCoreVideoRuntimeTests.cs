using CodeBrix.VideoPlayback.Decoding;
using SilverAssertions;
using SimpleCbxVideoPlayer.GraphicsCore.Video;
using Xunit;

namespace SimpleCbxVideoPlayer.GraphicsCore.Video.Tests;

public class GraphicsCoreVideoRuntimeTests
{
    [Fact]
    public void Initialize_registers_the_av1_decoder_and_says_so()
    {
        //Act
        var initialized = GraphicsCoreVideoRuntime.Initialize();
        var again = GraphicsCoreVideoRuntime.Initialize();

        //Assert
        initialized.Should().BeTrue();
        again.Should().BeTrue();
        GraphicsCoreVideoRuntime.ErrorMessage.Should().Be(string.Empty);
        GraphicsCoreVideoRuntime.Summary.Should().Contain("dav1d");
        VideoDecoders.IsCodecSupported(VideoCodecIds.Av1).Should().BeTrue();
    }
}
