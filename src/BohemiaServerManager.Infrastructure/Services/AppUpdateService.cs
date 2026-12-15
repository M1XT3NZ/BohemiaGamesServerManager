using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using BohemiaServerManager.Core.Abstractions;
using Microsoft.Extensions.Configuration;

namespace BohemiaServerManager.Infrastructure.Services;

public enum AppUpdateSource
{
    Branch,
    Release
}

public sealed record AppUpdateInstalledVersion(string Version, string? Commit, string? Description, DateTimeOffset? DeployedAt);

public sealed record AppUpdateStatus(
    string State,
    string Message,
    DateTimeOffset? UpdatedAt,
    string? Version,
    string? RequestedBy,
    string? LogFile);

public sealed record AppUpdateAvailability(
    AppUpdateSource Source,
    string Version,
    string? Commit,
    string Description,
    DateTimeOffset? PublishedAt,
    string Url,
    bool IsNewer);

public sealed record AppUpdateOverview(
    bool UpdaterInstalled,
    string WorkDirectory,
    string Repository,
    string Branch,
    AppUpdateInstalledVersion Installed,
    AppUpdateStatus? Status,
    bool RequestPending,
    IReadOnlyList<string> RecentLog);

/// <summary>
/// In-app side of the updater. The web app cannot replace its own files (and should not run with the
/// rights to do so), so it only reads the updater's state files and drops a request file. The SYSTEM
/// scheduled task installed by deploy/windows/Update-BSM.ps1 -Install picks the request up and performs
/// the update, backup and rollback.
/// </summary>
public sealed class AppUpdateService(IConfiguration configuration, string contentRootPath, IAuditWriter auditWriter)
{
    private static readonly HttpClient GitHub = CreateGitHubClient();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public string WorkDirectory => Path.GetFullPath(
        configuration["Updates:WorkDirectory"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(contentRootPath, "..", "updates"));

    public string Repository => configuration["Updates:Repository"] is { Length: > 0 } repository
        ? repository
        : "M1XT3NZ/BohemiaGamesServerManager";

    public string Branch => configuration["Updates:Branch"] is { Length: > 0 } branch ? branch : "master";

    private string RequestFile => Path.Combine(WorkDirectory, "requests", "request.json");

    public async Task<AppUpdateOverview> GetOverviewAsync(CancellationToken cancellationToken)
    {
        var updaterInfo = Path.Combine(WorkDirectory, "updater.json");
        var status = await ReadJsonAsync<AppUpdateStatus>(Path.Combine(WorkDirectory, "status.json"), cancellationToken);
        return new AppUpdateOverview(
            File.Exists(updaterInfo),
            WorkDirectory,
            Repository,
            Branch,
            await GetInstalledVersionAsync(cancellationToken),
            status,
            File.Exists(RequestFile),
            await ReadLogTailAsync(status?.LogFile, cancellationToken));
    }

    public async Task<AppUpdateAvailability> CheckAsync(AppUpdateSource source, CancellationToken cancellationToken)
    {
        var installed = await GetInstalledVersionAsync(cancellationToken);
        if (source == AppUpdateSource.Release)
        {
            using var release = await GetJsonAsync($"repos/{Repository}/releases/latest", cancellationToken);
            var root = release.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            var version = $"release@{tag}";
            return new AppUpdateAvailability(
                source,
                version,
                null,
                root.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } n ? n : tag,
                root.TryGetProperty("published_at", out var published) && published.TryGetDateTimeOffset(out var p) ? p : null,
                root.GetProperty("html_url").GetString() ?? "",
                !string.Equals(installed.Version, version, StringComparison.OrdinalIgnoreCase));
        }

        using var commitDocument = await GetJsonAsync($"repos/{Repository}/commits/{Uri.EscapeDataString(Branch)}", cancellationToken);
        var commitRoot = commitDocument.RootElement;
        var sha = commitRoot.GetProperty("sha").GetString() ?? "";
        var commit = commitRoot.GetProperty("commit");
        var message = commit.GetProperty("message").GetString() ?? "";
        var date = commit.GetProperty("committer").TryGetProperty("date", out var committed) && committed.TryGetDateTimeOffset(out var d) ? d : (DateTimeOffset?)null;
        var isNewer = installed.Commit is null
            || !sha.StartsWith(installed.Commit, StringComparison.OrdinalIgnoreCase) && !installed.Commit.StartsWith(sha, StringComparison.OrdinalIgnoreCase);
        return new AppUpdateAvailability(
            source,
            $"{Branch}@{sha[..Math.Min(7, sha.Length)]}",
            sha,
            message.Split('\n')[0].Trim(),
            date,
            commitRoot.GetProperty("html_url").GetString() ?? "",
            isNewer);
    }

