namespace VideoProcessor.Worker.Cleanup;

/// <summary>How the Worker sweeps away unconfirmed Videos, bound from the "Cleanup" configuration section.</summary>
public sealed class CleanupOptions
{
    public const string SectionName = "Cleanup";

    /// <summary>How long the Worker waits between sweeps. It also sweeps once when it starts.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// How long a Video may stay AwaitingUpload before the sweep deletes it and its blobs. Keep it well above the
    /// Api's <c>Uploads:SlotLifetime</c>, so no upload through a valid Upload slot is still in progress.
    /// </summary>
    public TimeSpan Cutoff { get; set; } = TimeSpan.FromHours(24);
}
