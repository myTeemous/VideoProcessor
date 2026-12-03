using System.Globalization;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Operations;

namespace VideoProcessor.UnitTests.Operations;

public sealed class FFmpegArgumentsTests
{
    [Fact]
    public void Thumbnail_seeks_to_the_timestamp_and_writes_one_jpeg_frame_reading_only_local_files()
    {
        var arguments = FFmpegArguments.For(
            new ThumbnailParameters(TimeSpan.FromSeconds(1.5)), "/work/input", "/work/output.jpg");

        arguments.Should().Equal(
            "-hide_banner", "-nostdin", "-v", "error",
            "-protocol_whitelist", "file",
            "-ss", "1.5",
            "-i", "/work/input",
            "-frames:v", "1",
            "-q:v", "2",
            "-update", "1",
            "-y", "/work/output.jpg");
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(2_000, "2")]
    [InlineData(61_250, "61.25")]
    public void Thumbnail_timestamp_is_written_in_seconds(int milliseconds, string expected)
    {
        var arguments = FFmpegArguments.For(
            new ThumbnailParameters(TimeSpan.FromMilliseconds(milliseconds)), "in", "out.jpg");

        arguments.SkipWhile(a => a != "-ss").ElementAt(1).Should().Be(expected);
    }

    [Fact]
    public void Thumbnail_timestamp_uses_a_decimal_point_whatever_the_current_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var arguments = FFmpegArguments.For(
                new ThumbnailParameters(TimeSpan.FromSeconds(1.5)), "in", "out.jpg");

            arguments.Should().Contain("1.5");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Thumbnail_output_is_a_jpeg_image()
    {
        var format = OutputFormat.For(new ThumbnailParameters(TimeSpan.Zero));

        format.Should().Be(new OutputFormat(OutputMediaType.Image, "jpg", "image/jpeg"));
    }
}
