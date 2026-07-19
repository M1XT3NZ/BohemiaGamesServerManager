using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Enums;
using BohemiaServerManager.Core.Models;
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
using System.Text.Json.Nodes;
using System.Text.Json;
using System.Text;

namespace BohemiaServerManager.Web.Components.Pages.Servers;

public partial class ServerDetail
{
    [Parameter] public Guid Id { get; set; }
    private const int MaximumConsoleLines = 2000;
    private GameServer? _server;
    private string _launchPreview = "";
    private string? _filter;
    private List<SteamCmdOutput> _console = [];
    private List<SteamCmdOutput> _filteredConsole = [];
    private List<SteamCmdOutput> _steamCmdConsole = [];
    private Virtualize<SteamCmdOutput>? _consoleVirtualize;
    private Virtualize<SteamCmdOutput>? _updateConsoleVirtualize;
    private IDisposable? _consoleSubscription;
    private IDisposable? _steamCmdConsoleSubscription;
    private Guid? _subscribedConsoleServerId;
    private Guid? _subscribedSteamCmdConsoleServerId;
    private IDisposable? _serverChangedSubscription;
    private Guid? _subscribedServerChangedId;
    private bool _consolePaused;
    private bool _consoleRefreshQueued;
    private bool _liveRefreshQueued;
    private bool _disposed;
    private int _consoleLimit = 1000;
    private int _pendingConsoleLines;
    private List<ServerLogFileModel> _logFiles = [];
    private string _selectedLogText = "";
    private string _selectedLogPath = "";
    private List<BreadcrumbItem> _breadcrumbs = [];
    private string _configurationPath = "";
    private string _configurationText = "";
    private Arma3ConfigurationEditModel _arma3Configuration = new();
    private DayZConfigurationEditModel _dayZConfiguration = new();
    private ReforgerConfigurationEditModel _reforgerConfiguration = new();
    private string? _configurationError;
    private string? _configurationStatus;
    private List<TaskExecution> _taskExecutions = [];
    private List<ServerEvent> _events = [];
    private List<ReforgerScenarioPresetModel> _reforgerScenarioPresets = [];
    private TaskExecution? _latestUpdate;
    private TaskExecution? _latestOperation;
    private bool _confirmDelete;
    private string _deleteConfirmation = "";
    private bool _confirmConfigReset;
    private bool _confirmRawConfigurationSave;
    private List<ServerReadinessItem> _readiness = [];
    private List<ConfigurationRevisionModel> _configurationRevisions = [];
    private SettingsEditModel _settings = new();
    private string? _settingsError;
    private string _steamLoginDisplay = "anonymous";
    private string? _steamGuardCode;
    private ServerModPresetModel? _modPreset;
    private string _newWorkshopId = "";
    private string _newModTitle = "";
    private string _newModLocalPath = "";
    private string _bulkWorkshopIds = "";
    private string _collectionIdOrUrl = "";
    private readonly HashSet<Guid> _selectedModEntryIds = [];
    private string _reforgerSearch = "";
    private string? _reforgerSearchError;
    private int _reforgerSearchTotalCount;
    private int _reforgerSearchPage = 1;
    private int _reforgerSearchPageSize = 24;
    private bool _reforgerSearchBusy;
    private WorkshopCollectionPreviewModel? _collectionPreview;
    private List<ReforgerWorkshopSearchResultModel> _reforgerSearchResults = [];
    private bool _newModServerSide;
    private bool _newModClientSide = true;
    private bool _newModHeadlessClientSide;
    private ServerMetric? _latestMetric;
    private TimeSpan _metricRange = TimeSpan.FromHours(1);
    private List<ServerMetric> _metricRows = [];
    private List<ChartSeries<double>> _cpuChartSeries = [];
    private List<ChartSeries<double>> _memoryChartSeries = [];
    private List<ChartSeries<double>> _playerChartSeries = [];
    private List<ChartSeries<double>> _healthChartSeries = [];
    private string _globalSteamCmdDirectory = "";
    private static readonly string[] Arma3DifficultyOptions = ["Recruit", "Regular", "Veteran", "Custom"];
    private static readonly string[] DayZServerTimeOptions = ["SystemTime", "Static"];
    private static readonly string[] MissionParameterKindOptions = ["Number", "String", "Boolean", "Raw"];
    private static readonly string[] Arma3MissionPresetOptions = ["Generic", "Antistasi"];
    private static readonly SelectOption<int>[] AntistasiAutoLoadOptions =
    [
        new(0, "No automatic load"),
        new(60, "1 minute"),
        new(120, "2 minutes"),
        new(180, "3 minutes"),
        new(300, "5 minutes"),
        new(600, "10 minutes")
    ];
    private static readonly SelectOption<int>[] AntistasiLogLevelOptions =
    [
        new(0, "Error"),
        new(1, "Info"),
        new(2, "Debug"),
        new(3, "Verbose")
    ];
    private static readonly SelectOption<int>[] AntistasiDebugConsoleOptions =
    [
        new(0, "None"),
        new(1, "All non-dev"),
        new(2, "All")
    ];
    private static readonly SelectOption<string>[] AntistasiMapTemplateOptions =
    [
        new("Antistasi_Altis.Altis", "Altis"),
        new("Antistasi_tem_anizay.tem_anizay", "Anizay"),
        new("Antistasi_cam_lao_nam.cam_lao_nam", "Cam Lao Nam"),
        new("Antistasi_chernarus.chernarus", "Chernarus Autumn"),
        new("Antistasi_chernarus_summer.chernarus_summer", "Chernarus Summer"),
        new("Antistasi_chernarus_winter.chernarus_winter", "Chernarus Winter"),
        new("Antistasi_cup_chernarus_A3.cup_chernarus_A3", "Chernarus 2020"),
        new("Antistasi_isladuala3.isladuala3", "Isla Duala"),
        new("Antistasi_vn_khe_sanh.vn_khe_sanh", "Khe Sanh"),
        new("Antistasi_tem_kujari.tem_kujari", "Kujari"),
        new("Antistasi_Kunduz.Kunduz", "Kunduz"),
        new("Antistasi_Enoch.Enoch", "Livonia"),
        new("Antistasi_Malden.Malden", "Malden"),
        new("Antistasi_mehland.mehland", "Mehland"),
        new("Antistasi_Napf.Napf", "Napf"),
        new("Antistasi_NapfWinter.NapfWinter", "Napf Winter"),
        new("Antistasi_pulau.pulau", "Pulau"),
        new("Antistasi_regero.regero", "Regero"),
        new("Antistasi_sara.sara", "Sahrani"),
        new("Antistasi_stubbhult.stubbhult", "Stubbhult"),
        new("Antistasi_SPE_Mortain.SPE_Mortain", "Mortain"),
        new("Antistasi_SPE_Normandy.SPE_Normandy", "Normandy"),
        new("Antistasi_Takistan.takistan", "Takistan"),
        new("Antistasi_Tanoa.Tanoa", "Tanoa"),
        new("Antistasi_Tembelan.Tembelan", "Tembelan Island"),
        new("Antistasi_UMB_Colombia.UMB_Colombia", "UMB Colombia"),
        new("Antistasi_vt7.vt7", "Virolahti"),
        new("Antistasi_gm_weferlingen_summer.gm_weferlingen_summer", "Weferlingen Summer"),
        new("Antistasi_gm_weferlingen_winter.gm_weferlingen_winter", "Weferlingen Winter")
    ];
    private static readonly SelectOption<int>[] Arma3AiLevelPresetOptions =
    [
        new(0, "0 - Low"),
        new(1, "1 - Normal"),
        new(2, "2 - High"),
        new(3, "3 - Custom")
    ];
    private static readonly SelectOption<int>[] VerifySignatureOptions =
    [
        new(0, "0 - Off"),
        new(1, "1 - Legacy"),
        new(2, "2 - Required"),
        new(3, "3 - Strict")
    ];
    private static readonly SelectOption<int>[] Arma3FilePatchingOptions =
    [
        new(0, "0 - Disabled"),
        new(1, "1 - Headless clients only"),
        new(2, "2 - Enabled")
    ];
    private static readonly SelectOption<ModKeySyncMode>[] ModKeySyncModeOptions =
    [
        new(ModKeySyncMode.Copy, "Copy .bikey files"),
        new(ModKeySyncMode.SymbolicLink, "Symbolic links"),
        new(ModKeySyncMode.WindowsDirectoryJunction, "Windows junctions"),
        new(ModKeySyncMode.DirectFolderReference, "Direct folder reference")
    ];
    private static readonly HashSet<string> HealthEventTypes =
    [
        "QueryHealthLost",
        "QueryHealthRestored",
        "RconHealthLost",
        "RconHealthRestored",
        "DiskSpaceWarning"
    ];

