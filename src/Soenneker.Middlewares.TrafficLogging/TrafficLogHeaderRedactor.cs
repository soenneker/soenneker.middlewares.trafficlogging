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

        foreach ((string key, StringValues value) in headers)
        {
            if (IsSensitive(key))
            {
                result[key] = "[REDACTED]";
                continue;
            }

            result[key] = TrafficLogSanitizer.Sanitize(value.ToString(), maxValueLength) ?? string.Empty;
        }

        return result;
    }

    private static bool IsSensitive(string name) =>
        name.AsSpan().ContainsAny(_sensitiveFragments) || name.EndsWith("-key", StringComparison.OrdinalIgnoreCase);
}
