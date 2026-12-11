using System.Text;
using BohemiaServerManager.Core.Enums;

namespace BohemiaServerManager.Web.Components.Shared;

/// <summary>User-facing names for enum values, so the UI never shows identifiers like "UpdateServer".</summary>
internal static class DisplayNames
{
    public static string Of(Enum value) => value switch
    {
        ScheduledActionKind.UpdateServer => "Update server",
        ScheduledActionKind.UpdateMods => "Update mods",
        ScheduledActionKind.ValidateFiles => "Validate files",
        ScheduledActionKind.CreateBackup => "Create backup",
        ScheduledActionKind.DeleteOldBackups => "Delete old backups",
        ScheduledActionKind.SendRestartWarning => "Send restart warning",
        ServerRuntimeState.Running => "Online",
        ServerRuntimeState.Stopped => "Offline",
        ServerUpdateStatus.Current => "Up to date",
        ServerUpdateStatus.Pending => "Update pending",
        ServerUpdateStatus.Failed => "Update failed",
        _ => Humanize(value.ToString())
    };

    public static string Of<TEnum>(TEnum? value) where TEnum : struct, Enum =>
        value is null ? "-" : Of(value.Value);

    public static string Of(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "-" : Humanize(value);

    /// <summary>"1 mod", "3 mods". English-only UI, so one/other is enough.</summary>
    public static string Count(long count, string singular, string? plural = null) =>
        $"{count:N0} {(count == 1 ? singular : plural ?? singular + "s")}";

    /// <summary>"UpdateServer" becomes "Update server".</summary>
    public static string Humanize(string identifier)
    {
        var builder = new StringBuilder(identifier.Length + 4);
        for (var i = 0; i < identifier.Length; i++)
        {
            var c = identifier[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(identifier[i - 1]))
            {
                builder.Append(' ').Append(char.ToLowerInvariant(c));
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }
}
