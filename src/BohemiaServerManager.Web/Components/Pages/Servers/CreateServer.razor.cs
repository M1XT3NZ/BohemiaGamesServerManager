using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
using BohemiaServerManager.Core.Services;
using BohemiaServerManager.Infrastructure.Data;
using BohemiaServerManager.Infrastructure.Services;
using BohemiaServerManager.Web.Components.Shared;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using MudBlazor;
using System.ComponentModel.DataAnnotations;
using System.Net.NetworkInformation;
using System.Text.Json.Nodes;
using System.Text.Json;
using System.Text;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class CreateServer
{
    private MudForm? _form;
    private bool _loading = true;
    private string? _loadError;
    private Guid _definitionId;
    private List<GameDefinition> _definitions = [];
    private List<GameServer> _existingServers = [];
    private bool _pathsCustomized;
    private string? _portsAdjustedMessage;
    private string? _portAvailabilityWarning;
    private string _defaultServerRoot = "";
    private string _defaultSteamCmdDirectory = "";
    private readonly List<BreadcrumbItem> _breadcrumbs = [new("Servers", "servers"), new("Create", null, disabled: true)];
    private CreateModel _model = new()
    {
        Name = "New Server",
        ProfileName = "default",
        Port = 2302,
        QueryPort = 2303,
        RconPort = 2304,
        MaxPlayers = 32
    };

    private GameDefinition? SelectedDefinition => _definitions.FirstOrDefault(x => x.Id == _definitionId);

    private string ConfigurationFilePath => SelectedDefinition is null
        ? ""
        : Path.Combine(_model.ConfigurationDirectory, SelectedDefinition.DefaultConfigurationFile);

    private string ConfigurationPreview => SelectedDefinition is null
        ? ""
        : DefaultConfigurationTemplateBuilder.Build(CreatePreviewServer(SelectedDefinition), _model.Password, _model.AdminPassword);

    private IEnumerable<KeyValuePair<string, string>> SummaryRows =>
    [
        new("Executable", GetExecutableName()),
        new("Config file", SelectedDefinition?.DefaultConfigurationFile ?? ""),
        new("Ports", $"{_model.Port} / {_model.QueryPort} / {_model.RconPort}"),
        new("Max players", _model.MaxPlayers.ToString()),
        new("Launch parameters", string.IsNullOrWhiteSpace(_model.StartupParameters) ? "-" : _model.StartupParameters)
    ];

    private IEnumerable<KeyValuePair<string, string>> PathRows =>
    [
        new("Installation", _model.InstallationDirectory),
        new("SteamCMD", _model.SteamCmdDirectory),
        new("Profile", _model.ProfileDirectory),
        new("Configuration", _model.ConfigurationDirectory)
    ];

    private IEnumerable<string> ValidationWarnings
    {
        get
        {
            var requestedPorts = new[] { _model.Port, _model.QueryPort, _model.RconPort };
            if (_existingServers.Any(x => requestedPorts.Contains(x.Port) || requestedPorts.Contains(x.QueryPort) || requestedPorts.Contains(x.RconPort)))
            {
                yield return "One or more selected ports are already used by another managed server. They will be adjusted automatically when creating.";
            }

            if (!string.IsNullOrWhiteSpace(_portsAdjustedMessage))
            {
                yield return _portsAdjustedMessage;
            }

            if (!string.IsNullOrWhiteSpace(_portAvailabilityWarning))
            {
                yield return _portAvailabilityWarning;
            }

            foreach (var path in PathRows.Where(x => !Path.IsPathRooted(x.Value)))
            {
                yield return $"{path.Key} path must be absolute.";
            }
        }
    }

    protected override async Task OnInitializedAsync()
    {
        try
        {
            _defaultServerRoot = await AppSettings.GetServerRootAsync(CancellationToken.None);
            _defaultSteamCmdDirectory = await AppSettings.GetSteamCmdDirectoryAsync(CancellationToken.None);
            _definitions = await DbContext.GameDefinitions.OrderBy(x => x.Name).ThenBy(x => x.Branch).ToListAsync();
            _existingServers = await DbContext.GameServers.ToListAsync();
            _definitionId = _definitions.FirstOrDefault()?.Id ?? Guid.Empty;
            RegeneratePaths();
            UseNextAvailablePorts();
        }
        catch (Exception ex)
        {
            _loadError = ex.Message;
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnDefinitionChanged(Guid definitionId)
    {
        _definitionId = definitionId;
        if (!_pathsCustomized)
        {
            RegeneratePaths();
        }
    }

    private void OnNameChanged(string value)
    {
        _model.Name = value;
        if (!_pathsCustomized)
        {
            RegeneratePaths();
        }
    }

    private void OnPathChanged(string value, Action<string> setter)
    {
        _pathsCustomized = true;
        setter(value);
    }

    private void RegeneratePaths()
    {
        var slug = Slugify(_model.Name);
        var profileFolder = SelectedDefinition?.DefaultProfileDirectory;
        if (string.IsNullOrWhiteSpace(profileFolder))
        {
            profileFolder = "profile";
        }

        _model.InstallationDirectory = DefaultPath("servers", slug);
        _model.SteamCmdDirectory = _defaultSteamCmdDirectory;
        _model.ProfileDirectory = DefaultPath("servers", slug, profileFolder);
        _model.ConfigurationDirectory = DefaultPath("servers", slug, "config");
        _pathsCustomized = false;
    }

    private void UseNextAvailablePorts()
    {
        var current = new ServerPortSet(_model.Port, _model.QueryPort, _model.RconPort);
        var usedPorts = GetUnavailablePorts();
        var next = ServerPortAllocator.FindNextAvailable(usedPorts, current);
        ApplyPorts(next);
        _portsAdjustedMessage = next == current
            ? null
            : $"Ports adjusted to next available block: {next.Port} / {next.QueryPort} / {next.RconPort}.";
        _portAvailabilityWarning = null;
    }

    private void EnsureNextAvailablePorts()
    {
        var current = new ServerPortSet(_model.Port, _model.QueryPort, _model.RconPort);
        var usedPorts = GetUnavailablePorts();
        var next = ServerPortAllocator.FindNextAvailable(usedPorts, current);
        if (next == current)
        {
            _portAvailabilityWarning = null;
            return;
        }

        ApplyPorts(next);
        _portsAdjustedMessage = $"Ports adjusted to next available block: {next.Port} / {next.QueryPort} / {next.RconPort}.";
        Snackbar.Add(_portsAdjustedMessage, Severity.Info);
    }

    private void ApplyPorts(ServerPortSet ports)
    {
        _model.Port = ports.Port;
        _model.QueryPort = ports.QueryPort;
        _model.RconPort = ports.RconPort;
    }

    private HashSet<int> GetUnavailablePorts()
    {
        _portAvailabilityWarning = null;
        var usedPorts = _existingServers
            .SelectMany(x => new[] { x.Port, x.QueryPort, x.RconPort })
            .ToHashSet();

        try
        {
            var properties = IPGlobalProperties.GetIPGlobalProperties();
            foreach (var endpoint in properties.GetActiveTcpListeners())
            {
                usedPorts.Add(endpoint.Port);
            }

            foreach (var endpoint in properties.GetActiveUdpListeners())
            {
                usedPorts.Add(endpoint.Port);
            }
        }
        catch (Exception ex)
        {
            _portAvailabilityWarning = $"Could not inspect local TCP/UDP listeners: {ex.Message}";
        }

        return usedPorts;
    }

    private async Task CreateAsync()
    {
        if (_form is null || _definitionId == Guid.Empty)
        {
            Snackbar.Add("The form is not ready.", Severity.Error);
            return;
        }

        await _form.ValidateAsync();
        if (!_form.IsValid)
        {
            Snackbar.Add("Fix validation errors before creating the server.", Severity.Warning);
            return;
        }

        var definition = _definitions.First(x => x.Id == _definitionId);
        try
        {
            _existingServers = await DbContext.GameServers.ToListAsync();
            EnsureNextAvailablePorts();
            var id = await Provisioning.CreateAsync(new ServerCreateRequest(
                definition.Kind,
                definition.Branch,
                _model.Name,
                _model.InstallationDirectory,
                _model.SteamCmdDirectory,
                _model.ProfileName,
                _model.ProfileDirectory,
                _model.ConfigurationDirectory,
                _model.Port,
                _model.QueryPort,
                _model.RconPort,
                _model.Password,
                _model.AdminPassword,
                _model.MaxPlayers,
                _model.CpuAffinity,
                _model.ProcessPriority,
                _model.AutoRestart,
                _model.AutoUpdate,
                _model.StartupParameters,
                new Dictionary<string, string>()), CancellationToken.None);
            Snackbar.Add("Server created.", Severity.Success);
            Navigation.NavigateTo($"servers/{id}");
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error);
        }
    }

    private GameServer CreatePreviewServer(GameDefinition definition) => new()
    {
        GameDefinition = definition,
        GameDefinitionId = definition.Id,
        Name = _model.Name,
        ProfileName = _model.ProfileName,
        InstallationDirectory = _model.InstallationDirectory,
        SteamCmdDirectory = _model.SteamCmdDirectory,
        ProfileDirectory = _model.ProfileDirectory,
        ConfigurationDirectory = _model.ConfigurationDirectory,
        ConfigurationFileName = definition.DefaultConfigurationFile,
        WorkingDirectory = _model.InstallationDirectory,
        ExecutablePath = Path.Combine(_model.InstallationDirectory, GetExecutableName(definition)),
        Port = _model.Port,
        QueryPort = _model.QueryPort,
        RconPort = _model.RconPort,
        MaxPlayers = _model.MaxPlayers,
        StartupParameters = _model.StartupParameters
    };

    private string GetExecutableName() => SelectedDefinition is null ? "" : GetExecutableName(SelectedDefinition);

    private static string GetExecutableName(GameDefinition definition) =>
        OperatingSystem.IsWindows() ? definition.WindowsExecutable : definition.LinuxExecutable;

    private static string GetPathState(string path)
    {
        if (!Path.IsPathRooted(path))
        {
            return "Invalid";
        }

        return Directory.Exists(path) ? "Exists" : "Will be created";
    }

    private static Color GetPathColor(string path) => GetPathState(path) switch
    {
        "Exists" => Color.Info,
        "Will be created" => Color.Success,
        _ => Color.Error
    };

    private static string GetPathDotClass(string path) => GetPathState(path) switch
    {
        "Exists" => "online",
        "Will be created" => "busy",
        _ => "error"
    };

    private string DefaultPath(params string[] parts) => AppSettings.GetServerPath(_defaultServerRoot, parts);

    private static string Slugify(string value)
    {
        var cleaned = new string(value.Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray());
        while (cleaned.Contains("--", StringComparison.Ordinal))
        {
            cleaned = cleaned.Replace("--", "-", StringComparison.Ordinal);
        }

        cleaned = cleaned.Trim('-');
        return string.IsNullOrWhiteSpace(cleaned) ? "new-server" : cleaned;
    }

    private sealed class CreateModel
    {
        public string Name { get; set; } = "";
        public string InstallationDirectory { get; set; } = "";
        public string SteamCmdDirectory { get; set; } = "";
        public string ProfileName { get; set; } = "";
        public string ProfileDirectory { get; set; } = "";
        public string ConfigurationDirectory { get; set; } = "";
        public int Port { get; set; }
        public int QueryPort { get; set; }
        public int RconPort { get; set; }
        public int MaxPlayers { get; set; }
        public string? Password { get; set; }
        public string? AdminPassword { get; set; }
        public string? CpuAffinity { get; set; }
        public string? ProcessPriority { get; set; }
        public bool AutoRestart { get; set; }
        public bool AutoUpdate { get; set; }
        public string StartupParameters { get; set; } = "";
    }
}
