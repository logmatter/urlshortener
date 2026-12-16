using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Shortener.IntegrationTests;

public class ApiTests(ShortenerApiFactory factory) : IClassFixture<ShortenerApiFactory>
{
    [Fact]
    public async Task A_body_that_is_not_json_is_a_client_error()
    {
        using var owner = factory.CreateOwnerClient(factory.KeyA);
        using var content = new StringContent("{", System.Text.Encoding.UTF8, "application/json");

        var response = await owner.PostAsync("/api/v1/links", content);
        var text = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int)response.StatusCode} {text}");
    }

    [Fact]
    public async Task Management_requires_an_api_key()
    {
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false });

        var response = await client.PostAsJsonAsync("/api/v1/links", new { url = "https://example.com/open" });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("unauthorized", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_short_link_redirects_and_the_json_route_returns_the_url()
    {
        using var owner = factory.CreateOwnerClient(factory.KeyA);
        var created = await CreateAsync(owner, "https://example.com/docs?q=1#section");
        var code = created.GetProperty("code").GetString()!;

        using var visitor = factory.CreateClient(new() { AllowAutoRedirect = false });
        var redirect = await visitor.GetAsync("/" + code);
        var json = await visitor.GetAsync("/api/v1/resolve/" + code);

        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        Assert.Contains("#section", redirect.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Contains("no-store", redirect.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, json.StatusCode);
        Assert.Contains("#section", (await json.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Clicks_show_up_in_the_owner_stats()
    {
        using var owner = factory.CreateOwnerClient(factory.KeyA);
        var created = await CreateAsync(owner, "https://example.com/stats");
        var code = created.GetProperty("code").GetString()!;

        using var visitor = factory.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await visitor.GetAsync("/" + code)).StatusCode);

        long total = 0;
        for (var attempt = 0; attempt < 40 && total == 0; attempt++)
        {
            var stats = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/links/{code}/stats");
            total = stats.GetProperty("totalClicks").GetInt64();
            if (total == 0)
            {
                await Task.Delay(50);
            }
        }

        Assert.True(total >= 1);
    }

    [Fact]
    public async Task Owners_cannot_read_or_disable_each_others_links()
    {
        using var ownerA = factory.CreateOwnerClient(factory.KeyA);
        using var ownerB = factory.CreateOwnerClient(factory.KeyB);
        var created = await CreateAsync(ownerA, "https://example.com/private", "owner-a-link");
        var code = created.GetProperty("code").GetString()!;

        var read = await ownerB.GetAsync("/api/v1/links/" + code);
        var remove = await ownerB.DeleteAsync("/api/v1/links/" + code);
        using var visitor = factory.CreateClient(new() { AllowAutoRedirect = false });
        var redirect = await visitor.GetAsync("/" + code);

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
    }

    [Fact]
    public async Task Deactivate_is_idempotent_and_then_the_redirect_is_gone()
    {
        using var owner = factory.CreateOwnerClient(factory.KeyA);
        var created = await CreateAsync(owner, "https://example.com/gone", "gone-link1");
        var code = created.GetProperty("code").GetString()!;

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync("/api/v1/links/" + code)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync("/api/v1/links/" + code)).StatusCode);

        using var visitor = factory.CreateClient(new() { AllowAutoRedirect = false });
        var redirect = await visitor.GetAsync("/" + code);
        var body = await redirect.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Gone, redirect.StatusCode);
        Assert.Equal("link_disabled", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Unsafe_targets_and_bad_aliases_are_rejected()
    {
        using var owner = factory.CreateOwnerClient(factory.KeyA);

        await AssertProblemAsync(owner, "http://169.254.169.254/latest", null, "url_private_target");
        await AssertProblemAsync(owner, "https://user:pw@example.com/a", null, "url_userinfo");
        await AssertProblemAsync(owner, "https://blocked.example/a", null, "url_denied_host");
        await AssertProblemAsync(owner, "https://example.com/a", "api", "code_reserved");
        await AssertProblemAsync(owner, "https://example.com/a", "no", "code_format_invalid");
    }

    [Fact]
    public async Task Custom_aliases_are_case_sensitive_and_unique()
    {
        using var owner = factory.CreateOwnerClient(factory.KeyA);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(owner, "https://example.com/upper", "Abcd")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(owner, "https://example.com/lower", "abcd")).StatusCode);

        var conflict = await PostAsync(owner, "https://example.com/again", "abcd");
        var body = await conflict.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("alias_taken", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Idempotency_key_replays_the_same_create_and_rejects_a_different_one()
    {
        using var owner = factory.CreateOwnerClient(factory.KeyA);
        using var first = Request("https://example.com/idem", "idem-alias");
        first.Headers.Add("Idempotency-Key", "same-key-001");
        using var replay = Request("https://example.com/idem", "idem-alias");
        replay.Headers.Add("Idempotency-Key", "same-key-001");
        using var changed = Request("https://example.com/other", "idem-alias");
        changed.Headers.Add("Idempotency-Key", "same-key-001");

        var created = await owner.SendAsync(first);
        var again = await owner.SendAsync(replay);
        var conflict = await owner.SendAsync(changed);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("true", again.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task Probes_and_the_api_document_are_available()
    {
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);

        var document = await client.GetStringAsync("/openapi/v1.json");
        Assert.Contains("X-Api-Key", document, StringComparison.Ordinal);
        Assert.Contains("302", document, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_supplied_correlation_id_is_echoed_and_a_bad_one_is_replaced()
    {
        using var client = factory.CreateClient();
        using var good = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        good.Headers.Add("X-Correlation-Id", "trace-123");
        using var bad = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        bad.Headers.Add("X-Correlation-Id", "bad id!");

        var goodResponse = await client.SendAsync(good);
        var badResponse = await client.SendAsync(bad);

        Assert.Equal("trace-123", goodResponse.Headers.GetValues("X-Correlation-Id").Single());
        var replacement = badResponse.Headers.GetValues("X-Correlation-Id").Single();
        Assert.DoesNotContain(" ", replacement, StringComparison.Ordinal);
        Assert.NotEqual("bad id!", replacement);
    }

    private static async Task<JsonElement> CreateAsync(HttpClient client, string url, string? alias = null)
    {
        var response = await PostAsync(client, url, alias);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>())!;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string url, string? alias) =>
        client.SendAsync(Request(url, alias));

    private static HttpRequestMessage Request(string url, string? alias) =>
        new(HttpMethod.Post, "/api/v1/links")
        {
            Content = JsonContent.Create(new { url, alias })
        };

    private static async Task AssertProblemAsync(HttpClient client, string url, string? alias, string code)
    {
        var response = await PostAsync(client, url, alias);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(code, body.GetProperty("code").GetString());
    }
}

public class RateLimitTests(TightWriteLimitFactory factory) : IClassFixture<TightWriteLimitFactory>
{
    [Fact]
    public async Task The_third_create_in_a_window_of_two_is_rejected()
    {
        using var owner = factory.CreateOwnerClient(factory.KeyA);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(owner, "https://example.com/r1")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(owner, "https://example.com/r2")).StatusCode);

        var limited = await PostAsync(owner, "https://example.com/r3");
        var body = await limited.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("rate_limited", body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(limited.Headers.RetryAfter?.ToString()));
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string url) =>
        client.PostAsJsonAsync("/api/v1/links", new { url });
}
