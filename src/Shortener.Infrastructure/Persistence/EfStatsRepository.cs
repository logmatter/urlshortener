using Microsoft.EntityFrameworkCore;
using Shortener.Core.Abstractions;

namespace Shortener.Infrastructure.Persistence;

public sealed class EfStatsRepository(AppDbContext db) : IStatsRepository
{
    public async Task<StatsSnapshot?> GetAsync(
        string ownerId,
        string code,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        var link = await db.Links.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Code == code && x.OwnerId == ownerId, cancellationToken);
        if (link is null)
        {
            return null;
        }

        var days = await db.ClickDaily.AsNoTracking()
            .Where(x => x.LinkId == link.Id && x.Day >= from && x.Day <= to)
            .OrderBy(x => x.Day)
            .Select(x => new DayCount(x.Day, x.Count))
            .ToListAsync(cancellationToken);

        return new StatsSnapshot(link.Code, link.ClickCount, days);
    }
}
