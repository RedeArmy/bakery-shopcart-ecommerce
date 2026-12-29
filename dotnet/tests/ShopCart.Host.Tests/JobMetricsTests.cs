using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ShopCart.WebKernel;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Lo que cada vuelta de un trabajo deja en las métricas, para poder avisar sin leer el log.</summary>
public sealed class JobMetricsTests
{
    [Fact]
    public async Task A_run_is_counted_and_timed_with_its_outcome()
    {
        using var runs = new Measurements("shopcart.job.runs", "job", nameof(SometimesFails));
        using var durations = new Measurements("shopcart.job.duration", "job", nameof(SometimesFails));
        var job = new SometimesFails();

        await job.RunOnceAsync(TestContext.Current.CancellationToken);
        job.Fails = true;
        await job.RunOnceAsync(TestContext.Current.CancellationToken);

        runs.Total.ShouldBe(2);
        runs.Outcomes.ShouldBe(["succeeded", "failed"]);
        durations.Outcomes.ShouldBe(["succeeded", "failed"]);
    }

    private sealed class SometimesFails() : RecurringJob(new ConfigurationBuilder().Build(), NullLogger.Instance)
    {
        public bool Fails { get; set; }

        protected override TimeSpan StartDelay => TimeSpan.Zero;

        public override Task RunAsync(CancellationToken cancellationToken) =>
            Fails ? Task.FromException(new InvalidOperationException("boom")) : Task.CompletedTask;

        protected override TimeSpan Every(IConfiguration settings) => TimeSpan.FromHours(1);
    }
}
