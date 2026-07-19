namespace BohemiaServerManager.Web.Components.Shared;

internal static class DisplayFormatters
{
    public static string FormatByteSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.##} {units[unit]}";
    }

    public static string FormatWholeMegabytes(long bytes) =>
        bytes <= 0 ? "-" : $"{bytes / 1024d / 1024d:0} MB";

    public static string FormatMegabytes(long bytes) =>
        bytes <= 0 ? "-" : $"{bytes / 1024d / 1024d:0.##} MB";

    public static string FormatRating(double? rating) =>
        rating is null ? "No rating" : $"{rating.Value:P0} rating";

    public static string FormatUptime(TimeSpan? uptime) =>
        uptime is null ? "-" : $"{(int)uptime.Value.TotalHours:00}:{uptime.Value.Minutes:00}:{uptime.Value.Seconds:00}";

    public static string TrimOneLine(string value, int maximumLength)
    {
        var clean = value.ReplaceLineEndings(" ").Trim();
        return clean.Length <= maximumLength ? clean : $"{clean[..maximumLength]}...";
    }
}
