using System.Globalization;
using VideoProcessor.Core.Domain;

namespace VideoProcessor.Core.Operations;

/// <summary>
/// Maps an Operation's typed parameters to FFmpeg's argument list. A pure function: apart from the two paths, which the
/// Worker generates, every argument is a constant or is formatted from a typed parameter value, so nothing a User
/// typed ever reaches FFmpeg as text.
/// </summary>
public static class FFmpegArguments
{
    public static IReadOnlyList<string> For(OperationParameters parameters, string inputPath, string outputPath) =>
        parameters switch
        {
            ThumbnailParameters thumbnail =>
            [
                .. Input(inputPath, seekTo: thumbnail.Timestamp),
                // Image viewers ignore a JPEG's pixel aspect ratio: write square pixels at the size the Video displays at.
                "-vf", DisplaySize,
                "-frames:v", "1",
                "-q:v", "2",
                // Write a single image, not an image sequence.
                "-update", "1",
                "-y", outputPath,
            ],
            TrimParameters trim =>
            [
                // Seeking on the input while re-encoding is frame-accurate: FFmpeg decodes from the keyframe before
                // the start and drops the frames before it.
                .. Input(inputPath, seekTo: trim.Start),
                "-t", Seconds(trim.End - trim.Start),
                .. FirstVideoAndAudio,
                .. Encoding(trim.Container),
                "-y", outputPath,
            ],
            ConvertParameters convert =>
            [
                .. Input(inputPath),
                .. FirstVideoAndAudio,
                .. Encoding(convert.Container),
                "-y", outputPath,
            ],
            ResizeParameters resize =>
            [
                .. Input(inputPath),
                .. FirstVideoAndAudio,
                "-vf", string.Create(CultureInfo.InvariantCulture, $"scale={resize.Width}:{resize.Height},{SquareUnlessDistorting}"),
                .. Encoding(resize.Container),
                "-y", outputPath,
            ],
            AudioExtractionParameters =>
            [
                .. Input(inputPath),
                // The first audio stream, required: without one FFmpeg fails rather than writing an empty file.
                "-map", "0:a:0",
                "-vn",
                "-c:a", "libmp3lame", "-b:a", "192k",
                "-y", outputPath,
            ],
            CompressParameters compress =>
            [
                .. Input(inputPath),
                .. FirstVideoAndAudio,
                // x264 refuses odd dimensions in 4:2:0, and browsers won't play 4:4:4 or 10-bit H.264: round the
                // size down to even (at most one pixel) and always write 8-bit 4:2:0.
                "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
                "-pix_fmt", "yuv420p",
                .. Mp4(H264(compress.Crf, compress.Preset)),
                "-y", outputPath,
            ],
            _ => throw new ArgumentOutOfRangeException(
                nameof(parameters), parameters.GetType().Name, "No FFmpeg mapping for this Operation."),
        };

    /// <summary>
    /// Scales to square pixels at the size <see cref="MediaMetadata"/> reports: like the probe, it ignores a pixel aspect
    /// ratio too far from square to be real.
    /// </summary>
    private static readonly string DisplaySize = string.Create(
        CultureInfo.InvariantCulture,
        $"scale='round(iw*if(between(sar,1/{MediaMetadata.MaxPixelStretch},{MediaMetadata.MaxPixelStretch}),sar,1))':ih,setsar=1");

    /// <summary>
    /// After a scale, which adjusts the pixel aspect ratio to keep the picture's shape: makes the pixels square if that
    /// moves the displayed width by no more than rounding it did (2 pixels). A bigger difference means the width was
    /// worked out from the stored pixels, as it was for Videos confirmed before their metadata allowed for pixel aspect
    /// ratio; keeping FFmpeg's ratio then keeps the picture undistorted.
    /// </summary>
    private const string SquareUnlessDistorting = "setsar=sar='if(lte(abs(sar-1)*w,2),1,sar)':max=10000";

