using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using VideoProcessor.Api.Common;
using VideoProcessor.Api.Features.Jobs.GetJob;
using VideoProcessor.Api.Features.Jobs.GetOutputDownload;
using VideoProcessor.Api.Features.Jobs.ListJobs;
using VideoProcessor.Api.Features.Processing.CompressVideo;
using VideoProcessor.Api.Features.Processing.ConvertVideo;
using VideoProcessor.Api.Features.Processing.ExtractAudio;
using VideoProcessor.Api.Features.Processing.ExtractThumbnail;
using VideoProcessor.Api.Features.Processing.ResizeVideo;
using VideoProcessor.Api.Features.Processing.TrimVideo;
using VideoProcessor.Api.Features.Videos;
using VideoProcessor.Api.Features.Videos.ConfirmUpload;
using VideoProcessor.Api.Features.Videos.CreateUploadSlot;
using VideoProcessor.Api.Features.Videos.DeleteVideo;
using VideoProcessor.Api.Features.Videos.GetVideo;
using VideoProcessor.Api.Features.Videos.GetVideoDownload;
using VideoProcessor.Api.Features.Videos.ListVideos;
using VideoProcessor.Core;
using VideoProcessor.Core.Data;
using VideoProcessor.Core.Domain;
using VideoProcessor.Core.Infrastructure.Storage;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCore();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddRequestValidation();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Every endpoint requires an authenticated User unless it opts out with AllowAnonymous.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services
    .AddIdentityApiEndpoints<User>()
    .AddEntityFrameworkStores<AppDbContext>();

// Tokens are protected with Data Protection; keeping the key ring in PostgreSQL means tokens survive
// Api restarts and container recreation, and work across Api instances.
builder.Services.AddDataProtection()
    .SetApplicationName("VideoProcessor")
    .PersistKeysToDbContext<AppDbContext>();

builder.Services.AddOptions<UploadOptions>()
    .BindConfiguration(UploadOptions.SectionName)
    .PostConfigure(options =>
    {
        if (options.AllowedContainers.Length == 0)
        {
            options.AllowedContainers = UploadOptions.DefaultAllowedContainers;
        }
    });
builder.Services.AddScoped<CreateUploadSlotHandler>();
builder.Services.AddScoped<ConfirmUploadHandler>();
builder.Services.AddSingleton<ConfirmsInProgress>();
builder.Services.AddScoped<GetVideoHandler>();
builder.Services.AddScoped<ListVideosHandler>();
builder.Services.AddScoped<GetVideoDownloadHandler>();
builder.Services.AddScoped<DeleteVideoHandler>();
builder.Services.AddScoped<ExtractThumbnailHandler>();
builder.Services.AddScoped<TrimVideoHandler>();
builder.Services.AddScoped<ConvertVideoHandler>();
builder.Services.AddScoped<ResizeVideoHandler>();
builder.Services.AddScoped<ExtractAudioHandler>();
builder.Services.AddScoped<CompressVideoHandler>();
builder.Services.AddScoped<GetJobHandler>();
builder.Services.AddScoped<ListJobsHandler>();
builder.Services.AddScoped<GetOutputDownloadHandler>();
builder.Services.AddOptions<DownloadOptions>()
    .BindConfiguration(DownloadOptions.SectionName)
    .Validate(options => options.UrlLifetime > TimeSpan.Zero, "Downloads:UrlLifetime must be positive.")
    .ValidateOnStart();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    await using (var scope = app.Services.CreateAsyncScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync(app.Lifetime.ApplicationStopping);
    }

    // Outside Development the blob containers and CORS rules are provisioned with the storage account.
    var videoStorage = app.Services.GetRequiredService<VideoStorage>();
    await videoStorage.EnsureContainersExistAsync(app.Lifetime.ApplicationStopping);
    await videoStorage.AllowBrowserAccessAsync(app.Lifetime.ApplicationStopping);
    await app.Services.GetRequiredService<OutputStorage>().EnsureContainerExistsAsync(app.Lifetime.ApplicationStopping);

    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference().AllowAnonymous();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

// Identity's register/login/refresh carry no authorization metadata, so the fallback policy would block them.
// Its /manage endpoints require authorization explicitly. Only Identity's own endpoints are opened up here,
// so anything else later mapped under /auth still falls under the fallback policy.
app.MapGroup("/auth").WithTags("Auth").MapIdentityApi<User>().Finally(endpoint =>
{
    if (!endpoint.Metadata.OfType<IAuthorizeData>().Any())
    {
        endpoint.Metadata.Add(new AllowAnonymousAttribute());
    }
});

var videos = app.MapGroup("/videos").WithTags("Videos");
CreateUploadSlotEndpoint.Map(videos);
ConfirmUploadEndpoint.Map(videos);
GetVideoEndpoint.Map(videos);
ListVideosEndpoint.Map(videos);
GetVideoDownloadEndpoint.Map(videos);
DeleteVideoEndpoint.Map(videos);

var processing = app.MapGroup("/videos").WithTags("Processing");
ExtractThumbnailEndpoint.Map(processing);
TrimVideoEndpoint.Map(processing);
ConvertVideoEndpoint.Map(processing);
ResizeVideoEndpoint.Map(processing);
ExtractAudioEndpoint.Map(processing);
CompressVideoEndpoint.Map(processing);

var jobs = app.MapGroup("/jobs").WithTags("Jobs");
GetJobEndpoint.Map(jobs);
ListJobsEndpoint.Map(jobs);
GetOutputDownloadEndpoint.Map(jobs);

await app.RunAsync();
