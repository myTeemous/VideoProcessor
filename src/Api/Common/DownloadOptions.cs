namespace VideoProcessor.Api.Common;

/// <summary>Download link settings for Videos and Outputs, bound from the "Downloads" configuration section.</summary>
public sealed class DownloadOptions
{
    public const string SectionName = "Downloads";

    /// <summary>How long a download link's read-only URL stays valid.</summary>
    public TimeSpan UrlLifetime { get; set; } = TimeSpan.FromMinutes(15);
}
