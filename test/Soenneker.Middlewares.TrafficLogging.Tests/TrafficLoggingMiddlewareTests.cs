using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Soenneker.Tests.HostedUnit;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Threading;

namespace Soenneker.Middlewares.TrafficLogging.Tests;

[ClassDataSource<Host>(Shared = SharedType.PerTestSession)]
public class TrafficLoggingMiddlewareTests : HostedUnitTest
{
    public TrafficLoggingMiddlewareTests(Host host) : base(host)
    {
    }

    [Test]
    public async ValueTask Response_body_larger_than_capture_limit_is_fully_forwarded(CancellationToken cancellationToken)
    {
        byte[] payload = new byte[64 * 1024];
        Random.Shared.NextBytes(payload);

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["TrafficLogging:LogResponseBody"] = "true"
            })
            .Build();

        RequestDelegate next = async context =>
        {
            context.Response.ContentType = "application/octet-stream";
            await context.Response.Body.WriteAsync(payload, cancellationToken: cancellationToken);
        };

        var middleware = new TrafficLoggingMiddleware(next, new EnabledLogger<TrafficLoggingMiddleware>(), configuration);
        var context = new DefaultHttpContext();
        await using var destination = new MemoryStream();
        context.Response.Body = destination;

        await middleware.Invoke(context);

        if (!destination.ToArray().AsSpan().SequenceEqual(payload))
            throw new InvalidOperationException("The response capture stream did not forward the complete response body.");
    }

    [Test]
    public async Task Sensitive_headers_are_redacted_and_ordinary_values_are_preserved()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["TrafficLogging:LogHeaders"] = "true";
        var logger = new EnabledLogger<TrafficLoggingMiddleware>();
        var middleware = new TrafficLoggingMiddleware(_ => Task.CompletedTask, logger, config);
        var context = new DefaultHttpContext();
        string[] sensitive = ["Authorization", "Proxy-Authorization", "Cookie", "Set-Cookie", "X-Api-Key", "Api-Key",
            "X-Auth-Token", "X-Access-Token", "X-CSRF-Token", "X-XSRF-Token", "client-KEY", "MySecret", "Api-Key-Id"];
        foreach (string name in sensitive)
            context.Request.Headers[name] = "hidden";
        context.Request.Headers["Accept"] = "application/json";
        context.Request.Headers["X-Multiple"] = new[] { "", "one\n", "", new string('x', 4096) };
        context.Request.Headers["X-Exact"] = new[] { "a", new string('b', 510) };
        string run = new string('\u00e9', 48);
        context.Request.Headers["X-Trace"] = "\u001b" + run + "\t" + run + "\u009f";

        await middleware.Invoke(context);

        Dictionary<string, string> headers = logger.RequestHeaders ?? throw new InvalidOperationException("Missing headers");
        foreach (string name in sensitive)
            await Assert.That(headers[name]).IsEqualTo("[REDACTED]");
        await Assert.That(headers["Accept"]).IsEqualTo("application/json");
        await Assert.That(headers["X-Multiple"]).IsEqualTo("one\\n," + new string('x', 507) + "...[truncated]");
        await Assert.That(headers["X-Exact"]).IsEqualTo("a," + new string('b', 510));
        await Assert.That(headers["X-Trace"]).IsEqualTo("\\u001b" + run + "\\t" + run + "\\u009f");
    }

    private sealed class EnabledLogger<T> : ILogger<T>
    {
        public Dictionary<string, string>? RequestHeaders { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> fields)
                foreach (var field in fields)
                    if (field.Key == "@Headers" && field.Value is Dictionary<string, string> headers)
                        RequestHeaders ??= headers;
        }
    }
}
