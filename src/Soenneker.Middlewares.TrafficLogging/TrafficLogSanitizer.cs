using System;
using System.Buffers;

namespace Soenneker.Middlewares.TrafficLogging;

internal static class TrafficLogSanitizer
{
    // C0 and C1 control characters, including DEL.
    private static readonly SearchValues<char> _controls = SearchValues.Create(
        "\u0000\u0001\u0002\u0003\u0004\u0005\u0006\u0007\u0008\u0009\u000a\u000b\u000c\u000d\u000e\u000f" +
        "\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001a\u001b\u001c\u001d\u001e\u001f" +
        "\u007f\u0080\u0081\u0082\u0083\u0084\u0085\u0086\u0087\u0088\u0089\u008a\u008b\u008c\u008d\u008e\u008f\u0090\u0091\u0092\u0093\u0094\u0095\u0096\u0097\u0098\u0099\u009a\u009b\u009c\u009d\u009e\u009f");

    public static string? Sanitize(string? value, int maxLength = 4096)
    {
        if (string.IsNullOrEmpty(value))
            return value;

        const string suffix = "...[truncated]";
        int length = Math.Clamp(maxLength, 0, value.Length);
        ReadOnlySpan<char> source = value.AsSpan(0, length);
        int first = source.IndexOfAnyExceptInRange(' ', '~');
        if (first >= 0 && source[first] > '~')
        {
            ReadOnlySpan<char> remaining = source[first..];
            int low = remaining.IndexOfAnyInRange('\0', '\u001f');
            int high = remaining.IndexOfAnyInRange('\u007f', '\u009f');
            int control = low < 0 ? high : high < 0 ? low : Math.Min(low, high);
            first = control < 0 ? -1 : first + control;
        }

        if (first < 0)
            return length == value.Length ? value : string.Concat(source, suffix);

        int end = source.LastIndexOfAny(_controls) + 1;
        int size = length == value.Length ? length : checked(length + suffix.Length);
        foreach (char c in source[first..end])
        {
            if (char.IsControl(c))
                size = checked(size + (c is '\r' or '\n' or '\t' ? 1 : 5));
        }

        return string.Create(size, (value, first, length, end), static (output, state) =>
        {
            ReadOnlySpan<char> input = state.value.AsSpan(0, state.length);
            input[..state.first].CopyTo(output);
            int index = state.first;
            const string hex = "0123456789abcdef";
            foreach (char c in input[state.first..state.end])
            {
                if (!char.IsControl(c))
                {
                    output[index++] = c;
                    continue;
                }

                output[index++] = '\\';
                if (c is '\r' or '\n' or '\t')
                    output[index++] = c == '\r' ? 'r' : c == '\n' ? 'n' : 't';
                else
                {
                    output[index++] = 'u';
                    output[index++] = '0';
                    output[index++] = '0';
                    output[index++] = hex[c >> 4];
                    output[index++] = hex[c & 15];
                }
            }

            input[state.end..].CopyTo(output[index..]);
            if (state.length < state.value.Length)
                suffix.CopyTo(output[^suffix.Length..]);
        });
    }
}
