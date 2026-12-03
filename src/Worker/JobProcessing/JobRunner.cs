using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure;
using VideoProcessor.Core.Infrastructure.Storage;
using VideoProcessor.Core.Operations;

namespace VideoProcessor.Worker.JobProcessing;

/// <summary>
/// Runs one claimed Job: downloads its Video to a working directory, runs the Operation, uploads the Output and
/// records how the Job ended. Knows nothing about individual Operations; <see cref="OutputFormat"/> and the
/// <see cref="IVideoProcessor"/> do.
/// </summary>
internal sealed class JobRunner(
    AppDbContext db,
    VideoStorage videoStorage,
    OutputStorage outputStorage,
    IVideoProcessor videoProcessor,
    IOptions<JobProcessingOptions> options,
    TimeProvider time,
    ILogger<JobRunner> logger)
{
    public async Task RunAsync(Guid jobId, CancellationToken cancellationToken)
    {
        // Deleting a Video deletes its Jobs, so a Job whose Video is gone is gone too: drop it.
        var job = await db.Jobs.SingleOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        var video = job is null
            ? null
            : await db.Videos.AsNoTracking().SingleOrDefaultAsync(v => v.Id == job.VideoId, cancellationToken);
        if (job is null || video is null)
        {
            logger.LogInformation("Job {JobId} or its Video no longer exists; dropping it.", jobId);
            return;
        }

        var workingDirectory = Path.Combine(options.Value.WorkingDirectory, job.Id.ToString("N"));
        Directory.CreateDirectory(workingDirectory);
        Result<Output> outcome;
        try
        {
            outcome = await ProduceOutputAsync(job, video, workingDirectory, cancellationToken);
        }
        finally
        {
            // Before the Job is marked finished, so nothing of a finished Job is left on disk.
            DeleteWorkingDirectory(workingDirectory);
        }

        var now = time.GetUtcNow();
        if (outcome.IsSuccess)
        {
            job.Complete(outcome.Value, now);
            logger.LogInformation("Job {JobId} completed.", job.Id);
        }
        else
        {
            job.Fail(outcome.Error.Message, now);
            logger.LogInformation("Job {JobId} failed: {Error}", job.Id, outcome.Error.Message);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Result<Output>> ProduceOutputAsync(
        Job job,
        Video video,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        var format = OutputFormat.For(job.Parameters);
        var inputPath = Path.Combine(workingDirectory, "input");
        var outputPath = Path.Combine(workingDirectory, $"output.{format.Extension}");

        await videoStorage.DownloadVideoAsync(video.BlobName, inputPath, cancellationToken);

        var run = await videoProcessor.RunOperationAsync(job.Parameters, inputPath, outputPath, cancellationToken);
        if (!run.IsSuccess)
        {
            return run.Error;
        }

        var blobName = $"{Guid.NewGuid():N}.{format.Extension}";
        await outputStorage.UploadAsync(blobName, outputPath, format.ContentType, cancellationToken);

        return Output.Create(format.MediaType, blobName, new FileInfo(outputPath).Length, format.ContentType, run.Value);
    }

    private void DeleteWorkingDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "Could not delete the working directory {Path}.", path);
        }
    }
}
