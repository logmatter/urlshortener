using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Shortener.Core.Abstractions;
using Shortener.Core.Common;
using Shortener.Core.Contracts;
using Shortener.Core.Domain;
using Shortener.Core.Safety;

namespace Shortener.Core.Services;

public sealed class LinkService(
    ILinkRepository repository,
    IShortCodeGenerator codeGenerator,
    IUrlSafetyValidator safety,
    IClock clock,
    IShortenerSettings settings)
{
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromDays(3650);

    public async Task<Result<CreatedLink>> CreateAsync(
        OwnerId owner,
        CreateLinkRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var targetResult = TargetUrl.Create(request.Url);
        if (targetResult.IsFailure)
        {
            return Result.Failure<CreatedLink>(targetResult.Error);
        }

        var target = targetResult.Value;
        var safetyResult = safety.Validate(target);
        if (safetyResult.IsFailure)
        {
            return Result.Failure<CreatedLink>(safetyResult.Error);
        }

        var now = clock.UtcNow;
        if (request.ExpiresAt is { } expiry)
        {
            if (expiry <= now)
            {
                return Result.Failure<CreatedLink>(Error.Validation(
                    "expiry_not_future",
                    "expiresAt must be in the future."));
            }

            if (expiry - now > MaxLifetime)
            {
                return Result.Failure<CreatedLink>(Error.Validation(
                    "expiry_too_far",
                    "expiresAt cannot be more than 10 years ahead."));
            }
        }

        IdempotencyClaim? claim = null;
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var keyResult = IdempotencyKey.Create(idempotencyKey);
            if (keyResult.IsFailure)
            {
                return Result.Failure<CreatedLink>(keyResult.Error);
            }

            claim = new IdempotencyClaim(
                owner.Value,
                keyResult.Value.Value,
                Fingerprint(target, request.Alias, request.ExpiresAt));
        }

        return string.IsNullOrWhiteSpace(request.Alias)
            ? await CreateGeneratedAsync(owner, target, now, request.ExpiresAt, claim, cancellationToken)
            : await CreateAliasAsync(owner, request.Alias, target, now, request.ExpiresAt, claim, cancellationToken);
    }

    public async Task<Result<ResolvedLink>> ResolveAsync(string code, CancellationToken cancellationToken)
    {
        if (ShortCode.Create(code).IsFailure)
        {
            return Missing();
        }

        var link = await repository.GetByCodeAsync(code, cancellationToken);
        if (link is null)
        {
            return Missing();
        }

        var status = link.StatusAt(clock.UtcNow);
        if (status != LinkStatus.Active)
        {
            return Result.Failure<ResolvedLink>(status == LinkStatus.Expired
                ? Error.Gone("link_expired", "This link has expired.")
                : Error.Gone("link_disabled", "This link has been deactivated."));
        }

        var target = TargetUrl.Create(link.TargetUrl);
        if (target.IsFailure || safety.Validate(target.Value).IsFailure)
        {
            return Result.Failure<ResolvedLink>(Error.Gone(
                "link_blocked",
                "This link's destination is no longer allowed."));
        }

        return Result.Success(new ResolvedLink(link.Id, link.Code, link.TargetUrl));
    }

    public async Task<Result<LinkResponse>> GetAsync(
        OwnerId owner,
        string code,
        CancellationToken cancellationToken)
    {
        var link = await FindOwnedAsync(owner, code, cancellationToken);
        return link is null
            ? Result.Failure<LinkResponse>(MissingError())
            : Result.Success(ToResponse(link));
    }

    public async Task<Result<PagedResponse<LinkResponse>>> ListAsync(
        OwnerId owner,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var requestedPage = Math.Max(1, page ?? 1);
        var requestedSize = Math.Clamp(pageSize ?? settings.DefaultPageSize, 1, settings.MaxPageSize);
        var found = await repository.ListByOwnerAsync(owner.Value, requestedPage, requestedSize, cancellationToken);

        return Result.Success(new PagedResponse<LinkResponse>(
            found.Items.Select(ToResponse).ToArray(),
            found.PageNumber,
            found.PageSize,
            found.TotalCount));
    }

    public async Task<Result> DeactivateAsync(OwnerId owner, string code, CancellationToken cancellationToken)
    {
        if (ShortCode.Create(code).IsFailure)
        {
            return Result.Failure(MissingError());
        }

        var outcome = await repository.DeactivateAsync(code, owner.Value, cancellationToken);
        return outcome == DeactivateOutcome.NotFound
            ? Result.Failure(MissingError())
            : Result.Success();
    }

    private async Task<Result<CreatedLink>> CreateAliasAsync(
        OwnerId owner,
        string alias,
        TargetUrl target,
        DateTimeOffset now,
        DateTimeOffset? expiresAt,
        IdempotencyClaim? claim,
        CancellationToken cancellationToken)
    {
        var codeResult = ShortCode.Create(alias);
        if (codeResult.IsFailure)
        {
            return Result.Failure<CreatedLink>(codeResult.Error);
        }

        var link = ShortLink.Create(owner, codeResult.Value, target, isCustom: true, now, expiresAt);
        var outcome = await repository.AddAsync(link, claim, cancellationToken);
        return MapCreate(outcome, codeResult.Value.Value);
    }

    private async Task<Result<CreatedLink>> CreateGeneratedAsync(
        OwnerId owner,
        TargetUrl target,
        DateTimeOffset now,
        DateTimeOffset? expiresAt,
        IdempotencyClaim? claim,
        CancellationToken cancellationToken)
    {
        var attempts = Math.Max(1, settings.MaxGenerationAttempts);
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var code = codeGenerator.Next();
            if (ShortCode.IsReserved(code.Value))
            {
                continue;
            }

            var link = ShortLink.Create(owner, code, target, isCustom: false, now, expiresAt);
            var outcome = await repository.AddAsync(link, claim, cancellationToken);
            if (outcome.Kind is CreateLinkKind.CodeCollision)
            {
                continue;
            }

            return MapCreate(outcome, code.Value);
        }

        return Result.Failure<CreatedLink>(Error.Unavailable(
            "code_generation_exhausted",
            "Could not allocate a unique short code. Retry the request."));
    }

    private Result<CreatedLink> MapCreate(CreateLinkOutcome outcome, string code) => outcome.Kind switch
    {
        CreateLinkKind.Created when outcome.Link is not null =>
            Result.Success(new CreatedLink(ToResponse(outcome.Link), Replayed: false)),
        CreateLinkKind.Replay when outcome.Link is not null =>
            Result.Success(new CreatedLink(ToResponse(outcome.Link), Replayed: true)),
        CreateLinkKind.IdempotencyConflict =>
            Result.Failure<CreatedLink>(Error.Conflict(
                "idempotency_conflict",
                "This Idempotency-Key was already used with a different request.")),
        _ => Result.Failure<CreatedLink>(Error.Conflict(
            "alias_taken",
            $"The alias '{code}' is already in use."))
    };

    private async Task<ShortLink?> FindOwnedAsync(OwnerId owner, string code, CancellationToken cancellationToken)
    {
        if (ShortCode.Create(code).IsFailure)
        {
            return null;
        }

        var link = await repository.GetByCodeAsync(code, cancellationToken);
        return link is not null && string.Equals(link.OwnerId, owner.Value, StringComparison.Ordinal)
            ? link
            : null;
    }

    private LinkResponse ToResponse(ShortLink link) => new(
        link.Code,
        $"{settings.BaseUrl.TrimEnd('/')}/{link.Code}",
        link.TargetUrl,
        link.StatusAt(clock.UtcNow).ToString(),
        link.IsCustom,
        link.CreatedAt,
        link.ExpiresAt);

    private static Result<ResolvedLink> Missing() => Result.Failure<ResolvedLink>(MissingError());

    private static Error MissingError() => Error.NotFound("link_not_found", "No link exists for this code.");

    private static string Fingerprint(TargetUrl target, string? alias, DateTimeOffset? expiresAt)
    {
        var when = expiresAt?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture) ?? "";
        var payload = string.Join('\n', target.AbsoluteUri, alias?.Trim() ?? "", when);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }
}
