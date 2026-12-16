using System.Diagnostics.Metrics;

namespace Shortener.Infrastructure.Diagnostics;

public interface IShortenerTelemetry
{
    void CacheLookup(string result);

    void ClickEnqueued();

    void ClickDropped();

    void ClickPersisted(int count);

    void ClickPersistFailed(int count);

    void LinkCreated(bool custom);

    void Resolved(string result);
}

public sealed class ShortenerTelemetry : IShortenerTelemetry, IDisposable
{
    private readonly Meter _meter = new("Shortener");
    private readonly Counter<long> _cacheLookups;
    private readonly Counter<long> _clicksEnqueued;
    private readonly Counter<long> _clicksDropped;
    private readonly Counter<long> _clicksPersisted;
    private readonly Counter<long> _clicksPersistFailed;
    private readonly Counter<long> _linksCreated;
    private readonly Counter<long> _resolutions;

    public ShortenerTelemetry()
    {
        _cacheLookups = _meter.CreateCounter<long>("shortener.cache.lookups");
        _clicksEnqueued = _meter.CreateCounter<long>("shortener.clicks.enqueued");
        _clicksDropped = _meter.CreateCounter<long>("shortener.clicks.dropped");
        _clicksPersisted = _meter.CreateCounter<long>("shortener.clicks.persisted");
        _clicksPersistFailed = _meter.CreateCounter<long>("shortener.clicks.persist_failed");
        _linksCreated = _meter.CreateCounter<long>("shortener.links.created");
        _resolutions = _meter.CreateCounter<long>("shortener.resolutions");
    }

    public void CacheLookup(string result) => _cacheLookups.Add(1, new KeyValuePair<string, object?>("result", result));

    public void ClickEnqueued() => _clicksEnqueued.Add(1);

    public void ClickDropped() => _clicksDropped.Add(1);

    public void ClickPersisted(int count) => _clicksPersisted.Add(count);

    public void ClickPersistFailed(int count) => _clicksPersistFailed.Add(count);

    public void LinkCreated(bool custom) =>
        _linksCreated.Add(1, new KeyValuePair<string, object?>("custom", custom));

    public void Resolved(string result) => _resolutions.Add(1, new KeyValuePair<string, object?>("result", result));

    public void Dispose() => _meter.Dispose();
}
