using Shortener.Core.Domain;

namespace Shortener.Core.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface IShortCodeGenerator
{
    ShortCode Next();
}

public interface IShortenerSettings
{
    string BaseUrl { get; }

    int CodeLength { get; }

    int MaxGenerationAttempts { get; }

    int DefaultPageSize { get; }

    int MaxPageSize { get; }
}

public interface ISecuritySettings
{
    bool AllowPrivateNetworkTargets { get; }

    IReadOnlyList<string> DeniedHosts { get; }
}

public readonly record struct IdempotencyClaim(string OwnerId, string Key, string RequestHash);

public enum CreateLinkKind
{
    Created,
    Replay,
    AliasTaken,
    CodeCollision,
    IdempotencyConflict
}

public sealed record CreateLinkOutcome(CreateLinkKind Kind, ShortLink? Link)
{
    public static CreateLinkOutcome Created(ShortLink link) => new(CreateLinkKind.Created, link);

    public static CreateLinkOutcome Replay(ShortLink link) => new(CreateLinkKind.Replay, link);

    public static CreateLinkOutcome AliasTaken() => new(CreateLinkKind.AliasTaken, null);

    public static CreateLinkOutcome CodeCollision() => new(CreateLinkKind.CodeCollision, null);

    public static CreateLinkOutcome IdempotencyConflict() => new(CreateLinkKind.IdempotencyConflict, null);
}

public enum DeactivateOutcome
{
    Deactivated,
    AlreadyInactive,
    NotFound
}

public sealed record Page<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount);

public sealed record DayCount(DateOnly Day, long Clicks);

public sealed record StatsSnapshot(string Code, long TotalClicks, IReadOnlyList<DayCount> Days);

public interface ILinkRepository
{
    Task<ShortLink?> GetByCodeAsync(string code, CancellationToken cancellationToken);

    Task<CreateLinkOutcome> AddAsync(ShortLink link, IdempotencyClaim? claim, CancellationToken cancellationToken);

    Task<DeactivateOutcome> DeactivateAsync(string code, string ownerId, CancellationToken cancellationToken);

    Task<Page<ShortLink>> ListByOwnerAsync(string ownerId, int page, int pageSize, CancellationToken cancellationToken);
}

public interface IStatsRepository
{
    Task<StatsSnapshot?> GetAsync(
        string ownerId,
        string code,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken);
}
