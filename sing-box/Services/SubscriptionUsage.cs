using System;
using System.Globalization;
using System.Net.Http.Headers;

namespace SingBoxConfigGUI.Services;

internal sealed record SubscriptionUsage(long Upload, long Download, long Total)
{
    // The sum of two valid counters can exceed long.MaxValue.
    internal decimal Used => (decimal)Upload + Download;
    internal long Remaining => (long)Math.Max(0, Total - Used);
    internal double UsedPercent => (double)Math.Min(100, 100 * Used / Total);

    internal static SubscriptionUsage? Parse(HttpResponseHeaders headers)
    {
        if (!headers.TryGetValues("Subscription-Userinfo", out var values)) return null;
        long? upload = null, download = null, total = null;
        foreach (string value in values)
        foreach (string field in value.Split(';', StringSplitOptions.TrimEntries))
        {
            var pair = field.Split('=', 2, StringSplitOptions.TrimEntries);
            string key = pair[0].ToLowerInvariant();
            if (key is not ("upload" or "download" or "total")) continue;
            if (pair.Length != 2 || !long.TryParse(pair[1], NumberStyles.None,
                    CultureInfo.InvariantCulture, out long bytes)) return null;
            switch (key)
            {
                case "upload" when upload == null: upload = bytes; break;
                case "download" when download == null: download = bytes; break;
                case "total" when total == null: total = bytes; break;
                default: return null;
            }
        }
        return upload.HasValue && download.HasValue && total > 0
            ? new(upload.Value, download.Value, total.Value) : null;
    }

    internal static string FormatBytes(decimal bytes) => bytes switch
    {
        >= 1_000_000_000_000 => $"{bytes / 1_000_000_000_000m:0.##} TB",
        >= 1_000_000_000 => $"{bytes / 1_000_000_000m:0.##} GB",
        >= 1_000_000 => $"{bytes / 1_000_000m:0.##} MB",
        >= 1_000 => $"{bytes / 1_000m:0.##} KB",
        _ => $"{bytes} B"
    };
}

internal sealed record SubscriptionStatus(SubscriptionUsage? Usage, DateTimeOffset? UpdatedAt, bool Failed);