    private string ConfigurationPath => _server is null ? "" : Path.Combine(_server.ConfigurationDirectory, _server.ConfigurationFileName);
    private bool IsBusy => _server?.RuntimeState is ServerRuntimeState.Starting or ServerRuntimeState.Stopping or ServerRuntimeState.Updating;
    private bool CanStart => _server?.RuntimeState is ServerRuntimeState.Stopped or ServerRuntimeState.Crashed or ServerRuntimeState.Unknown;
    private bool CanStop => _server?.RuntimeState is ServerRuntimeState.Running or ServerRuntimeState.Starting or ServerRuntimeState.Unresponsive;
    private bool CanRestart => _server?.RuntimeState is ServerRuntimeState.Running or ServerRuntimeState.Unresponsive;
    private bool CanUpdate => _server is not null && !IsBusy;
    private bool CanConfirmDelete => string.Equals(_deleteConfirmation, _server?.Name, StringComparison.Ordinal);
    private bool IsReforger => _server?.GameDefinition?.Kind == GameKind.ArmaReforger;
    private bool IsDayZ => _server?.GameDefinition?.Kind is GameKind.DayZ or GameKind.DayZExperimental;
    private bool SupportsConfigQueryPort => _server?.GameDefinition?.Kind is GameKind.ArmaReforger or GameKind.DayZ or GameKind.DayZExperimental;
    private bool HasFailedMods => _modPreset?.Entries.Any(x => x.UpdateState == WorkshopModUpdateState.Failed) == true;
    private int SelectedModCount => _selectedModEntryIds.Count;
    private bool HasRunningWorkshopUpdate => _taskExecutions.Any(x => x.ActionKind == ScheduledActionKind.UpdateMods && x.State is TaskExecutionState.Queued or TaskExecutionState.Running);
    private bool LatestOperationNeedsAttention => _latestOperation is not null
        && OperationDisplayHelpers.RequiresAttention(_latestOperation);
    private bool IsProcessHealthy => _server?.RuntimeState == ServerRuntimeState.Running && _latestMetric is not null;
    private bool UsesGlobalSteamCmd => _server is not null
        && !string.IsNullOrWhiteSpace(_globalSteamCmdDirectory)
        && string.Equals(Path.GetFullPath(_server.SteamCmdDirectory), Path.GetFullPath(_globalSteamCmdDirectory), StringComparison.OrdinalIgnoreCase);
    private string MetricChartTimeRangeText => _metricRows.Count == 0
        ? "the selected range"
        : $"{_metricRows.First().ObservedAt.ToLocalTime():g} to {_metricRows.Last().ObservedAt.ToLocalTime():g}";
    private IEnumerable<ServerEvent> HealthEvents => _events.Where(x => HealthEventTypes.Contains(x.EventType));
    private int HealthEventCount => HealthEvents.Count();
    private int DiskWarningEventCount => _events.Count(x => x.EventType == "DiskSpaceWarning");
    private ServerEvent? LatestHealthEvent => HealthEvents.OrderByDescending(x => x.CreatedAt).FirstOrDefault();

