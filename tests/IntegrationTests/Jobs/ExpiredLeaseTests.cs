using VideoProcessor.Core.Domain;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

/// <summary>A Job whose Worker died mid-run: its lease runs out and another Worker takes it over.</summary>
[Collection(AppCollection.Name)]
public sealed class ExpiredLeaseTests(AppFixture app)
{
    private static readonly ThumbnailParameters Thumbnail = new(TimeSpan.FromSeconds(1));

    [Fact]
    public async Task Processing_job_with_an_expired_lease_and_attempts_left_is_retried_and_completes()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        var jobId = await app.InsertProcessingJobAsync(
            videoId, Thumbnail, attemptCount: 1, leaseExpiresAt: app.Time.GetUtcNow().AddMinutes(-1));

        var job = await PollUntilFinished(app, client, jobId);

        job.Status.Should().Be("Completed", job.ErrorMessage);
        job.Output!.MediaType.Should().Be("Image");
        (await app.GetAttemptCountAsync(jobId)).Should().Be(2);
    }

    [Fact]
    public async Task Processing_job_with_an_expired_lease_on_its_last_attempt_fails_saying_it_ran_out_of_attempts()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        var jobId = await app.InsertProcessingJobAsync(
            videoId, Thumbnail, attemptCount: 3, leaseExpiresAt: app.Time.GetUtcNow().AddMinutes(-1));

        var job = await PollUntilFinished(app, client, jobId);

        job.Status.Should().Be("Failed");
        job.ErrorMessage.Should().Contain("ran out of attempts");
        job.CompletedAt.Should().NotBeNull();
        job.Output.Should().BeNull();
        (await app.GetAttemptCountAsync(jobId)).Should().Be(3);
    }

    [Fact]
    public async Task Processing_job_whose_lease_has_not_expired_is_left_to_its_worker()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        var jobId = await app.InsertProcessingJobAsync(
            videoId, Thumbnail, attemptCount: 1, leaseExpiresAt: app.Time.GetUtcNow().AddHours(1));

        // Several polls of both Worker slots, all well inside the lease.
        for (var i = 0; i < 5; i++)
        {
            app.Time.Advance(AppFixture.WorkerPollInterval);
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }

        var job = await GetJob(client, jobId);
        job.Status.Should().Be("Processing");
        (await app.GetAttemptCountAsync(jobId)).Should().Be(1);
    }
}
