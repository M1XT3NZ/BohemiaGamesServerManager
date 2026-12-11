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
    // Antistasi Ultimate supported map sources:
    // https://github.com/Antistasi-Ultimate-Community/A3-Antistasi-Ultimate/wiki/Maps
    private static readonly AntistasiMapTemplateOption[] AntistasiMapTemplateOptions =
    [
        new("Antistasi_Altis.Altis", "Altis", alwaysAvailable: true),
        new("Antistasi_Malden.Malden", "Malden", alwaysAvailable: true),
        new("Antistasi_Tanoa.Tanoa", "Tanoa", alwaysAvailable: true),
        new("Antistasi_Enoch.Enoch", "Livonia", alwaysAvailable: true),
        new("Antistasi_abramia.abramia", "Abramia", "648775794", "isla abramia"),
        new("Antistasi_blud_vidda.blud_vidda", "Vidda", "1282716647", "vidda"),
        new("Antistasi_brf_sumava.brf_sumava", "Sumava", "2947655994", "sumava", "šumava"),
        new("Antistasi_cam_lao_nam.cam_lao_nam", "Cam Lao Nam", "s.o.g. prairie fire", "sog prairie fire", "prairie fire"),
        new("Antistasi_chernarus.chernarus", "Chernarus Autumn", "583544987", "cup terrains - maps"),
        new("Antistasi_chernarus_summer.chernarus_summer", "Chernarus Summer", "583544987", "cup terrains - maps"),
        new("Antistasi_chernarus_winter.chernarus_winter", "Chernarus Winter", "583544987", "cup terrains - maps"),
        new("Antistasi_cup_chernarus_A3.cup_chernarus_A3", "Chernarus 2020", "1981964169", "chernarus 2020"),
        new("Antistasi_Esseker.Esseker", "Esseker", "498101407", "esseker"),
        new("Antistasi_gm_weferlingen_summer.gm_weferlingen_summer", "Weferlingen Summer", "global mobilization", "global mobilisation", "weferlingen"),
        new("Antistasi_gm_weferlingen_winter.gm_weferlingen_winter", "Weferlingen Winter", "global mobilization", "global mobilisation", "weferlingen"),
        new("Antistasi_iron_excelsior_Tobruk.iron_excelsior_Tobruk", "Tobruk", "2648308937", "iron excelsior", "tobruk"),
        new("Antistasi_Kapaulio.Kapaulio", "Kapaulio", "939686262", "saint kapaulio", "kapaulio"),
        new("Antistasi_Kunduz.Kunduz", "Kunduz", "421620913", "kunduz"),
        new("Antistasi_lingor3.lingor3", "Lingor", "718649903", "lingor"),
        new("Antistasi_Lythium.Lythium", "Lythium", "909547724", "lythium"),
        new("Antistasi_Napf.Napf", "Napf", "1425442364", "napf"),
        new("Antistasi_NapfWinter.NapfWinter", "Napf Winter", "1425442364", "napf"),
        new("Antistasi_OPTRE_Madrigal.OPTRE_Madrigal", "Madrigal", "769440155", "madrigal"),
        new("Antistasi_Panthera3.Panthera3", "Panthera", "708278910", "panthera"),
        new("Antistasi_rhspkl.rhspkl", "Prei Khmaoch Luong", "1978754337", "prei khmaoch luong"),
        new("Antistasi_ruha.ruha", "Ruha", "1368857262", "ruha"),
        new("Antistasi_sara.sara", "Sahrani", "583544987", "cup terrains - maps"),
        new("Antistasi_SefrouRamal.SefrouRamal", "Sefrou-Ramal", "western sahara", "sefrou-ramal"),
        new("Antistasi_Sehreno.Sehreno", "Sehreno", "sehreno"),
        new("Antistasi_SPE_Normandy.SPE_Normandy", "Normandy", "spearhead 1944", "normandy"),
        new("Antistasi_takistan.takistan", "Takistan", "583544987", "cup terrains - maps"),
        new("Antistasi_tem_anizay.tem_anizay", "Anizay", "1537973181", "anizay"),
        new("Antistasi_Tembelan.Tembelan", "Tembelan Island", "1252091296", "tembelan"),
        new("Antistasi_vn_khe_sanh.vn_khe_sanh", "Khe Sanh", "s.o.g. prairie fire", "sog prairie fire", "prairie fire"),
        new("Antistasi_vt7.vt7", "Virolahti", "1926513010", "virolahti"),
        new("Antistasi_Winthera3.Winthera3", "Winthera", "winthera", "winthera3"),
        new("Antistasi_green_sea.green_sea", "Green Sea", "2645015212", "green sea"),
        new("Antistasi_namalsk.namalsk", "Namalsk", "3013966707", "namalsk"),
        new("Antistasi_spex_utah_beach.spex_utah_beach", "Utah Beach", "3117898674", "utah beach"),
        new("Antistasi_tem_kujari.tem_kujari", "Kujari", "1726494027", "kujari"),
        new("Antistasi_UMB_Colombia.UMB_Colombia", "UMB Colombia", "2266710560", "umb colombia", "colombia"),
        new("Antistasi_WW2_Omaha_Beach.WW2_Omaha_Beach", "Omaha Beach", "2993515557", "omaha beach"),
        new("Antistasi_pja310.pja310", "Pja310", "pja310"),
        new("Antistasi_stozec.stozec", "Stozec", "stozec"),
        new("Antistasi_yulakia.yulakia", "Yulakia", "2950257727", "yulakia"),
        new("Antistasi_psyfx_pht.psyfx_pht", "Phuoc Toy", "943001311", "phuoc toy"),
        new("Antistasi_Gulfcoast.Gulfcoast", "Gulfcoast", "1617004814", "gulfcoast", "gulf coast"),
        new("Antistasi_pulau.pulau", "Pulau", "1423583812", "pulau"),
        new("Antistasi_mehland.mehland", "Mehland", "3317364155", "mehland"),
        new("Antistasi_tem_chernarus.tem_chernarus", "Chernarus", "tem_chernarus"),
        new("Antistasi_tem_chernarusw.tem_chernarusw", "Chernarus Winter", "tem_chernarusw"),
        new("Antistasi_chernarusredux.chernarusredux", "Chernarus Redux", "1128256978", "chernarus redux"),
        new("Antistasi_stubbhult.stubbhult", "Stubbhult", "3353189981", "stubbhult"),
        new("Antistasi_fapovo.fapovo", "Fapovo", "1910457930", "fapovo"),
        new("Antistasi_isladuala3.isladuala3", "Isla Duala", "714149065", "isla duala")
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
    private string CpuSummary => SummarizeMetric(x => x.CpuPercent, "0.#", "%");

    private string MemorySummary => SummarizeMetric(x => x.MemoryBytes / 1024d / 1024d, "N0", " MB");

    private string PlayerSummary => SummarizeMetric(x => x.PlayerCount, "N0", "");

    private string HealthSummary
    {
        get
        {
            if (_metricRows.Count == 0)
            {
                return "No samples.";
            }

            var query = _metricRows.Count(x => x.QueryResponding) * 100d / _metricRows.Count;
            var rcon = _metricRows.Count(x => x.RconResponding) * 100d / _metricRows.Count;
            return $"Query responded in {query:0}% of samples, RCON in {rcon:0}%.";
        }
    }

    private string SummarizeMetric(Func<ServerMetric, double> selector, string format, string unit)
    {
        if (_metricRows.Count == 0)
        {
            return "No samples.";
        }

        var values = _metricRows.Select(selector).ToList();
        string F(double v) => v.ToString(format, BrowserTime.Culture) + unit;
        return $"Min {F(values.Min())}, average {F(values.Average())}, max {F(values.Max())}, latest {F(values[^1])}.";
    }

    private string MetricChartTimeRangeText => _metricRows.Count == 0
        ? "the selected range"
        : $"{BrowserTime.Format(_metricRows.First().ObservedAt)} to {BrowserTime.Format(_metricRows.Last().ObservedAt)}";
    private IEnumerable<ServerEvent> HealthEvents => _events.Where(x => HealthEventTypes.Contains(x.EventType));
    private int HealthEventCount => HealthEvents.Count();
    private int DiskWarningEventCount => _events.Count(x => x.EventType == "DiskSpaceWarning");
    private ServerEvent? LatestHealthEvent => HealthEvents.OrderByDescending(x => x.CreatedAt).FirstOrDefault();

    private IReadOnlyList<AntistasiMapTemplateOption> GetAntistasiMapTemplateOptions(Arma3MissionEditModel mission)
    {
        var enabledModSearchText = BuildEnabledModSearchText();
        var options = AntistasiMapTemplateOptions
            .Where(option => option.AlwaysAvailable || MatchesEnabledMod(option, enabledModSearchText))
            .ToList();

        var currentTemplate = mission.AntistasiMapTemplate;
        if (string.IsNullOrWhiteSpace(currentTemplate))
        {
            currentTemplate = mission.Template;
        }

        if (!string.IsNullOrWhiteSpace(currentTemplate)
            && options.All(option => !string.Equals(option.Value, currentTemplate, StringComparison.OrdinalIgnoreCase)))
        {
            var currentOption = AntistasiMapTemplateOptions.FirstOrDefault(option =>
                string.Equals(option.Value, currentTemplate, StringComparison.OrdinalIgnoreCase));

            options.Insert(0, currentOption is null
                ? new AntistasiMapTemplateOption(currentTemplate, $"Current custom: {currentTemplate}", alwaysAvailable: true)
                : new AntistasiMapTemplateOption(currentOption.Value, $"{currentOption.Label} (selected, not detected)", alwaysAvailable: true));
        }

        return options;
    }

    private string BuildEnabledModSearchText()
    {
        var entries = _server?.ModAssignments
            .SelectMany(assignment => assignment.ModPreset?.Entries ?? [])
            .Where(entry => entry.IsEnabled)
            .Select(entry => entry.WorkshopMod)
            .Where(mod => mod is not null)
            .Cast<WorkshopMod>();

        if (entries is null)
        {
            return "";
        }

        return string.Join('\n', entries.Select(mod =>
            string.Join(' ', mod.WorkshopId, mod.Title, mod.LocalPath)));
    }

    private static bool MatchesEnabledMod(AntistasiMapTemplateOption option, string enabledModSearchText)
    {
        if (string.IsNullOrWhiteSpace(enabledModSearchText))
        {
            return false;
        }

        return option.MatchTokens.Any(token =>
            enabledModSearchText.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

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
