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
            "-vf", "scale='round(iw*if(between(sar,1/4,4),sar,1))':ih,setsar=1",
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

public sealed class TrimArgumentsTests
{
    [Fact]
    public void Trim_seeks_to_the_start_keeps_end_minus_start_and_reencodes_an_mp4_with_h264_and_aac()
    {
        var arguments = FFmpegArguments.For(
            new TrimParameters(TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(4), Container.Mp4),
            "/work/input",
            "/work/output.mp4");

        arguments.Should().Equal(
            "-hide_banner", "-nostdin", "-v", "error",
            "-protocol_whitelist", "file",
            "-ss", "1.5",
            "-i", "/work/input",
            "-t", "2.5",
            "-map", "0:v:0", "-map", "0:a:0?",
            "-c:v", "libx264", "-preset", "medium", "-crf", "23",
            "-c:a", "aac",
            "-movflags", "+faststart",
            "-y", "/work/output.mp4");
    }

    [Theory]
    [InlineData(Container.Mov, "libx264", "aac")]
    [InlineData(Container.Mkv, "libx264", "aac")]
    [InlineData(Container.Avi, "libx264", "libmp3lame")]
    [InlineData(Container.Webm, "libvpx-vp9", "libopus")]
    public void Trim_reencodes_with_codecs_the_videos_container_can_hold(
        Container container, string videoCodec, string audioCodec)
    {
        var arguments = FFmpegArguments.For(
            new TrimParameters(TimeSpan.Zero, TimeSpan.FromSeconds(1), container), "in", "out");

        arguments.SkipWhile(a => a != "-c:v").ElementAt(1).Should().Be(videoCodec);
        arguments.SkipWhile(a => a != "-c:a").ElementAt(1).Should().Be(audioCodec);
        arguments.Should().NotContain("-movflags", "only MP4 is laid out for progressive download");
    }

    [Fact]
    public void Trim_to_webm_uses_constant_quality_vp9_at_a_practical_speed()
    {
        var arguments = FFmpegArguments.For(
            new TrimParameters(TimeSpan.Zero, TimeSpan.FromSeconds(1), Container.Webm), "in", "out.webm");

        arguments.Should().ContainInConsecutiveOrder("-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0");
        arguments.Should().ContainInConsecutiveOrder("-deadline", "good", "-cpu-used", "4");
    }

    [Fact]
    public void Trim_length_is_written_in_seconds_with_a_decimal_point_whatever_the_current_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var arguments = FFmpegArguments.For(
                new TrimParameters(TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(61_500), Container.Mp4),
                "in",
                "out.mp4");

            arguments.Should().ContainInConsecutiveOrder("-ss", "0.25");
            arguments.Should().ContainInConsecutiveOrder("-t", "61.25");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(Container.Mp4, "mp4", "video/mp4")]
    [InlineData(Container.Mov, "mov", "video/quicktime")]
    [InlineData(Container.Webm, "webm", "video/webm")]
    [InlineData(Container.Mkv, "mkv", "video/x-matroska")]
    [InlineData(Container.Avi, "avi", "video/x-msvideo")]
    public void Trim_output_is_a_video_in_the_videos_container(Container container, string extension, string contentType)
    {
        var format = OutputFormat.For(new TrimParameters(TimeSpan.Zero, TimeSpan.FromSeconds(1), container));

        format.Should().Be(new OutputFormat(OutputMediaType.Video, extension, contentType));
    }
}

public sealed class ConvertArgumentsTests
{
    [Fact]
    public void Convert_to_mp4_reencodes_the_whole_video_with_h264_and_aac_laid_out_for_progressive_download()
    {
        var arguments = FFmpegArguments.For(new ConvertParameters(Container.Mp4), "/work/input", "/work/output.mp4");

        arguments.Should().Equal(
            "-hide_banner", "-nostdin", "-v", "error",
            "-protocol_whitelist", "file",
            "-i", "/work/input",
            "-map", "0:v:0", "-map", "0:a:0?",
            "-c:v", "libx264", "-preset", "medium", "-crf", "23",
            "-c:a", "aac",
            "-movflags", "+faststart",
            "-y", "/work/output.mp4");
    }

    [Fact]
    public void Convert_to_webm_reencodes_the_whole_video_with_constant_quality_vp9_and_opus()
    {
        var arguments = FFmpegArguments.For(new ConvertParameters(Container.Webm), "/work/input", "/work/output.webm");

        arguments.Should().Equal(
            "-hide_banner", "-nostdin", "-v", "error",
            "-protocol_whitelist", "file",
            "-i", "/work/input",
            "-map", "0:v:0", "-map", "0:a:0?",
            "-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0",
            "-deadline", "good", "-cpu-used", "4", "-row-mt", "1",
            "-c:a", "libopus",
            "-y", "/work/output.webm");
    }

    [Theory]
    [InlineData(Container.Mp4, "mp4", "video/mp4")]
    [InlineData(Container.Webm, "webm", "video/webm")]
    public void Convert_output_is_a_video_in_the_target_container(Container target, string extension, string contentType)
    {
        var format = OutputFormat.For(new ConvertParameters(target));

        format.Should().Be(new OutputFormat(OutputMediaType.Video, extension, contentType));
    }
}