    /// <summary>The codecs FFmpeg re-encodes with, chosen so the container can hold them.</summary>
    private static string[] Encoding(Container container) => container switch
    {
        Container.Mp4 => Mp4(DefaultH264),
        Container.Mov or Container.Mkv => [.. DefaultH264, "-c:a", "aac"],
        Container.Avi => [.. DefaultH264, "-c:a", "libmp3lame"],
        Container.Webm =>
        [
            // Constant quality: a CRF with no bitrate target.
            "-c:v", "libvpx-vp9", "-crf", "32", "-b:v", "0",
            // libvpx's defaults are its slowest settings; these trade a little compression for far shorter Jobs.
            "-deadline", "good", "-cpu-used", "4", "-row-mt", "1",
            "-c:a", "libopus",
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(container), container, "No encoding for this container."),
    };

    /// <summary>An MP4 with the given H.264 video encoding and AAC audio.</summary>
    private static string[] Mp4(string[] h264) =>
    [
        .. h264,
        "-c:a", "aac",
        // The index at the front, so players can start before the whole file has downloaded.
        "-movflags", "+faststart",
    ];

    /// <summary>
    /// The first video stream and, if there is one, the first audio stream: other streams (subtitles, data) may not
    /// fit the container.
    /// </summary>
    private static readonly string[] FirstVideoAndAudio = ["-map", "0:v:0", "-map", "0:a:0?"];

    /// <summary>x264's own defaults, which every Operation but Compress encodes with.</summary>
    private static readonly string[] DefaultH264 = H264(crf: 23, EncodingPreset.Medium);

    private static string[] H264(int crf, EncodingPreset preset) =>
    [
        "-c:v", "libx264",
        "-preset", PresetName(preset),
        "-crf", crf.ToString(CultureInfo.InvariantCulture),
    ];

    private static string PresetName(EncodingPreset preset) => preset switch
    {
        EncodingPreset.Ultrafast => "ultrafast",
        EncodingPreset.Superfast => "superfast",
        EncodingPreset.Veryfast => "veryfast",
        EncodingPreset.Faster => "faster",
        EncodingPreset.Fast => "fast",
        EncodingPreset.Medium => "medium",
        EncodingPreset.Slow => "slow",
        EncodingPreset.Slower => "slower",
        EncodingPreset.Veryslow => "veryslow",
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Not an x264 preset."),
    };

    private static string[] Input(string inputPath, TimeSpan? seekTo = null) =>
    [
        "-hide_banner", "-nostdin", "-v", "error",
        // The input is a local file. Allowing only the file protocol stops a crafted input (an HLS playlist, say)
        // from making FFmpeg open URLs or other kinds of resource.
        "-protocol_whitelist", "file",
        .. seekTo is { } timestamp ? ["-ss", Seconds(timestamp)] : Array.Empty<string>(),
        "-i", inputPath,
    ];

    private static string Seconds(TimeSpan value) =>
        value.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture);
}

/// <summary>What kind of file an Operation produces and how it is stored.</summary>
/// <param name="Extension">The output file's extension, without the dot; FFmpeg picks its muxer from it.</param>
public sealed record OutputFormat(OutputMediaType MediaType, string Extension, string ContentType)
{
    public static OutputFormat For(OperationParameters parameters) => parameters switch
    {
        ThumbnailParameters => new(OutputMediaType.Image, "jpg", "image/jpeg"),
        TrimParameters trim => Video(trim.Container),
        ConvertParameters convert => Video(convert.Container),
        ResizeParameters resize => Video(resize.Container),
        AudioExtractionParameters => new(OutputMediaType.Audio, "mp3", "audio/mpeg"),
        CompressParameters => Video(Container.Mp4),
        _ => throw new ArgumentOutOfRangeException(
            nameof(parameters), parameters.GetType().Name, "No output format for this Operation."),
    };

    private static OutputFormat Video(Container container) => container switch
    {
        Container.Mp4 => new(OutputMediaType.Video, "mp4", "video/mp4"),
        Container.Mov => new(OutputMediaType.Video, "mov", "video/quicktime"),
        Container.Webm => new(OutputMediaType.Video, "webm", "video/webm"),
        Container.Mkv => new(OutputMediaType.Video, "mkv", "video/x-matroska"),
        Container.Avi => new(OutputMediaType.Video, "avi", "video/x-msvideo"),
        _ => throw new ArgumentOutOfRangeException(nameof(container), container, "No output format for this container."),
    };
}
