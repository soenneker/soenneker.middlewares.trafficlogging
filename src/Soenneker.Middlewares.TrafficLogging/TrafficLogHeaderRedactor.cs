using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using System;
using System.Collections.Generic;
using System.Buffers;

namespace Soenneker.Middlewares.TrafficLogging;

internal static class TrafficLogHeaderRedactor
{
    private static readonly SearchValues<string> _sensitiveFragments = SearchValues.Create(
        ["authorization", "cookie", "token", "secret", "api-key"], StringComparison.OrdinalIgnoreCase);

    public static Dictionary<string, string> Redact(IHeaderDictionary headers, int maxValueLength = 512)
    {
        var result = new Dictionary<string, string>(headers.Count, StringComparer.OrdinalIgnoreCase);

        // HeaderDictionary has a struct enumerator. Respect custom enumeration on derived types.
        if (headers.GetType() == typeof(HeaderDictionary))
        {
            foreach ((string key, StringValues value) in (HeaderDictionary)headers)
                result[key] = RedactValue(key, value, maxValueLength);
        }
        else
        {
            foreach ((string key, StringValues value) in headers)
                result[key] = RedactValue(key, value, maxValueLength);
        }

        return result;
    }

    private static string RedactValue(string key, StringValues value, int maxValueLength)
    {
        if (IsSensitive(key))
            return "[REDACTED]";

        return value.Count > 1 && maxValueLength <= 512
            ? SanitizeValues(value, Math.Max(0, maxValueLength))
            : TrafficLogSanitizer.Sanitize(value.ToString(), maxValueLength) ?? string.Empty;
    }

    private static string SanitizeValues(StringValues values, int limit)
    {
        // Keep the framework join for small headers that fit without truncation.
        if (values.Count <= 4)
        {
            int remaining = limit;
            foreach (string? entry in values)
            {
                if (string.IsNullOrEmpty(entry))
                    continue;
                if (entry.Length > remaining)
                {
                    if (remaining == limit)
                        return TrafficLogSanitizer.Sanitize(entry, limit)!;
                    return JoinPrefix(values, limit);
                }
                remaining -= entry.Length + 1;
            }

            return TrafficLogSanitizer.Sanitize(values.ToString(), limit)!;
        }

        return JoinPrefix(values, limit);
    }

    private static string JoinPrefix(StringValues values, int limit)
    {
        // StringValues skips empty entries. One extra character distinguishes an exact fit from truncation.
        Span<char> buffer = stackalloc char[limit + 1];
        int written = 0;
        foreach (string? value in values)
        {
            if (string.IsNullOrEmpty(value))
                continue;

            if (written != 0)
                buffer[written++] = ',';

            int count = Math.Min(buffer.Length - written, value.Length);
            value.AsSpan(0, count).CopyTo(buffer[written..]);
            written += count;
            if (written == buffer.Length)
                break;
        }

        return TrafficLogSanitizer.SanitizeJoined(buffer[..written], limit);
    }

    private static bool IsSensitive(string name) =>
        name.AsSpan().ContainsAny(_sensitiveFragments) || name.EndsWith("-key", StringComparison.OrdinalIgnoreCase);
}
