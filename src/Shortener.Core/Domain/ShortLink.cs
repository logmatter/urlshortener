namespace Shortener.Core.Domain;

public enum LinkStatus
{
    Active,
    Disabled,
    Expired
}

public sealed class ShortLink
{
    private ShortLink()
    {
    }

    public long Id { get; private set; }

    public string OwnerId { get; private set; } = "";

    public string Code { get; private set; } = "";

    public string TargetUrl { get; private set; } = "";

    public bool IsActive { get; private set; }

    public bool IsCustom { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public static ShortLink Create(
        OwnerId owner,
        ShortCode code,
        TargetUrl target,
        bool isCustom,
        DateTimeOffset createdAt,
        DateTimeOffset? expiresAt) => new()
        {
            OwnerId = owner.Value,
            Code = code.Value,
            TargetUrl = target.AbsoluteUri,
            IsActive = true,
            IsCustom = isCustom,
            CreatedAt = createdAt,
            ExpiresAt = expiresAt
        };

    internal static ShortLink Restore(
        long id,
        string ownerId,
        string code,
        string targetUrl,
        bool isActive,
        bool isCustom,
        DateTimeOffset createdAt,
        DateTimeOffset? expiresAt) => new()
        {
            Id = id,
            OwnerId = ownerId,
            Code = code,
            TargetUrl = targetUrl,
            IsActive = isActive,
            IsCustom = isCustom,
            CreatedAt = createdAt,
            ExpiresAt = expiresAt
        };

    internal void AssignId(long id) => Id = id;

    public LinkStatus StatusAt(DateTimeOffset now)
    {
        // Disabled wins over expiry. The owner turned the link off; that is the fact a
        // caller can act on. Expiry is only meaningful while the link is still enabled.
        if (!IsActive)
        {
            return LinkStatus.Disabled;
        }

        return ExpiresAt is { } expiry && expiry <= now ? LinkStatus.Expired : LinkStatus.Active;
    }

    public bool IsResolvableAt(DateTimeOffset now) => StatusAt(now) == LinkStatus.Active;
}