    private string? ConsoleFilter
    {
        get => _filter;
        set
        {
            if (string.Equals(_filter, value, StringComparison.Ordinal))
            {
                return;
            }

            _filter = value;
            RebuildFilteredConsole();
            QueueConsoleRefresh();
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        await LoadAsync();
        LoadConsole();
        LoadSteamCmdConsole();
        EnsureConsoleSubscription();
        EnsureSteamCmdConsoleSubscription();
        EnsureServerChangedSubscription();
    }

    private static Color GetEventSeverityColor(string severity) => severity switch
    {
        "Error" => Color.Error,
        "Warning" => Color.Warning,
        "Information" => Color.Info,
        _ => Color.Default
    };

    private static Severity GetEventAlertSeverity(string severity) => severity switch
    {
        "Error" => Severity.Error,
        "Warning" => Severity.Warning,
        "Information" => Severity.Info,
        _ => Severity.Normal
    };

    private static string FormatEventType(string eventType) => eventType switch
    {
        "QueryHealthLost" => "Query lost",
        "QueryHealthRestored" => "Query restored",
        "RconHealthLost" => "RCON lost",
        "RconHealthRestored" => "RCON restored",
        "DiskSpaceWarning" => "Disk warning",
        "CrashDetected" => "Crash detected",
        _ => eventType
    };
}
