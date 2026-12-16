using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shortener.Infrastructure.Diagnostics;
using Shortener.Infrastructure.Options;
using Shortener.Infrastructure.Persistence;

namespace Shortener.Infrastructure.Analytics;

public readonly record struct ClickNotice(long LinkId, DateTimeOffset OccurredAt);

public interface IClickSink
{
    bool TryRecord(ClickNotice click);

    int Depth { get; }
}

/// <summary>
/// Bounded queue in Wait mode. TryWrite then returns false when the queue is full, so a
/// dropped click is visible. Drop mode reports success while discarding the item.
/// </summary>
public sealed class ChannelClickSink : IClickSink
{
    private readonly Channel<ClickNotice> _channel;

    public ChannelClickSink(int capacity)
    {
        _channel = Channel.CreateBounded<ClickNotice>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public ChannelReader<ClickNotice> Reader => _channel.Reader;

    public int Depth => _channel.Reader.CanCount ? _channel.Reader.Count : 0;

    public bool TryRecord(ClickNotice click)
    {
        try
        {
            return _channel.Writer.TryWrite(click);
        }
        catch (ChannelClosedException)
        {
            return false;
        }
    }

    public void Complete() => _channel.Writer.TryComplete();
}

public sealed class ClickWriter(
    ChannelClickSink sink,
    IServiceScopeFactory scopes,
    IOptionsMonitor<AnalyticsOptions> options,
    IShortenerTelemetry telemetry,
    ILogger<ClickWriter> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var first in sink.Reader.ReadAllAsync(stoppingToken))
            {
                var batch = new List<ClickNotice> { first };
                Drain(batch, Math.Max(1, options.CurrentValue.BatchSize) - 1);
                await PersistAsync(batch);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

        var leftover = new List<ClickNotice>();
        Drain(leftover, int.MaxValue);
        if (leftover.Count == 0)
        {
            return;
        }

        try
        {
            await PersistAsync(leftover);
        }
        catch (Exception exception)
        {
            telemetry.ClickPersistFailed(leftover.Count);
            logger.LogError(exception, "Dropped {Count} clicks while shutting down", leftover.Count);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        sink.Complete();
        await base.StopAsync(cancellationToken);
    }

    private void Drain(List<ClickNotice> batch, int maxAdditional)
    {
        var limit = maxAdditional == int.MaxValue ? int.MaxValue : batch.Count + maxAdditional;
        while (batch.Count < limit && sink.Reader.TryRead(out var next))
        {
            batch.Add(next);
        }
    }

    private async Task PersistAsync(List<ClickNotice> batch)
    {
        if (batch.Count == 0)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(options.CurrentValue.WriteTimeoutSeconds));
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var group in batch.GroupBy(click => click.LinkId))
            {
                var link = await db.Links.FirstOrDefaultAsync(x => x.Id == group.Key, timeout.Token);
                if (link is null)
                {
                    continue;
                }

                var notices = group.ToArray();
                link.ClickCount += notices.Length;
                foreach (var dayGroup in notices.GroupBy(notice => DateOnly.FromDateTime(notice.OccurredAt.UtcDateTime)))
                {
                    var row = await db.ClickDaily.FindAsync([link.Id, dayGroup.Key], timeout.Token);
                    var count = dayGroup.LongCount();
                    if (row is null)
                    {
                        db.ClickDaily.Add(new ClickDailyRecord
                        {
                            LinkId = link.Id,
                            Day = dayGroup.Key,
                            Count = count
                        });
                    }
                    else
                    {
                        row.Count += count;
                    }
                }
            }

            await db.SaveChangesAsync(timeout.Token);
            telemetry.ClickPersisted(batch.Count);
        }
        catch (Exception exception)
        {
            telemetry.ClickPersistFailed(batch.Count);
            logger.LogError(exception, "Failed to persist {Count} clicks", batch.Count);
        }
    }
}
