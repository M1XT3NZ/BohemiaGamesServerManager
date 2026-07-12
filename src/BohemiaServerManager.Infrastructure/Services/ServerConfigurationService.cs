using System.Text.Json;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class ServerConfigurationService(ApplicationDbContext dbContext)
{
    public async Task<string> ReadAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var path = GetConfigurationPath(server);
        return File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : "";
    }

    public async Task<ConfigurationValidationResult> SaveAsync(Guid serverId, string content, string? userId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var validation = Validate(server, content);
        if (!validation.IsValid)
        {
            return validation;
        }

        Directory.CreateDirectory(server.ConfigurationDirectory);
        var path = GetConfigurationPath(server);
        if (File.Exists(path))
        {
            await CreateRevisionAsync(server, await File.ReadAllTextAsync(path, cancellationToken), "Before manual save", userId, cancellationToken);
        }

        await File.WriteAllTextAsync(path, content, cancellationToken);
        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "ConfigurationSaved",
            Severity = "Information",
            Message = "Configuration was saved."
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return validation;
    }

    public async Task<string> ResetToDefaultAsync(Guid serverId, string? userId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        Directory.CreateDirectory(server.ConfigurationDirectory);
        var path = GetConfigurationPath(server);
        if (File.Exists(path))
        {
            await CreateRevisionAsync(server, await File.ReadAllTextAsync(path, cancellationToken), "Before reset to default", userId, cancellationToken);
        }

        var content = DefaultConfigurationTemplateBuilder.Build(server, null, null);
        await File.WriteAllTextAsync(path, content, cancellationToken);
        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "ConfigurationReset",
            Severity = "Information",
            Message = "Configuration was reset from the default template."
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return content;
    }

    public async Task<IReadOnlyList<ConfigurationRevisionModel>> GetRevisionsAsync(Guid serverId, CancellationToken cancellationToken)
    {
        var profile = await GetProfileAsync(serverId, create: false, cancellationToken);
        if (profile is null)
        {
            return [];
        }

        var revisions = await dbContext.ServerProfileRevisions
            .Where(x => x.ServerProfileId == profile.Id)
            .ToListAsync(cancellationToken);

        return revisions
            .OrderByDescending(x => x.RevisionNumber)
            .Select(x => new ConfigurationRevisionModel(x.Id, x.RevisionNumber, x.CreatedAt, x.ChangeSummary))
            .ToArray();
    }

    public async Task<string> RestoreRevisionAsync(Guid serverId, Guid revisionId, string? userId, CancellationToken cancellationToken)
    {
        var server = await LoadServerAsync(serverId, cancellationToken);
        var profile = await GetProfileAsync(serverId, create: false, cancellationToken)
            ?? throw new InvalidOperationException("No configuration revisions exist for this server.");
        var revision = await dbContext.ServerProfileRevisions
            .FirstOrDefaultAsync(x => x.Id == revisionId && x.ServerProfileId == profile.Id, cancellationToken)
            ?? throw new InvalidOperationException("Configuration revision was not found.");

        var path = GetConfigurationPath(server);
        if (File.Exists(path))
        {
            await CreateRevisionAsync(server, await File.ReadAllTextAsync(path, cancellationToken), "Before revision restore", userId, cancellationToken);
        }

        Directory.CreateDirectory(server.ConfigurationDirectory);
        await File.WriteAllTextAsync(path, revision.DataJson, cancellationToken);
        dbContext.ServerEvents.Add(new ServerEvent
        {
            GameServerId = server.Id,
            EventType = "ConfigurationRestored",
            Severity = "Information",
            Message = $"Configuration revision {revision.RevisionNumber} was restored."
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return revision.DataJson;
    }

    public ConfigurationValidationResult Validate(GameServer server, string content)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(content))
        {
            errors.Add("Configuration cannot be empty.");
        }

        if (server.GameDefinition?.Kind == GameKind.ArmaReforger)
        {
            try
            {
                using var _ = JsonDocument.Parse(content);
            }
            catch (JsonException ex)
            {
                errors.Add($"JSON is invalid: {ex.Message}");
            }
        }
        else
        {
            var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines.Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("//", StringComparison.Ordinal)))
            {
                if (line.Contains('=') && !line.EndsWith(";", StringComparison.Ordinal) && !line.EndsWith("{", StringComparison.Ordinal))
                {
                    errors.Add($"CFG assignment is missing ';': {line}");
                    break;
                }
            }
        }

        return new ConfigurationValidationResult(errors.Count == 0, errors);
    }

    private async Task CreateRevisionAsync(GameServer server, string content, string summary, string? userId, CancellationToken cancellationToken)
    {
        var profile = await GetProfileAsync(server.Id, create: true, cancellationToken)
            ?? throw new InvalidOperationException("Could not create configuration revision profile.");
        var revisionNumber = await dbContext.ServerProfileRevisions
            .Where(x => x.ServerProfileId == profile.Id)
            .Select(x => (int?)x.RevisionNumber)
            .MaxAsync(cancellationToken) ?? 0;

        dbContext.ServerProfileRevisions.Add(new ServerProfileRevision
        {
            ServerProfileId = profile.Id,
            RevisionNumber = revisionNumber + 1,
            DataJson = content,
            ChangeSummary = summary,
            CreatedByUserId = userId
        });
    }

    private async Task<ServerProfile?> GetProfileAsync(Guid serverId, bool create, CancellationToken cancellationToken)
    {
        var key = GetProfileKey(serverId);
        var profile = await dbContext.ServerProfiles.FirstOrDefaultAsync(x => x.Name == key && x.Kind == ProfileKind.CompleteServer, cancellationToken);
        if (profile is not null || !create)
        {
            return profile;
        }

        profile = new ServerProfile
        {
            Name = key,
            Kind = ProfileKind.CompleteServer,
            Description = "Configuration revisions"
        };
        dbContext.ServerProfiles.Add(profile);
        return profile;
    }

    private async Task<GameServer> LoadServerAsync(Guid serverId, CancellationToken cancellationToken) =>
        await dbContext.GameServers.Include(x => x.GameDefinition).FirstOrDefaultAsync(x => x.Id == serverId, cancellationToken)
        ?? throw new InvalidOperationException("Server was not found.");

    private static string GetConfigurationPath(GameServer server) =>
        Path.Combine(server.ConfigurationDirectory, server.ConfigurationFileName);

    private static string GetProfileKey(Guid serverId) => $"configuration:{serverId:N}";
}