public sealed class ResizeArgumentsTests
{
    [Fact]
    public void Resize_scales_the_whole_video_to_the_width_and_height_and_reencodes_in_the_videos_container()
    {
        var arguments = FFmpegArguments.For(
            new ResizeParameters(Width: 640, Height: 360, Container.Mp4), "/work/input", "/work/output.mp4");

        arguments.Should().Equal(
            "-hide_banner", "-nostdin", "-v", "error",
            "-protocol_whitelist", "file",
            "-i", "/work/input",
            "-map", "0:v:0", "-map", "0:a:0?",
            "-vf", "scale=640:360,setsar=sar='if(lte(abs(sar-1)*w,2),1,sar)':max=10000",
            "-c:v", "libx264", "-preset", "medium", "-crf", "23",
            "-c:a", "aac",
            "-movflags", "+faststart",
            "-y", "/work/output.mp4");
    }

    [Fact]
    public void Resize_of_a_webm_reencodes_with_vp9_and_opus()
    {
        var arguments = FFmpegArguments.For(new ResizeParameters(854, 480, Container.Webm), "in", "out.webm");

        arguments.Should().ContainInConsecutiveOrder("-vf", "scale=854:480,setsar=sar='if(lte(abs(sar-1)*w,2),1,sar)':max=10000");
        arguments.Should().ContainInConsecutiveOrder("-c:v", "libvpx-vp9");
        arguments.Should().ContainInConsecutiveOrder("-c:a", "libopus");
    }

    [Fact]
    public void Resize_dimensions_are_written_without_grouping_separators_whatever_the_current_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var arguments = FFmpegArguments.For(new ResizeParameters(3840, 2160, Container.Mp4), "in", "out.mp4");

            arguments.Should().ContainInConsecutiveOrder("-vf", "scale=3840:2160,setsar=sar='if(lte(abs(sar-1)*w,2),1,sar)':max=10000");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(Container.Mp4, "mp4", "video/mp4")]
    [InlineData(Container.Webm, "webm", "video/webm")]
    [InlineData(Container.Mov, "mov", "video/quicktime")]
    public void Resize_output_is_a_video_in_the_videos_container(Container container, string extension, string contentType)
    {
        var format = OutputFormat.For(new ResizeParameters(640, 360, container));

        format.Should().Be(new OutputFormat(OutputMediaType.Video, extension, contentType));
    }
}

public sealed class AudioExtractionArgumentsTests
{
    [Fact]
    public void Audio_extraction_drops_the_picture_and_encodes_the_first_audio_stream_as_192_kbps_mp3()
    {
        var arguments = FFmpegArguments.For(new AudioExtractionParameters(), "/work/input", "/work/output.mp3");

        arguments.Should().Equal(
            "-hide_banner", "-nostdin", "-v", "error",
            "-protocol_whitelist", "file",
            "-i", "/work/input",
            "-map", "0:a:0",
            "-vn",
            "-c:a", "libmp3lame", "-b:a", "192k",
            "-y", "/work/output.mp3");
    }

    [Fact]
    public void Audio_extraction_output_is_mp3_audio()
    {
        var format = OutputFormat.For(new AudioExtractionParameters());

        format.Should().Be(new OutputFormat(OutputMediaType.Audio, "mp3", "audio/mpeg"));
    }
}

public sealed class CompressArgumentsTests
{
    [Fact]
    public void Compress_reencodes_the_whole_video_as_a_playable_mp4_with_h264_at_the_crf_and_preset_and_aac()
    {
        var arguments = FFmpegArguments.For(
            new CompressParameters(Crf: 28, EncodingPreset.Slow), "/work/input", "/work/output.mp4");

        arguments.Should().Equal(
            "-hide_banner", "-nostdin", "-v", "error",
            "-protocol_whitelist", "file",
            "-i", "/work/input",
            "-map", "0:v:0", "-map", "0:a:0?",
            "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
            "-pix_fmt", "yuv420p",
            "-c:v", "libx264", "-preset", "slow", "-crf", "28",
            "-c:a", "aac",
            "-movflags", "+faststart",
            "-y", "/work/output.mp4");
    }

    [Theory]
    [InlineData(EncodingPreset.Ultrafast, "ultrafast")]
    [InlineData(EncodingPreset.Superfast, "superfast")]
    [InlineData(EncodingPreset.Veryfast, "veryfast")]
    [InlineData(EncodingPreset.Faster, "faster")]
    [InlineData(EncodingPreset.Fast, "fast")]
    [InlineData(EncodingPreset.Medium, "medium")]
    [InlineData(EncodingPreset.Slow, "slow")]
    [InlineData(EncodingPreset.Slower, "slower")]
    [InlineData(EncodingPreset.Veryslow, "veryslow")]
    public void Compress_preset_is_written_as_its_x264_name(EncodingPreset preset, string expected)
    {
        var arguments = FFmpegArguments.For(new CompressParameters(23, preset), "in", "out.mp4");

        arguments.Should().ContainInConsecutiveOrder("-preset", expected);
    }

    [Theory]
    [InlineData(18, "18")]
    [InlineData(35, "35")]
    public void Compress_crf_is_written_as_a_plain_integer(int crf, string expected)
    {
        var arguments = FFmpegArguments.For(new CompressParameters(crf, EncodingPreset.Medium), "in", "out.mp4");

        arguments.Should().ContainInConsecutiveOrder("-crf", expected);
    }

    [Fact]
    public void Compress_output_is_an_mp4_video()
    {
        var format = OutputFormat.For(new CompressParameters(23, EncodingPreset.Medium));

        format.Should().Be(new OutputFormat(OutputMediaType.Video, "mp4", "video/mp4"));
    }
}
