using System.Net;
using System.Net.Http.Json;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Videos;

[Collection(AppCollection.Name)]
public sealed class ViewVideosTests(AppFixture app)
{
    [Fact]
    public async Task Getting_a_ready_video_returns_its_status_sizes_metadata_and_timestamps()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var before = DateTimeOffset.UtcNow.AddSeconds(-5);
        var videoId = await UploadVideo(client, "with-audio.mp4", "holiday.mp4");

        var response = await client.GetAsync($"/videos/{videoId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var video = (await response.Content.ReadFromJsonAsync<VideoBody>())!;
        var fileSize = new FileInfo(SampleClip("with-audio.mp4")).Length;
        video.Id.Should().Be(videoId);
        video.FileName.Should().Be("holiday.mp4");
        video.Status.Should().Be("Ready");
        video.RejectionReason.Should().BeNull();
        video.DeclaredSize.Should().Be(fileSize);
        video.Size.Should().Be(fileSize);
        video.Metadata!.Container.Should().Be("mp4");
        video.Metadata.DurationSeconds.Should().BeApproximately(2.0, 0.1);
        video.Metadata.Width.Should().Be(320);
        video.Metadata.Height.Should().Be(240);
        video.Metadata.VideoCodec.Should().Be("h264");
        video.Metadata.AudioCodec.Should().Be("aac");
        video.Metadata.HasAudio.Should().BeTrue();
        video.CreatedAt.Should().BeAfter(before);
        video.ConfirmedAt.Should().BeOnOrAfter(video.CreatedAt);
    }

    [Fact]
    public async Task Getting_a_rejected_video_returns_its_rejection_reason_and_no_metadata()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "not-a-video.mp4");

        var video = (await client.GetFromJsonAsync<VideoBody>($"/videos/{videoId}"))!;

        video.Status.Should().Be("Rejected");
        video.RejectionReason.Should().Be("NotAVideo");
        video.Metadata.Should().BeNull();
    }

    [Fact]
    public async Task Getting_a_video_awaiting_upload_returns_it_unconfirmed()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var slot = await CreateSlot(client, "later.mp4", declaredSize: 1024);

        var video = (await client.GetFromJsonAsync<VideoBody>($"/videos/{slot.VideoId}"))!;

        video.Status.Should().Be("AwaitingUpload");
        video.DeclaredSize.Should().Be(1024);
        video.Size.Should().BeNull();
        video.ConfirmedAt.Should().BeNull();
    }

    [Fact]
    public async Task Getting_another_users_video_returns_404()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "with-audio.mp4");
        var someoneElse = await app.CreateAuthenticatedClientAsync();

        var response = await someoneElse.GetAsync($"/videos/{videoId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Listing_videos_returns_only_the_users_own_videos_newest_first()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var first = (await CreateSlot(client, "first.mp4", 1024)).VideoId;
        var second = await UploadVideo(client, "with-audio.mp4", "second.mp4");
        var third = (await CreateSlot(client, "third.mp4", 1024)).VideoId;
        var someoneElse = await app.CreateAuthenticatedClientAsync();
        await CreateSlot(someoneElse, "not-mine.mp4", 1024);

        var page = (await client.GetFromJsonAsync<VideoPage>("/videos"))!;

        page.Items.Select(v => v.Id).Should().Equal(third, second, first);
        page.TotalCount.Should().Be(3);
        page.Page.Should().Be(1);
        var ready = page.Items.Single(v => v.Id == second);
        ready.FileName.Should().Be("second.mp4");
        ready.Status.Should().Be("Ready");
        ready.Metadata!.Container.Should().Be("mp4");
    }

    [Fact]
    public async Task Listing_videos_pages_through_them_with_the_total_count()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add((await CreateSlot(client, $"video-{i}.mp4", 1024)).VideoId);
        }

        ids.Reverse();
        var page2 = (await client.GetFromJsonAsync<VideoPage>("/videos?page=2&pageSize=2"))!;
        var page3 = (await client.GetFromJsonAsync<VideoPage>("/videos?page=3&pageSize=2"))!;
        var page4 = (await client.GetFromJsonAsync<VideoPage>("/videos?page=4&pageSize=2"))!;

        page2.Items.Select(v => v.Id).Should().Equal(ids[2], ids[3]);
        page2.Page.Should().Be(2);
        page2.PageSize.Should().Be(2);
        page2.TotalCount.Should().Be(5);
        page3.Items.Select(v => v.Id).Should().Equal(ids[4]);
        page4.Items.Should().BeEmpty();
        page4.TotalCount.Should().Be(5);
    }

    [Theory]
    [InlineData("pageSize=101", "pageSize")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("page=0", "page")]
    [InlineData("page=2147483647&pageSize=100", "page")]
    public async Task Listing_videos_with_an_invalid_page_returns_400(string query, string invalidField)
    {
        var client = await app.CreateAuthenticatedClientAsync();

        var response = await client.GetAsync($"/videos?{query}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.Should().ContainKey(invalidField);
    }

    [Fact]
    public async Task Listing_videos_accepts_the_maximum_page_size()
    {
        var client = await app.CreateAuthenticatedClientAsync();

        var page = (await client.GetFromJsonAsync<VideoPage>("/videos?pageSize=100"))!;

        page.PageSize.Should().Be(100);
    }

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);

    private sealed record VideoPage(List<VideoBody> Items, int Page, int PageSize, int TotalCount);

    private sealed record VideoBody(
        Guid Id,
        string FileName,
        string Status,
        string? RejectionReason,
        long DeclaredSize,
        long? Size,
        MetadataBody? Metadata,
        DateTimeOffset CreatedAt,
        DateTimeOffset? ConfirmedAt);

    private sealed record MetadataBody(
        string Container,
        double? DurationSeconds,
        int? Width,
        int? Height,
        string? VideoCodec,
        string? AudioCodec,
        long? Bitrate,
        double? FrameRate,
        bool HasAudio);
}
