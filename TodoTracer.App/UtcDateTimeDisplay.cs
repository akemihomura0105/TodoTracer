using System.Globalization;

namespace TodoTracer.App;

internal static class UtcDateTimeDisplay
{
    /// <summary>UTC 显示为 ISO 风格整秒（无小数秒），使用不变区域性。</summary>
    public static string FormatIsoSeconds(DateTime utc) =>
        utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
}
