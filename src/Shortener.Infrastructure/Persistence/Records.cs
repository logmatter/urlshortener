namespace Shortener.Infrastructure.Persistence;

public sealed class LinkRecord
{
    public long Id { get; set; }

    public string OwnerId { get; set; } = "";

    public string Code { get; set; } = "";

    public string TargetUrl { get; set; } = "";

    public bool IsActive { get; set; }

    public bool IsCustom { get; set; }

    public long ClickCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }
}

public sealed class IdempotencyRecord
{
    public long Id { get; set; }

    public string OwnerId { get; set; } = "";

    public string Key { get; set; } = "";

    public string RequestHash { get; set; } = "";

    public string Code { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ClickDailyRecord
{
    public long LinkId { get; set; }

    public DateOnly Day { get; set; }

    public long Count { get; set; }

    public LinkRecord? Link { get; set; }
}
