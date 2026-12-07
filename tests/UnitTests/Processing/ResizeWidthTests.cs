using VideoProcessor.Api.Features.Processing.ResizeVideo;

namespace VideoProcessor.UnitTests.Processing;

public sealed class ResizeWidthTests
{
    [Theory]
    [InlineData(1920, 1080, 720, 1280)] // 16:9
    [InlineData(640, 480, 360, 480)] // 4:3
    [InlineData(1080, 1920, 1440, 810)] // portrait
    [InlineData(854, 480, 360, 640)] // 640.5 rounds to the nearest even width
    [InlineData(333, 480, 360, 250)] // 249.75 rounds up to an even width
    [InlineData(1000, 2160, 1080, 500)] // already even
    public void Width_follows_the_aspect_ratio_rounded_to_an_even_number(
        int videoWidth, int videoHeight, int targetHeight, int expected)
    {
        ResizeWidth.For(videoWidth, videoHeight, targetHeight).Should().Be(expected);
    }

    [Fact]
    public void A_very_narrow_video_is_never_scaled_below_two_pixels_wide()
    {
        ResizeWidth.For(videoWidth: 4, videoHeight: 2160, targetHeight: 360).Should().Be(2);
    }
}
