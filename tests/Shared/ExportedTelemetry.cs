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
/// <remarks>
/// The ASP.NET Core instrumentation listens to every host in the process, not only the one it is registered in: while
/// another test's host serves requests, its server spans reach this recorder too. So a test sends its requests through
/// <see cref="GetAsync"/>, each with its own trace id, and <see cref="Spans"/> holds only the spans of those traces.
/// </remarks>
public sealed class ExportedTelemetry
{
    /// <summary>A connection string of the right shape whose endpoints cannot exist.</summary>
    public const string UnreachableConnectionString =
        "InstrumentationKey=00000000-0000-0000-0000-000000000000;"
        + "IngestionEndpoint=https://ingestion.invalid/;LiveEndpoint=https://live.invalid/";

    private readonly ConcurrentQueue<ExportedSpan> _spans = new();
    private readonly ConcurrentQueue<string> _logs = new();
    private readonly ConcurrentDictionary<string, bool> _traces = new();

    /// <summary>The spans of the requests sent through <see cref="GetAsync"/>: their names and their tags.</summary>
    public IReadOnlyList<ExportedSpan> Spans => _spans.Where(s => _traces.ContainsKey(s.TraceId)).ToArray();

    /// <summary>Every log record recorded so far, as one line of text: category, message, attributes, exception.</summary>
    public IReadOnlyList<string> Logs => _logs.ToArray();

    /// <summary>
    /// Every span and log record recorded, whichever host's request made it, as text: a search for a value that must
    /// not be sent looks across all of them.
    /// </summary>
    public IEnumerable<string> AllText => _spans.Select(s => s.Text).Concat(Logs);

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

    /// <summary>
    /// Sends <c>GET <paramref name="path"/></c> with a W3C <c>traceparent</c> header naming a new trace, which the
    /// host's server span continues, so <see cref="Spans"/> holds that request's spans and no other host's.
    /// </summary>
    public async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, CancellationToken cancel)
    {
        var traceId = ActivityTraceId.CreateRandom().ToHexString();
        _traces[traceId] = true;
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        return await client.SendAsync(request, cancel);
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
            spans.Enqueue(new ExportedSpan(data.TraceId.ToHexString(), data.Source.Name, data.DisplayName, data.Kind, tags));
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

/// <summary>A span as the exporter would read it: its trace, its source, its name, its kind and its tags.</summary>
public sealed record ExportedSpan(
    string TraceId, string Source, string Name, ActivityKind Kind, IReadOnlyList<KeyValuePair<string, string?>> Tags)
{
    /// <summary>The tag's value, or null when the span has none.</summary>
    public string? Tag(string key) => Tags.FirstOrDefault(t => t.Key == key).Value;

    /// <summary>The span as one line of text.</summary>
    public string Text => $"{Source} {Name} {Kind} " + string.Join(" ", Tags.Select(t => $"{t.Key}={t.Value}"));
}
