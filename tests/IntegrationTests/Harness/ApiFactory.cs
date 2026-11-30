using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace VideoProcessor.IntegrationTests.Harness;

public sealed class ApiFactory(IReadOnlyDictionary<string, string?> settings) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }
    }

    /// <summary>An Api instance with <paramref name="overrides"/> on top of this one's settings. Disposed with this factory.</summary>
    public WebApplicationFactory<Program> WithSettings(IReadOnlyDictionary<string, string?> overrides) =>
        WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in overrides)
            {
                builder.UseSetting(key, value);
            }
        });
}
