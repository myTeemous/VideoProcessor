using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

/// <summary>
/// Jobs whose Operation keeps running, driven by moving the Worker's clock a minute at a time: shorter than the
/// renewal interval (a third of the lease), so a Worker that is alive always renews before its lease runs out.
/// </summary>
[Collection(LongRunningJobsCollection.Name)]
public sealed class LongRunningJobTests(LongRunningJobsFixture app)
{
    private static readonly TimeSpan ClockStep = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task Worker_renews_the_lease_of_a_job_while_its_operation_runs()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        var jobId = (await SubmitThumbnail(client, videoId, timestampSeconds: 1)).Id;
        await StepClockUntil(client, jobId, job => job.Status == "Processing", AppFixture.WorkerPollInterval);

        // Three leases' worth of time: without renewal the Job would have been taken back twice.
        for (var i = 0; i < 15; i++)
        {
            await StepClock(ClockStep);
        }

        (await GetJob(client, jobId)).Status.Should().Be("Processing");
        (await app.GetAttemptCountAsync(jobId)).Should().Be(1, "the Job was never taken back from its Worker");
        (await app.GetLeaseExpiresAtAsync(jobId)).Should().BeAfter(app.Time.GetUtcNow());

        // Let the time limit end it, so it doesn't hold a Worker slot for the next test.
        await StepClockUntil(client, jobId, job => job.Status == "Failed", ClockStep);
    }

    [Fact]
    public async Task Job_running_longer_than_the_time_limit_is_stopped_its_files_removed_and_failed()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        var jobId = (await SubmitThumbnail(client, videoId, timestampSeconds: 1)).Id;
        await StepClockUntil(client, jobId, job => job.Status == "Processing", AppFixture.WorkerPollInterval);
        app.JobWorkingDirectoryExists(jobId).Should().BeTrue();

        var job = await StepClockUntil(client, jobId, job => job.Status != "Processing", ClockStep);

        job.Status.Should().Be("Failed");
        job.ErrorMessage.Should().Be("The Job ran longer than the time limit of 30 minutes and was stopped.");
        job.Output.Should().BeNull();
        app.Processor.WhenCancelled(jobId).IsCompleted.Should().BeTrue("the Operation is stopped");
        app.JobWorkingDirectoryExists(jobId).Should().BeFalse("the stopped Operation's files are removed");
        (await app.GetAttemptCountAsync(jobId)).Should().Be(1, "a Job past the time limit is not retried");
    }

    [Fact]
    public async Task Job_whose_video_is_deleted_while_it_runs_is_stopped_and_dropped()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        var jobId = (await SubmitThumbnail(client, videoId, timestampSeconds: 1)).Id;
        await StepClockUntil(client, jobId, job => job.Status == "Processing", AppFixture.WorkerPollInterval);

        await app.DeleteVideoRowAsync(videoId);

        // The Worker finds out at its next lease renewal.
        for (var i = 0; i < 3 && !app.Processor.WhenCancelled(jobId).IsCompleted; i++)
        {
            await StepClock(ClockStep);
        }

        await app.Processor.WhenCancelled(jobId).WaitAsync(TimeSpan.FromSeconds(10));
        await WaitUntil(() => !app.JobWorkingDirectoryExists(jobId));

        // The Worker slot is free again: a new Job runs.
        var nextVideoId = await UploadVideo(client, "with-audio.mp4");
        var nextJobId = (await SubmitThumbnail(client, nextVideoId, timestampSeconds: 1)).Id;
        await StepClockUntil(client, nextJobId, job => job.Status == "Processing", AppFixture.WorkerPollInterval);
        await StepClockUntil(client, nextJobId, job => job.Status == "Failed", ClockStep);
    }

    /// <summary>Moves the Worker's clock, then gives it real time to act on what fell due.</summary>
    private async Task StepClock(TimeSpan step)
    {
        app.Time.Advance(step);
        await Task.Delay(TimeSpan.FromMilliseconds(200));
    }

    private async Task<JobView> StepClockUntil(HttpClient client, Guid jobId, Func<JobView, bool> condition, TimeSpan step)
    {
        for (var i = 0; i < 100; i++)
        {
            var job = await GetJob(client, jobId);
            if (condition(job))
            {
                return job;
            }

            await StepClock(step);
        }

        throw new TimeoutException($"Job {jobId} never reached the expected state.");
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition never became true.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }
    }
}
