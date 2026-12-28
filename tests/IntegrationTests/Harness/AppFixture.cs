using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Testcontainers.Azurite;
using Testcontainers.PostgreSql;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure;
using VideoProcessor.Core.Infrastructure.Storage;
using VideoProcessor.Worker;

namespace VideoProcessor.IntegrationTests.Harness;

/// <summary>
/// Starts PostgreSQL and Azurite in containers, the Api through <see cref="ApiFactory"/>
/// and the Worker host in-process, all sharing one database and one storage account.
/// </summary>
public class AppFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    private readonly AzuriteContainer _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.38.0")
        .WithCommand("--skipApiVersionCheck")
        .Build();

    /// <summary>The maximum upload size the Api runs with in tests: small enough for a test to exceed with a real blob.</summary>
    public const long MaxUploadSizeBytes = 5 * 1024 * 1024;

    /// <summary>How long an idle Worker waits, on its fake clock, before looking for Pending Jobs again.</summary>
    public static readonly TimeSpan WorkerPollInterval = TimeSpan.FromSeconds(1);

    /// <summary>How long the Worker waits, on its fake clock, between cleanup sweeps.</summary>
    public static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(1);

    /// <summary>How long a Video may stay AwaitingUpload, on the Worker's fake clock, before the sweep deletes it.</summary>
    public static readonly TimeSpan CleanupCutoff = TimeSpan.FromHours(24);

    /// <summary>Where the Worker creates each Job's working directory.</summary>
    private readonly string _workingDirectory =
        Path.Combine(Path.GetTempPath(), $"videoprocessor-tests-{Guid.NewGuid():N}");

    private ApiFactory? _api;
    private IHost? _worker;

    /// <summary>The clock the Worker sees. Advance it to drive time-based Worker behaviour.</summary>
    public FakeTimeProvider Time { get; } = new();

    public HttpClient CreateClient() => Api.CreateClient();

    /// <summary>Registers a new User, logs in and returns a client that sends their bearer token.</summary>
    /// <param name="settings">
    /// Configuration to override for this client only: it then talks to a second Api instance on the same
    /// database and storage account.
    /// </param>
    public async Task<HttpClient> CreateAuthenticatedClientAsync(IReadOnlyDictionary<string, string?>? settings = null)
    {
        const string password = "Correct-horse-1";
        var client = settings is null ? CreateClient() : Api.WithSettings(settings).CreateClient();
        var email = $"user-{Guid.NewGuid():N}@example.com";

        var register = await client.PostAsJsonAsync("/auth/register", new { email, password });
        register.EnsureSuccessStatusCode();
        var login = await client.PostAsJsonAsync("/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        var tokens = await login.Content.ReadFromJsonAsync<AccessTokenResponse>();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens!.AccessToken);
        return client;
    }

    /// <summary>
    /// A client sending <paramref name="user"/>'s token to a second Api instance, on the same database and storage
    /// account, whose probes wait for the test to release them.
    /// </summary>
    public (HttpClient Client, PausingVideoProcessor Processor) CreateClientWithPausedProbes(HttpClient user)
    {
        var processor = new PausingVideoProcessor(Api.Services.GetRequiredService<IVideoProcessor>());
        var client = Api
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                services.Replace(ServiceDescriptor.Singleton<IVideoProcessor>(processor))))
            .CreateClient();
        client.DefaultRequestHeaders.Authorization = user.DefaultRequestHeaders.Authorization;
        return (client, processor);
    }

    /// <summary>The blob endpoint the Api and Worker reach storage through.</summary>
    public Uri BlobServiceUri => Api.Services.GetRequiredService<BlobServiceClient>().Uri;

    /// <summary>Whether the Worker's working directory for the Job still exists.</summary>
    public bool JobWorkingDirectoryExists(Guid jobId) =>
        Directory.Exists(Path.Combine(_workingDirectory, jobId.ToString("N")));

    /// <summary>Reads a local media file's metadata with FFprobe.</summary>
    public async Task<MediaMetadata> ProbeAsync(string path)
    {
        var probe = await Api.Services.GetRequiredService<IVideoProcessor>().ProbeAsync(path, CancellationToken.None);
        probe.IsSuccess.Should().BeTrue("'{0}' should be readable media", path);
        return probe.Value;
    }

    /// <summary>Runs an Operation the way the Worker does, for parameters no endpoint would create.</summary>
    public Task<Result<MediaMetadata>> RunOperationAsync(OperationParameters parameters, string inputPath, string outputPath) =>
        Api.Services.GetRequiredService<IVideoProcessor>()
            .RunOperationAsync(parameters, inputPath, outputPath, CancellationToken.None);

    /// <summary>
    /// Overwrites a Ready Video's file, which no endpoint can do. Lets a test make FFmpeg fail on a Video that passed
    /// Confirm.
    /// </summary>
    public async Task ReplaceVideoFileAsync(Guid videoId, BinaryData content)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var blobName = await db.Videos.Where(v => v.Id == videoId).Select(v => v.BlobName).SingleAsync();

        var blob = scope.ServiceProvider.GetRequiredService<BlobServiceClient>()
            .GetBlobContainerClient(scope.ServiceProvider.GetRequiredService<IOptions<BlobStorageOptions>>().Value.VideosContainer)
            .GetBlobClient(blobName);
        await blob.UploadAsync(content, overwrite: true);
    }

    /// <summary>Leaves the copy of a Video's upload that a Confirm stopped partway, by a crash say, would.</summary>
    public async Task LeaveCopyAsync(Guid videoId)
    {
        var uploadName = await GetBlobNameAsync(videoId);
        await Api.Services.GetRequiredService<VideoStorage>()
            .CopyUploadToVideosAsync(uploadName, VideoStorage.NewCopyName(uploadName), CancellationToken.None);
    }

    /// <summary>
    /// Inserts a Job as if a Worker had claimed it <paramref name="attemptCount"/> times and the last claim's lease
    /// ran out at <paramref name="leaseExpiresAt"/>: what a Worker that died mid-Job leaves behind.
    /// </summary>
    public async Task<Guid> InsertProcessingJobAsync(
        Guid videoId,
        OperationParameters parameters,
        int attemptCount,
        DateTimeOffset leaseExpiresAt)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var job = Job.Submit(videoId, parameters, DateTimeOffset.UtcNow);
        var entry = db.Jobs.Add(job);
        entry.Property(j => j.Status).CurrentValue = JobStatus.Processing;
        entry.Property(j => j.AttemptCount).CurrentValue = attemptCount;
        entry.Property(j => j.LeaseExpiresAt).CurrentValue = leaseExpiresAt;
        entry.Property(j => j.ClaimedBy).CurrentValue = "a-worker-that-died";
        entry.Property(j => j.StartedAt).CurrentValue = leaseExpiresAt;
        await db.SaveChangesAsync();

        return job.Id;
    }

    /// <summary>How many times Workers have claimed the Job, which no endpoint shows.</summary>
    public async Task<int> GetAttemptCountAsync(Guid jobId)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Jobs.Where(j => j.Id == jobId).Select(j => j.AttemptCount).SingleAsync();
    }

    /// <summary>When the Job's current lease runs out, which no endpoint shows.</summary>
    public async Task<DateTimeOffset?> GetLeaseExpiresAtAsync(Guid jobId)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Jobs.Where(j => j.Id == jobId).Select(j => j.LeaseExpiresAt).SingleAsync();
    }

    /// <summary>Deletes a Video's row, and with it its Jobs, as deleting a Video will.</summary>
    public async Task DeleteVideoRowAsync(Guid videoId)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Videos.Where(v => v.Id == videoId).ExecuteDeleteAsync();
    }

    /// <summary>The Video's service-generated blob name, which no endpoint shows.</summary>
    public async Task<string> GetBlobNameAsync(Guid videoId)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Videos.Where(v => v.Id == videoId).Select(v => v.BlobName).SingleAsync();
    }

    /// <summary>Moves a Video's creation time, which no endpoint can do, so the Worker's sweep sees it as old or recent.</summary>
    public async Task BackdateVideoAsync(Guid videoId, DateTimeOffset createdAt)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Videos.Where(v => v.Id == videoId)
            .ExecuteUpdateAsync(s => s.SetProperty(v => v.CreatedAt, createdAt));
    }

    /// <summary>
    /// How many blobs a Video has in the uploads container and in the videos container, given its blob name before or
    /// after Confirm: a copy's name starts with its upload's (ADR-0005).
    /// </summary>
    public async Task<(int Uploads, int Copies)> CountBlobsAsync(string blobName)
    {
        var blobService = Api.Services.GetRequiredService<BlobServiceClient>();
        var options = Api.Services.GetRequiredService<IOptions<BlobStorageOptions>>().Value;
        return (await CountAsync(options.UploadsContainer), await CountAsync(options.VideosContainer));

        async Task<int> CountAsync(string container)
        {
            var count = 0;
            await foreach (var blob in blobService.GetBlobContainerClient(container).GetBlobsAsync())
            {
                count += blob.Name.StartsWith(blobName.Split('-')[0], StringComparison.Ordinal) ? 1 : 0;
            }

            return count;
        }
    }

    private ApiFactory Api => _api ?? throw new InvalidOperationException("Fixture not initialised.");

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _azurite.StartAsync());

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = _postgres.GetConnectionString(),
            ["ConnectionStrings:BlobStorage"] = _azurite.GetConnectionString(),
            ["Uploads:MaxSizeBytes"] = MaxUploadSizeBytes.ToString(CultureInfo.InvariantCulture),
        };

        // Creating the server starts the Api, which applies migrations in Development.
        _api = new ApiFactory(settings);
        _ = _api.Server;

        var workerBuilder = WorkerHost.CreateBuilder([]);
        workerBuilder.Configuration.AddInMemoryCollection(settings);
        workerBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Worker:PollInterval"] = WorkerPollInterval.ToString(),
            ["Worker:WorkingDirectory"] = _workingDirectory,
            ["Cleanup:Interval"] = CleanupInterval.ToString(),
            ["Cleanup:Cutoff"] = CleanupCutoff.ToString(),
        });
        workerBuilder.Configuration.AddInMemoryCollection(WorkerSettings);
        workerBuilder.Services.AddSingleton<TimeProvider>(Time);
        ConfigureWorkerServices(workerBuilder.Services);
        _worker = workerBuilder.Build();
        await _worker.StartAsync();
    }

    /// <summary>Worker configuration a derived fixture overrides.</summary>
    protected virtual IReadOnlyDictionary<string, string?> WorkerSettings { get; } = new Dictionary<string, string?>();

    /// <summary>Lets a derived fixture replace the Worker's services. The Api's are never replaced.</summary>
    protected virtual void ConfigureWorkerServices(IServiceCollection services)
    {
    }

    public async Task DisposeAsync()
    {
        if (_worker is not null)
        {
            await _worker.StopAsync();
            _worker.Dispose();
        }

        if (_api is not null)
        {
            await _api.DisposeAsync();
        }

        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _azurite.DisposeAsync().AsTask());

        if (Directory.Exists(_workingDirectory))
        {
            Directory.Delete(_workingDirectory, recursive: true);
        }
    }
}
