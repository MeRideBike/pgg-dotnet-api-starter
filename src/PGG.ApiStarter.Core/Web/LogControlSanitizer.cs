namespace PGG.ApiStarter.Core.Web;

/// <summary>
/// Shared control-character and Unicode bidi/line-separator sanitizer for logs and error summaries.
/// Truncates without splitting UTF-16 surrogate pairs.
/// </summary>
internal static class LogControlSanitizer
{
    public static bool IsUnsafeChar(char c) =>
        c < 0x20 || c == 0x7F || c is (>= '\u0080' and <= '\u009F')
            or '\u061C' or '\u200E' or '\u200F'
            or '\u2028' or '\u2029'
            or (>= '\u202A' and <= '\u202E')
            or (>= '\u2066' and <= '\u2069');

    public static string Sanitize(string? value, int maxLength, bool appendEllipsis = false)
    {
        if (string.IsNullOrEmpty(value) || maxLength <= 0)
            return string.Empty;

        bool truncated = value.Length > maxLength;
        int len = truncated ? maxLength : value.Length;
        if (truncated && len > 0 && char.IsHighSurrogate(value[len - 1]))
        {
            len--;
        }

        if (len == 0)
            return appendEllipsis && truncated ? "…" : string.Empty;

        char[] buffer = new char[len];
        for (int i = 0; i < len; i++)
        {
            char c = value[i];
            buffer[i] = IsUnsafeChar(c) ? ' ' : c;
        }

        return appendEllipsis && truncated ? $"{new string(buffer)}…" : new string(buffer);
    }
}
