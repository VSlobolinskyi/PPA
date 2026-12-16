using System.Collections.Concurrent;
using System.Diagnostics;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using PpaSettlement.Api.Telemetry;

namespace PpaSettlement.Testing;

/// <summary>
/// Turns a test host's telemetry on, with a connection string to an ingestion endpoint under the reserved
/// <c>.invalid</c> domain, so nothing leaves the machine; and keeps, as text, every span and log record that reaches
/// the exporter's pipelines, after the host's own filters, so a test reads what would be sent.
/// </summary>
public sealed class ExportedTelemetry
{
    /// <summary>A connection string of the right shape whose endpoints cannot exist.</summary>
    public const string UnreachableConnectionString =
        "InstrumentationKey=00000000-0000-0000-0000-000000000000;"
        + "IngestionEndpoint=https://ingestion.invalid/;LiveEndpoint=https://live.invalid/";

    private readonly ConcurrentQueue<ExportedSpan> _spans = new();
    private readonly ConcurrentQueue<string> _logs = new();

    /// <summary>Every span recorded so far: its name and its tags.</summary>
    public IReadOnlyList<ExportedSpan> Spans => _spans.ToArray();

    /// <summary>Every log record recorded so far, as one line of text: category, message, attributes, exception.</summary>
    public IReadOnlyList<string> Logs => _logs.ToArray();

    /// <summary>Every span and log record as text, for a search across all of them.</summary>
    public IEnumerable<string> AllText => Spans.Select(s => s.Text).Concat(Logs);

    /// <summary>
    /// Sets the connection string on <paramref name="builder"/>, turns off the exporter's offline storage (a failed
    /// send would otherwise be written to disk), keeps every trace (the distribution's default sampler keeps a share
    /// that varies with the rate, so a span a test waits for could be dropped), and records what the exporter would
    /// send.
    /// </summary>
    public void Enable(IWebHostBuilder builder)
    {
        builder.UseSetting(TelemetryRegistration.ConnectionStringKey, UnreachableConnectionString);
        builder.ConfigureTestServices(services =>
        {
            services.Configure<AzureMonitorOptions>(options =>
            {
                options.DisableOfflineStorage = true;
                options.SamplingRatio = 1.0F;
                options.TracesPerSecond = null;
            });
            services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(new SpanCapture(_spans)));
            services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddProcessor(new LogCapture(_logs)));
        });
    }

    /// <summary>Waits, up to five seconds, for a span <paramref name="match"/> accepts: a server span ends after its response.</summary>
    public async Task<ExportedSpan> WaitForSpanAsync(Func<ExportedSpan, bool> match, CancellationToken cancel)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var found = Spans.FirstOrDefault(match);
            if (found is not null)
            {
                return found;
            }
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("no such span was recorded; spans: " + string.Join(" | ", Spans.Select(s => s.Text)));
            }
            await Task.Delay(50, cancel);
        }
    }

    private sealed class SpanCapture(ConcurrentQueue<ExportedSpan> spans) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data)
        {
            var tags = data.TagObjects
                .Concat(data.Events.SelectMany(e => e.Tags))
                .Select(t => new KeyValuePair<string, string?>(t.Key, Convert.ToString(t.Value, System.Globalization.CultureInfo.InvariantCulture)))
                .ToList();
            spans.Enqueue(new ExportedSpan(data.Source.Name, data.DisplayName, data.Kind, tags));
        }
    }

    private sealed class LogCapture(ConcurrentQueue<string> logs) : BaseProcessor<LogRecord>
    {
        // A log record is reused once processed, so its text is copied now.
        public override void OnEnd(LogRecord data)
        {
            var attributes = data.Attributes?.Select(a => $"{a.Key}={a.Value}") ?? [];
            logs.Enqueue(string.Join(" ",
                new[] { data.CategoryName, data.FormattedMessage, data.Body, data.Exception?.ToString() }.Concat(attributes)));
        }
    }
}

/// <summary>A span as the exporter would read it: its source, its name, its kind and its tags.</summary>
public sealed record ExportedSpan(string Source, string Name, ActivityKind Kind, IReadOnlyList<KeyValuePair<string, string?>> Tags)
{
    /// <summary>The tag's value, or null when the span has none.</summary>
    public string? Tag(string key) => Tags.FirstOrDefault(t => t.Key == key).Value;

    /// <summary>The span as one line of text.</summary>
    public string Text => $"{Source} {Name} {Kind} " + string.Join(" ", Tags.Select(t => $"{t.Key}={t.Value}"));
}
