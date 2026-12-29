using System.Diagnostics.Metrics;
using ShopCart.WebKernel;

namespace ShopCart.Host.Tests;

/// <summary>
/// Lo que se anota en un instrumento del servicio con una etiqueta dada. El medidor es del proceso y otras clases corren a la vez, así que
/// se filtra por la etiqueta.
/// </summary>
internal sealed class Measurements : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly List<(double Value, string? Outcome)> _taken = [];

    public Measurements(string instrument, string tag, string value)
    {
        _listener.InstrumentPublished = (published, listener) =>
        {
            if (published.Meter.Name == ShopCartMetrics.MeterName && published.Name == instrument)
            {
                listener.EnableMeasurementEvents(published);
            }
        };
        _listener.SetMeasurementEventCallback<long>((_, measured, tags, _) => Take(measured, tags, tag, value));
        _listener.SetMeasurementEventCallback<double>((_, measured, tags, _) => Take(measured, tags, tag, value));
        _listener.Start();
    }

    public double Total
    {
        get
        {
            lock (_taken)
            {
                return _taken.Sum(taken => taken.Value);
            }
        }
    }

    public IReadOnlyList<string?> Outcomes
    {
        get
        {
            lock (_taken)
            {
                return [.. _taken.Select(taken => taken.Outcome)];
            }
        }
    }

    private void Take(double measured, ReadOnlySpan<KeyValuePair<string, object?>> tags, string tag, string value)
    {
        var matches = false;
        string? outcome = null;
        foreach (var (key, content) in tags)
        {
            matches |= key == tag && Equals(content, value);
            outcome = key == "outcome" ? content as string : outcome;
        }

        if (matches)
        {
            lock (_taken)
            {
                _taken.Add((measured, outcome));
            }
        }
    }

    public void Dispose() => _listener.Dispose();
}
