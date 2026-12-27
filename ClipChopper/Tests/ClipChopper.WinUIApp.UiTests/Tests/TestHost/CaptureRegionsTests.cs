using System.Drawing;
using ClipChopper.WinUIApp.UiTests.Driver;
using Xunit;

namespace ClipChopper.WinUIApp.UiTests.Tests.TestHost;

public sealed class CaptureRegionsTests
{
    public CaptureRegionsTests()
    {
    }

    [Theory]
    [InlineData(96u, 150)]
    [InlineData(120u, 187)]
    [InlineData(144u, 225)]
    public void ScalesLogicalPixelsAtTheDisplayDpi(uint dpi, int expectedWidth)
    {
        Assert.Equal(expectedWidth, CaptureRegions.Scale(150, dpi));
    }

    [Fact]
    public void LocatesTrackSamplesAndThumbAt150PercentScale()
    {
        const uint dpi = 144;
        var bounds = new Rectangle(100, 40, 225, 30);

        var seekPoint = CaptureRegions.SeekTrack(bounds, startRatio: 0.4);
        var volumePoint = CaptureRegions.VolumeTrack(bounds, dpi);
        var thumbCenter = CaptureRegions.VolumeThumbCenter(bounds, volumeRatio: 0.25, dpi);

        Assert.Equal(new Point(145, 55), seekPoint);
        Assert.Equal(new Point(313, 55), volumePoint);
        Assert.Equal(163.75, thumbCenter);
    }
}
