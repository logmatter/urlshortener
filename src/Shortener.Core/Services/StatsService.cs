using Shortener.Core.Abstractions;
using Shortener.Core.Common;
using Shortener.Core.Contracts;
using Shortener.Core.Domain;

namespace Shortener.Core.Services;

public sealed class StatsService(IStatsRepository repository, IClock clock)
{
    public async Task<Result<StatsResponse>> GetAsync(
        OwnerId owner,
        string code,
        DateOnly? from,
        DateOnly? to,
        CancellationToken cancellationToken)
    {
        if (ShortCode.Create(code).IsFailure)
        {
            return Result.Failure<StatsResponse>(Error.NotFound("link_not_found", "No link exists for this code."));
        }

        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        var end = to ?? today;
        var start = from ?? end.AddDays(-29);

        if (end < start)
        {
            return Result.Failure<StatsResponse>(Error.Validation(
                "range_inverted",
                "`to` must be on or after `from`."));
        }

        if (end.DayNumber - start.DayNumber > 366)
        {
            return Result.Failure<StatsResponse>(Error.Validation(
                "range_too_wide",
                "The stats range cannot exceed 366 days."));
        }

        var snapshot = await repository.GetAsync(owner.Value, code, start, end, cancellationToken);
        if (snapshot is null)
        {
            return Result.Failure<StatsResponse>(Error.NotFound("link_not_found", "No link exists for this code."));
        }

        var days = snapshot.Days.Select(day => new DayClicks(day.Day, day.Clicks)).ToArray();
        return Result.Success(new StatsResponse(
            snapshot.Code,
            snapshot.TotalClicks,
            days.Sum(day => day.Clicks),
            start,
            end,
            days));
    }
}
