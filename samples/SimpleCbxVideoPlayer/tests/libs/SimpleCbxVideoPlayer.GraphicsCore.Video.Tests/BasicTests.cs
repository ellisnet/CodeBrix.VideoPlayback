using SilverAssertions;
using Xunit;

namespace SimpleCbxVideoPlayer.GraphicsCore.Video.Tests;

public class BasicTests
{
    [Fact]
    public void can_run_tests()
    {
        //Arrange
        var isRunning = true;

        //Assert
        isRunning.Should().Be(true);
    }
}
