using System.Net;
using System.Net.Http.Json;
using VideoProcessor.IntegrationTests.Harness;
using static VideoProcessor.IntegrationTests.Jobs.JobApi;
using static VideoProcessor.IntegrationTests.Videos.VideoApi;

namespace VideoProcessor.IntegrationTests.Jobs;

[Collection(AppCollection.Name)]
public sealed class ListJobsTests(AppFixture app)
{
    [Fact]
    public async Task Listing_jobs_returns_only_the_users_own_jobs_newest_first()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var firstVideo = await UploadVideo(client, "with-audio.mp4");
        var secondVideo = await UploadVideo(client, "no-audio.mp4");
        var first = await SubmitThumbnail(client, firstVideo, timestampSeconds: 0.5);
        var second = await SubmitThumbnail(client, secondVideo, timestampSeconds: 0.5);
        var third = await SubmitThumbnail(client, firstVideo, timestampSeconds: 1.0);
        var someoneElse = await app.CreateAuthenticatedClientAsync();
        await SubmitThumbnail(someoneElse, await UploadVideo(someoneElse, "with-audio.mp4"), timestampSeconds: 0.5);

        var page = (await client.GetFromJsonAsync<JobPage>("/jobs"))!;

        page.Items.Select(j => j.Id).Should().Equal(third.Id, second.Id, first.Id);
        page.TotalCount.Should().Be(3);
        page.Page.Should().Be(1);
        page.PageSize.Should().Be(20);
        var listed = page.Items.Single(j => j.Id == third.Id);
        listed.VideoId.Should().Be(firstVideo);
        listed.Operation.Should().Be("ThumbnailExtraction");
        listed.Parameters.TimestampSeconds.Should().Be(1.0);
    }

    [Fact]
    public async Task Listing_jobs_pages_through_them_with_the_total_count()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add((await SubmitThumbnail(client, videoId, timestampSeconds: 0.5)).Id);
        }

        ids.Reverse();
        var page2 = (await client.GetFromJsonAsync<JobPage>("/jobs?page=2&pageSize=2"))!;
        var page3 = (await client.GetFromJsonAsync<JobPage>("/jobs?page=3&pageSize=2"))!;
        var page4 = (await client.GetFromJsonAsync<JobPage>("/jobs?page=4&pageSize=2"))!;

        page2.Items.Select(j => j.Id).Should().Equal(ids[2], ids[3]);
        page2.Page.Should().Be(2);
        page2.PageSize.Should().Be(2);
        page2.TotalCount.Should().Be(5);
        page3.Items.Select(j => j.Id).Should().Equal(ids[4]);
        page4.Items.Should().BeEmpty();
        page4.TotalCount.Should().Be(5);
    }

    [Fact]
    public async Task Listing_jobs_filtered_by_video_returns_only_that_videos_jobs()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(client, "with-audio.mp4");
        var otherVideoId = await UploadVideo(client, "no-audio.mp4");
        var first = await SubmitThumbnail(client, videoId, timestampSeconds: 0.5);
        await SubmitThumbnail(client, otherVideoId, timestampSeconds: 0.5);
        var second = await SubmitThumbnail(client, videoId, timestampSeconds: 1.0);

        var page = (await client.GetFromJsonAsync<JobPage>($"/jobs?videoId={videoId}"))!;

        page.Items.Select(j => j.Id).Should().Equal(second.Id, first.Id);
        page.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task Listing_jobs_filtered_by_another_users_video_returns_an_empty_page()
    {
        var owner = await app.CreateAuthenticatedClientAsync();
        var videoId = await UploadVideo(owner, "with-audio.mp4");
        await SubmitThumbnail(owner, videoId, timestampSeconds: 0.5);
        var someoneElse = await app.CreateAuthenticatedClientAsync();

        var response = await someoneElse.GetAsync($"/jobs?videoId={videoId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = (await response.Content.ReadFromJsonAsync<JobPage>())!;
        page.Items.Should().BeEmpty();
        page.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task Listing_jobs_filtered_by_status_alone_and_with_a_video_returns_only_matching_jobs()
    {
        var client = await app.CreateAuthenticatedClientAsync();
        var goodVideo = await UploadVideo(client, "with-audio.mp4");
        var brokenVideo = await UploadVideo(client, "with-audio.mp4");
        await app.ReplaceVideoFileAsync(brokenVideo, BinaryData.FromString("these bytes are not a video any more"));
        var completed = await PollUntilFinished(app, client, (await SubmitThumbnail(client, goodVideo, 0.5)).Id);
        var failed = await PollUntilFinished(app, client, (await SubmitThumbnail(client, brokenVideo, 0.5)).Id);
        completed.Status.Should().Be("Completed", completed.ErrorMessage);
        failed.Status.Should().Be("Failed");

        var completedPage = (await client.GetFromJsonAsync<JobPage>("/jobs?status=Completed"))!;
        var failedPage = (await client.GetFromJsonAsync<JobPage>("/jobs?status=Failed"))!;
        var pendingPage = (await client.GetFromJsonAsync<JobPage>("/jobs?status=Pending"))!;
        var goodAndCompleted = (await client.GetFromJsonAsync<JobPage>($"/jobs?videoId={goodVideo}&status=Completed"))!;
        var goodAndFailed = (await client.GetFromJsonAsync<JobPage>($"/jobs?videoId={goodVideo}&status=Failed"))!;

        completedPage.Items.Select(j => j.Id).Should().Equal(completed.Id);
        completedPage.TotalCount.Should().Be(1);
        failedPage.Items.Select(j => j.Id).Should().Equal(failed.Id);
        pendingPage.Items.Should().BeEmpty();
        goodAndCompleted.Items.Select(j => j.Id).Should().Equal(completed.Id);
        goodAndFailed.Items.Should().BeEmpty();
        goodAndFailed.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task Listing_jobs_with_a_status_number_outside_the_known_statuses_returns_400()
    {
        var client = await app.CreateAuthenticatedClientAsync();

        var response = await client.GetAsync("/jobs?status=42");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.Should().ContainKey("status");
    }

    [Theory]
    [InlineData("pageSize=101", "pageSize")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("page=0", "page")]
    [InlineData("page=2147483647&pageSize=100", "page")]
    public async Task Listing_jobs_with_an_invalid_page_returns_400(string query, string invalidField)
    {
        var client = await app.CreateAuthenticatedClientAsync();

        var response = await client.GetAsync($"/jobs?{query}");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.Should().ContainKey(invalidField);
    }

    [Fact]
    public async Task Listing_jobs_accepts_the_maximum_page_size()
    {
        var client = await app.CreateAuthenticatedClientAsync();

        var page = (await client.GetFromJsonAsync<JobPage>("/jobs?pageSize=100"))!;

        page.PageSize.Should().Be(100);
    }

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);

    private sealed record JobPage(List<JobView> Items, int Page, int PageSize, int TotalCount);
}