    public async Task RequestUpdateAsync(AppUpdateSource source, string? tag, string? userId, string? userName, CancellationToken cancellationToken)
    {
        if (!File.Exists(Path.Combine(WorkDirectory, "updater.json")))
        {
            throw new InvalidOperationException("The updater is not installed. Run deploy\\windows\\Update-BSM.ps1 -Install on the server once.");
        }

        if (File.Exists(RequestFile))
        {
            throw new InvalidOperationException("An update is already queued.");
        }

        var request = new
        {
            Source = source.ToString(),
            Tag = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim(),
            RequestedBy = userName,
            RequestedAt = DateTimeOffset.UtcNow
        };
        var temp = RequestFile + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(request), cancellationToken);
        File.Move(temp, RequestFile, overwrite: true);
        await auditWriter.WriteAsync(userId, "RequestManagerUpdate", source == AppUpdateSource.Release ? $"Release {tag ?? "latest"}" : $"Branch {Branch}", "Queued", cancellationToken);
    }

    public Task CancelRequestAsync(string? userId, CancellationToken cancellationToken)
    {
        if (File.Exists(RequestFile))
        {
            File.Delete(RequestFile);
        }

        return auditWriter.WriteAsync(userId, "CancelManagerUpdate", "Queued update", "Cancelled", cancellationToken);
    }

    private async Task<AppUpdateInstalledVersion> GetInstalledVersionAsync(CancellationToken cancellationToken)
    {
        var deployed = await ReadJsonAsync<AppUpdateInstalledVersion>(Path.Combine(WorkDirectory, "deployed.json"), cancellationToken);
        if (deployed is not null)
        {
            return deployed;
        }

        // Not deployed by the updater yet: fall back to the commit the SDK stamps into the assembly
        // ("1.0.0+<sha>") when it was built from a git checkout.
        var informational = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var plus = informational?.IndexOf('+') ?? -1;
        var commit = plus >= 0 ? informational![(plus + 1)..] : null;
        return new AppUpdateInstalledVersion(
            commit is { Length: >= 7 } ? $"build@{commit[..7]}" : informational ?? "unknown",
            commit,
            "Installed manually",
            null);
    }

    private static async Task<IReadOnlyList<string>> ReadLogTailAsync(string? logFile, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(logFile) || !File.Exists(logFile))
        {
            return [];
        }

        try
        {
            await using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var lines = (await reader.ReadToEndAsync(cancellationToken)).Split('\n');
            return lines
                .Select(x => x.TrimEnd('\r'))
                .Where(x => !string.IsNullOrWhiteSpace(x) && !x.StartsWith("**********", StringComparison.Ordinal))
                .TakeLast(40)
                .ToArray();
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static async Task<T?> ReadJsonAsync<T>(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return default;
        }

        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    private static async Task<JsonDocument> GetJsonAsync(string relativeUrl, CancellationToken cancellationToken)
    {
        using var response = await GitHub.GetAsync(relativeUrl, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"GitHub answered {(int)response.StatusCode} for {relativeUrl}.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    private static HttpClient CreateGitHubClient()
    {
        var client = new HttpClient { BaseAddress = new Uri("https://api.github.com/"), Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BohemiaServerManager", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}
