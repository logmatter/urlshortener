namespace Shortener.Core.Contracts;

public sealed record CreateLinkRequest(string Url, string? Alias, DateTimeOffset? ExpiresAt);

public sealed record LinkResponse(
    string Code,
    string ShortUrl,
    string TargetUrl,
    string Status,
    bool IsCustom,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt);

public sealed record CreatedLink(LinkResponse Link, bool Replayed);

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record ResolvedLink(long LinkId, string Code, string TargetUrl);

public sealed record ResolveResponse(string Url);

public sealed record StatsResponse(
    string Code,
    long TotalClicks,
    long ClicksInRange,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<DayClicks> ClicksByDay);

public sealed record DayClicks(DateOnly Day, long Clicks);
