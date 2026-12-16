using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Shortener.IntegrationTests;

public class ShortenerApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"shortener-{Guid.NewGuid():N}.db");

    public string KeyA { get; } = "owner-a-test-key!!";

    public string KeyB { get; } = "owner-b-test-key!!";

    protected virtual int WritesPerMinute => 1000;

    public HttpClient CreateOwnerClient(string key)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_databasePath};Pooling=False");
        builder.UseSetting("Database:AutoMigrate", "true");
        builder.UseSetting("Auth:Keys:0:Name", "a");
        builder.UseSetting("Auth:Keys:0:OwnerId", "owner-a");
        builder.UseSetting("Auth:Keys:0:Key", KeyA);
        builder.UseSetting("Auth:Keys:1:Name", "b");
        builder.UseSetting("Auth:Keys:1:OwnerId", "owner-b");
        builder.UseSetting("Auth:Keys:1:Key", KeyB);
        builder.UseSetting("Security:AllowPrivateNetworkTargets", "false");
        builder.UseSetting("Security:DeniedHosts:0", "blocked.example");
        builder.UseSetting("OpenApi:Enabled", "true");
        builder.UseSetting("Shortener:BaseUrl", "http://localhost:5088");
        builder.UseSetting("RateLimit:WritesPerMinute", WritesPerMinute.ToString());
        builder.UseSetting("RateLimit:ReadsPerMinute", "1000");
        builder.UseSetting("RateLimit:ResolvesPerMinute", "1000");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Warning");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            try
            {
                var path = _databasePath + suffix;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
        }
    }
}

public sealed class TightWriteLimitFactory : ShortenerApiFactory
{
    protected override int WritesPerMinute => 2;
}
