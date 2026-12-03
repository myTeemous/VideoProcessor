using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
public sealed class AppFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    private readonly AzuriteContainer _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.38.0")
        .WithCommand("--skipApiVersionCheck")
        .Build();

    /// <summary>The maximum upload size the Api runs with in tests: small enough for a test to exceed with a real blob.</summary>
    public const long MaxUploadSizeBytes = 5 * 1024 * 1024;

    /// <summary>How long an idle Worker waits, on its fake clock, before looking for Pending Jobs again.</summary>
    public static readonly TimeSpan WorkerPollInterval = TimeSpan.FromSeconds(1);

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

    /// <summary>
    /// Overwrites a confirmed Video's stored file, which no endpoint can do. Lets a test make FFmpeg fail on a Video
    /// that passed Confirm.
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
        });
        workerBuilder.Services.AddSingleton<TimeProvider>(Time);
        _worker = workerBuilder.Build();
        await _worker.StartAsync();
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
