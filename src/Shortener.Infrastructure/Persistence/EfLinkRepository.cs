using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Shortener.Core.Abstractions;
using Shortener.Core.Domain;

namespace Shortener.Infrastructure.Persistence;

public interface ILinkStore : ILinkRepository;

public sealed class EfLinkRepository(AppDbContext db) : ILinkStore
{
    public async Task<ShortLink?> GetByCodeAsync(string code, CancellationToken cancellationToken)
    {
        var record = await db.Links.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code, cancellationToken);
        return record is null ? null : Map(record);
    }

    public async Task<CreateLinkOutcome> AddAsync(
        ShortLink link,
        IdempotencyClaim? claim,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            if (claim is not null)
            {
                var existing = await db.IdempotencyKeys.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.OwnerId == claim.Value.OwnerId && x.Key == claim.Value.Key, cancellationToken);
                if (existing is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return await ReplayAsync(existing, claim.Value, cancellationToken);
                }
            }

            var record = new LinkRecord
            {
                OwnerId = link.OwnerId,
                Code = link.Code,
                TargetUrl = link.TargetUrl,
                IsActive = link.IsActive,
                IsCustom = link.IsCustom,
                CreatedAt = link.CreatedAt,
                ExpiresAt = link.ExpiresAt
            };
            db.Links.Add(record);

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (IsUniqueViolation(exception))
            {
                await AbandonAsync(transaction, cancellationToken);
                return link.IsCustom ? CreateLinkOutcome.AliasTaken() : CreateLinkOutcome.CodeCollision();
            }

            link.AssignId(record.Id);

            if (claim is not null)
            {
                db.IdempotencyKeys.Add(new IdempotencyRecord
                {
                    OwnerId = claim.Value.OwnerId,
                    Key = claim.Value.Key,
                    RequestHash = claim.Value.RequestHash,
                    Code = link.Code,
                    CreatedAt = link.CreatedAt
                });

                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException exception) when (IsUniqueViolation(exception))
                {
                    await AbandonAsync(transaction, cancellationToken);
                    var winner = await db.IdempotencyKeys.AsNoTracking().FirstAsync(
                        x => x.OwnerId == claim.Value.OwnerId && x.Key == claim.Value.Key,
                        cancellationToken);
                    return await ReplayAsync(winner, claim.Value, cancellationToken);
                }
            }

            await transaction.CommitAsync(cancellationToken);
            return CreateLinkOutcome.Created(link);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<DeactivateOutcome> DeactivateAsync(
        string code,
        string ownerId,
        CancellationToken cancellationToken)
    {
        var record = await db.Links.FirstOrDefaultAsync(
            x => x.Code == code && x.OwnerId == ownerId,
            cancellationToken);
        if (record is null)
        {
            return DeactivateOutcome.NotFound;
        }

        if (!record.IsActive)
        {
            return DeactivateOutcome.AlreadyInactive;
        }

        record.IsActive = false;
        await db.SaveChangesAsync(cancellationToken);
        return DeactivateOutcome.Deactivated;
    }

    public async Task<Page<ShortLink>> ListByOwnerAsync(
        string ownerId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = db.Links.AsNoTracking().Where(x => x.OwnerId == ownerId);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new Page<ShortLink>(items.Select(Map).ToArray(), page, pageSize, total);
    }

    private async Task<CreateLinkOutcome> ReplayAsync(
        IdempotencyRecord existing,
        IdempotencyClaim claim,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(existing.RequestHash, claim.RequestHash, StringComparison.Ordinal))
        {
            return CreateLinkOutcome.IdempotencyConflict();
        }

        var link = await GetByCodeAsync(existing.Code, cancellationToken);
        if (link is null || !string.Equals(link.OwnerId, claim.OwnerId, StringComparison.Ordinal))
        {
            return CreateLinkOutcome.IdempotencyConflict();
        }

        return CreateLinkOutcome.Replay(link);
    }

    private async Task AbandonAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await transaction.RollbackAsync(cancellationToken);
    }

    private static bool IsUniqueViolation(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (current is DbException { SqlState: "23505" })
            {
                return true;
            }
        }

        return false;
    }

    private static ShortLink Map(LinkRecord record) => ShortLink.Restore(
        record.Id,
        record.OwnerId,
        record.Code,
        record.TargetUrl,
        record.IsActive,
        record.IsCustom,
        record.CreatedAt,
        record.ExpiresAt);
}
