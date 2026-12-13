using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HyperTool.Models;
using HyperTool.Services;
using Serilog;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace HyperTool.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private const string NotConnectedSwitchDisplay = "Nicht verbunden";
    private const int ConfigMenuIndex = 4;
    private const int VkNumLock = 0x90;
    private const uint KeyeventfExtendedKey = 0x0001;
    private const uint KeyeventfKeyUp = 0x0002;
    private static readonly TimeSpan DefaultStaleUsbAttachGracePeriod = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LoopbackManagedUsbAttachGraceFloor = TimeSpan.FromSeconds(75);
    private static readonly TimeSpan StaleUsbAttachFinalRecheckDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan GuestAckChannelHealthyWindow = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan VmOffDetachRecentGuestAckGracePeriod = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan VmOffDetachVmWideFreshActivityGracePeriod = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan VmOffDetachTransientSuppressionAfterReload = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan GuestDisconnectDetachTransientSuppressionAfterReload = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan GuestNetworkDiagnosticsFreshness = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan UsbMetadataBusAliasTtl = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan VmAutoDetachDelayAfterVmStop = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan UsbStaleExportHintEscalationWindow = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan UsbDisconnectRecoveryProbeInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan UsbDisconnectRecoveryFreshnessWindow = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan VmOffDetachSuppressionLogInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan VmConnectOpenRetryPollInterval = TimeSpan.FromMilliseconds(900);
    private const int VmConnectOpenRetryPollAttempts = 10;
    private static readonly TimeSpan VmConnectLaunchSettleDelay = TimeSpan.FromMilliseconds(850);
    private static readonly TimeSpan GuestVmNetworkSwitchCacheTtl = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan GuestVmNetworkResolutionCacheTtl = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan VmNetworkAdapterRuntimeCacheTtl = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan VmNetworkAdapterLiveRefreshMinInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan VmNetworkAdapterWarmupTimeout = TimeSpan.FromSeconds(4);
    private const int StartupVmNetworkAdapterWarmupLimit = 6;
    private const string StartupReadCacheSchemaVersion = "1";
    private static readonly TimeSpan StartupReadCacheMaxAge = TimeSpan.FromHours(12);
    private const int UsbStaleExportHintEscalationCount = 2;
    private const int DefaultStaleUsbDetachRetryThreshold = 12;
    private const int LoopbackManagedUsbDetachRetryFloor = 20;
    private const int RemovedSharedUsbUnshareThreshold = 30;
    private static readonly TimeSpan RemovedSharedUsbUnshareMinAge = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MonitorAgentTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan HostMonitorTimeout = TimeSpan.FromSeconds(8);
    private const int TrayScopedVmRefreshMaxCount = 8;

    [ObservableProperty]
    private string _windowTitle = "HyperTool";

    [ObservableProperty]
    private string _statusText = "Bereit";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _configurationNotice;

    [ObservableProperty]
    private VmDefinition? _selectedVm;

    [ObservableProperty]
    private HyperVSwitchInfo? _selectedSwitch;

    [ObservableProperty]
    private HyperVVmNetworkAdapterInfo? _selectedVmNetworkAdapter;

    [ObservableProperty]
    private HyperVCheckpointInfo? _selectedCheckpoint;

    [ObservableProperty]
    private HyperVCheckpointTreeItem? _selectedCheckpointNode;

    [ObservableProperty]
    private string _newCheckpointName = string.Empty;

    [ObservableProperty]
    private string _newCheckpointDescription = string.Empty;

    [ObservableProperty]
    private string _selectedVmState = "Unbekannt";

    [ObservableProperty]
    private string _selectedVmCurrentSwitch = NotConnectedSwitchDisplay;

    [ObservableProperty]
    private string _busyText = "Bitte warten...";

    [ObservableProperty]
    private int _busyProgressPercent = -1;

    [ObservableProperty]
    private VmDefinition? _selectedVmForConfig;

    [ObservableProperty]
    private bool _selectedVmOpenConsoleWithSessionEdit;

    [ObservableProperty]
    private VmTrayAdapterOption? _selectedVmTrayAdapterOption;

    [ObservableProperty]
    private HyperVVmNetworkAdapterInfo? _selectedVmAdapterForRename;

    [ObservableProperty]
    private string _newVmAdapterName = string.Empty;

    [ObservableProperty]
    private string _vmAdapterRenameValidationMessage = string.Empty;

    [ObservableProperty]
    private VmDefinition? _selectedDefaultVmForConfig;

    [ObservableProperty]
    private string _newVmName = string.Empty;

    [ObservableProperty]
    private string _newVmLabel = string.Empty;

    [ObservableProperty]
    private string _importVmRequestedName = string.Empty;

    [ObservableProperty]
    private string _cloneRequestedName = string.Empty;

    [ObservableProperty]
    private string _defaultVmImportDestinationPath = string.Empty;

    [ObservableProperty]
    private string _cloneDestinationPath = string.Empty;

    [ObservableProperty]
    private string _restoreReportMatrixText = "Restore-Teilfehler-Matrix: Noch kein Restore-Report verfügbar.";

    [ObservableProperty]
    private VmImportModeOption? _selectedVmImportModeOption;

    [ObservableProperty]
    private bool _hnsEnabled;

    [ObservableProperty]
    private bool _hnsAutoRestartAfterDefaultSwitch;

    [ObservableProperty]
    private bool _hnsAutoRestartAfterAnyConnect;

    [ObservableProperty]
    private string _defaultVmName = string.Empty;

    [ObservableProperty]
    private string _vmConnectComputerName = "";

    [ObservableProperty]
    private string _lastSelectedVmName = string.Empty;

    [ObservableProperty]
    private bool _uiEnableTrayIcon = true;

    [ObservableProperty]
    private bool _uiEnableTrayMenu = true;

    [ObservableProperty]
    private bool _uiStartMinimized;

    [ObservableProperty]
    private bool _uiStartWithWindows;

    [ObservableProperty]
    private bool _uiOpenConsoleAfterVmStart = true;

    [ObservableProperty]
    private bool _uiRestoreNumLockAfterVmStart;

    [ObservableProperty]
    private bool _uiDebugLoggingEnabled;

    [ObservableProperty]
    private bool _uiOpenVmConnectWithSessionEdit;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [ObservableProperty]
    private string _uiTheme = "Dark";

    [ObservableProperty]
    private bool _updateCheckOnStartup = true;

    [ObservableProperty]
    private string _githubOwner = "KaKTools";

    [ObservableProperty]
    private string _githubRepo = "HyperTool";

    [ObservableProperty]
    private string _appVersion = "0.0.0";

    [ObservableProperty]
    private string _updateStatus = "Noch nicht geprüft";

    [ObservableProperty]
    private string _releaseUrl = string.Empty;

    [ObservableProperty]
    private string _installerDownloadUrl = string.Empty;

    [ObservableProperty]
    private string _installerFileName = string.Empty;

    [ObservableProperty]
    private bool _updateInstallAvailable;

    [ObservableProperty]
    private int _selectedMenuIndex;

    [ObservableProperty]
    private bool _isLogExpanded;

    [ObservableProperty]
    private bool _areSwitchesLoaded;

    [ObservableProperty]
    private string _networkSwitchStatusHint = string.Empty;

    [ObservableProperty]
    private string _hostNetworkProfileCategory = "Unknown";

    [ObservableProperty]
    private string _hostNetworkProfileDisplayText = "Host-Netzprofil: Unbekannt";

    private bool _hostNetworkProfileLoadedOnce;

    [ObservableProperty]
    private bool _hasPendingConfigChanges;

    [ObservableProperty]
    private UsbIpDeviceInfo? _selectedUsbDevice;

    [ObservableProperty]
    private string _usbStatusText = "Noch nicht geladen";

    [ObservableProperty]
    private bool _hostUsbSharingEnabled = true;

    [ObservableProperty]
    private bool _usbAutoDetachOnClientDisconnect = true;

    [ObservableProperty]
    private bool _usbUnshareOnExit = true;

    [ObservableProperty]
    private bool _usbRuntimeAvailable = true;

    [ObservableProperty]
    private string _usbRuntimeHintText = string.Empty;

    [ObservableProperty]
    private bool _hostSharedFoldersEnabled = true;

    [ObservableProperty]
    private string _usbDiagnosticsHyperVSocketText = "Unbekannt";

    [ObservableProperty]
    private string _usbDiagnosticsRegistryServiceText = "Unbekannt";

    [ObservableProperty]
    private string _usbDiagnosticsFallbackText = "Nein";

    [ObservableProperty]
    private bool _selectedUsbDeviceAutoShareEnabled;

    [ObservableProperty]
    private bool _selectedUsbDeviceGuestAccessBlocked;

    [ObservableProperty]
    private long _resourceMonitorVersion;

    public ObservableCollection<VmDefinition> AvailableVms { get; } = [];

    public ObservableCollection<HyperVSwitchInfo> AvailableSwitches { get; } = [];

    public ObservableCollection<HyperVVmNetworkAdapterInfo> AvailableVmNetworkAdapters { get; } = [];

    public ObservableCollection<VmTrayAdapterOption> AvailableVmTrayAdapterOptions { get; } = [];

    public ObservableCollection<HyperVVmNetworkAdapterInfo> AvailableVmAdaptersForRename { get; } = [];

    public ObservableCollection<HyperVCheckpointInfo> AvailableCheckpoints { get; } = [];

    public ObservableCollection<HyperVCheckpointTreeItem> AvailableCheckpointTree { get; } = [];

    public ObservableCollection<UiNotification> Notifications { get; } = [];

    public ObservableCollection<UsbIpDeviceInfo> UsbDevices { get; } = [];

    public ObservableCollection<HostSharedFolderDefinition> HostSharedFolders { get; } = [];

    public IReadOnlyList<VmImportModeOption> VmImportModeOptions { get; } =
    [
        new() { Key = "copy", Label = "Kopieren (Quellordner + Zielordner)", Description = "Fragt Quellordner und Zielordner ab, kopiert die VM und erzeugt eine neue VM-ID." },
        new() { Key = "register", Label = "Direkt registrieren (nur Quellordner)", Description = "Fragt nur den Quellordner ab und registriert die VM am bestehenden Speicherort." },
        new() { Key = "restore", Label = "Wiederherstellen (nur Quellordner)", Description = "Fragt nur den Quellordner ab und importiert ohne Kopie mit bestehender VM-ID." }
    ];

    public string DefaultSwitchName { get; }

    public string ConfigPath => _configPath;

    public IReadOnlyList<string> AvailableUiThemes { get; } = ["Dark", "Light"];

    public bool HasConfigurationNotice => !string.IsNullOrWhiteSpace(ConfigurationNotice);

    public UiNotification? LatestNotification => Notifications.FirstOrDefault();

    public string LastNotificationText
    {
        get
        {
            var latest = LatestNotification;
            if (latest is null)
            {
                return "Keine Notifications";
            }

            var text = $"[{latest.Timestamp:HH:mm:ss}] [{latest.Level}] {latest.Message}";
            return text.Length <= 120 ? text : $"{text[..117]}...";
        }
    }

    public string LogToggleText => IsLogExpanded ? "▾ Log einklappen" : "▸ Log ausklappen";

    public string SelectedVmDisplayName => SelectedVm?.DisplayLabel ?? "-";

    public bool HasBusyProgress => IsBusy && BusyProgressPercent >= 0;

    public string SelectedVmAdapterSwitchDisplay
    {
        get
        {
            if (SelectedVm is null)
            {
                return "-";
            }

            if (SelectedVmNetworkAdapter is null)
            {
                return SelectedVmCurrentSwitch;
            }

            var adapterName = GetAdapterDisplayName(SelectedVmNetworkAdapter);
            var switchName = NormalizeSwitchDisplayName(SelectedVmNetworkAdapter.SwitchName);
            return $"{adapterName} | {switchName}";
        }
    }

    public IAsyncRelayCommand StartDefaultVmCommand { get; }

    public IAsyncRelayCommand StopDefaultVmCommand { get; }

    public IAsyncRelayCommand CreateCheckpointCommand { get; }

    public IAsyncRelayCommand StartSelectedVmCommand { get; }

    public IAsyncRelayCommand StopSelectedVmCommand { get; }

    public IAsyncRelayCommand TurnOffSelectedVmCommand { get; }

    public IAsyncRelayCommand RestartSelectedVmCommand { get; }

    public IAsyncRelayCommand OpenConsoleCommand { get; }

    public IAsyncRelayCommand ReopenConsoleWithSessionEditCommand { get; }

    public IAsyncRelayCommand ExportSelectedVmCommand { get; }

    public IAsyncRelayCommand CloneSelectedVmCommand { get; }

    public IAsyncRelayCommand ImportVmCommand { get; }

    public IAsyncRelayCommand LoadSwitchesCommand { get; }

    public IAsyncRelayCommand RefreshSwitchesCommand { get; }

    public IAsyncRelayCommand ConnectSelectedSwitchCommand { get; }

    public IAsyncRelayCommand DisconnectSwitchCommand { get; }

    public IAsyncRelayCommand<string> ConnectAdapterToSwitchByKeyCommand { get; }

    public IAsyncRelayCommand<string> DisconnectAdapterByNameCommand { get; }

    public IAsyncRelayCommand RefreshVmStatusCommand { get; }

    public IAsyncRelayCommand LoadCheckpointsCommand { get; }

    public IAsyncRelayCommand ApplyCheckpointCommand { get; }

    public IAsyncRelayCommand DeleteCheckpointCommand { get; }

    public IRelayCommand AddVmCommand { get; }

    public IRelayCommand RemoveVmCommand { get; }

    public IRelayCommand SetDefaultVmCommand { get; }

    public IAsyncRelayCommand RenameVmAdapterCommand { get; }

    public IAsyncRelayCommand SaveConfigCommand { get; }

    public IAsyncRelayCommand ReloadConfigCommand { get; }

    public IAsyncRelayCommand RestartHnsCommand { get; }

    public IAsyncRelayCommand CheckForUpdatesCommand { get; }

    public IAsyncRelayCommand InstallUpdateCommand { get; }

    public IRelayCommand OpenReleasePageCommand { get; }

    public IRelayCommand ToggleLogCommand { get; }

    public IRelayCommand OpenLogFileCommand { get; }

    public IRelayCommand<VmDefinition> SelectVmFromChipCommand { get; }

    public IRelayCommand ClearNotificationsCommand { get; }

    public IRelayCommand CopyNotificationsCommand { get; }

    public IAsyncRelayCommand<string> StartVmByNameCommand { get; }

    public IAsyncRelayCommand<string> StopVmByNameCommand { get; }

    public IAsyncRelayCommand<string> TurnOffVmByNameCommand { get; }

    public IAsyncRelayCommand<string> RestartVmByNameCommand { get; }

    public IAsyncRelayCommand<string> OpenConsoleByNameCommand { get; }

    public IAsyncRelayCommand<string> CreateSnapshotByNameCommand { get; }

    public IAsyncRelayCommand RefreshUsbDevicesCommand { get; }

    public IAsyncRelayCommand BindUsbDeviceCommand { get; }

    public IAsyncRelayCommand UnbindUsbDeviceCommand { get; }

    public IAsyncRelayCommand DetachUsbDeviceCommand { get; }

    public IAsyncRelayCommand UnbindAllUsbDevicesCommand { get; }

    private readonly IHyperVService _hyperVService;
    private readonly IHnsService _hnsService;
    private readonly IConfigService _configService;
    private readonly IStartupService _startupService;
    private readonly IUpdateService _updateService;
    private readonly IUsbIpService _usbIpService;
    private readonly IUiInteropService _uiInteropService;
    private readonly VmTransferOperationReportService _vmTransferOperationReportService = new();
    private readonly string _configPath;

    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private List<string> _trayVmNames = [];
    private readonly Dictionary<string, VmDefinition> _configuredVmDefinitions = new(StringComparer.OrdinalIgnoreCase);
    private static readonly char[] VmAdapterInvalidNameChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];
    private int _selectedVmChangeSuppressionDepth;
    private int _configChangeSuppressionDepth;
    private int _lastSelectedMenuIndex;
    private bool _isHandlingMenuSelectionChange;
    private bool _suppressUsbAutoShareToggleHandling;
    private bool _suppressUsbGuestBlockToggleHandling;
    private static readonly TimeSpan UsbTrayRefreshMaintenanceInterval = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _usbTrayRefreshGate = new(1, 1);
    private readonly SemaphoreSlim _vmStatusRefreshGate = new(1, 1);
    private readonly SemaphoreSlim _guestVmNetworkCommandGate = new(1, 1);
    private readonly HashSet<string> _usbAutoShareDeviceKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, UsbDeviceMetadataEntry> _usbDeviceMetadataByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, UsbDeviceMetadataEntry> _usbMetadataBusAliasByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _usbMetadataBusAliasExpiresUtc = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _lastTrayUsbMaintenanceRefreshUtc = DateTimeOffset.MinValue;
    private IReadOnlyList<UsbIpDeviceInfo> _lastFullUsbInventorySnapshot = [];
    private bool _usbHardwareIdentityMigrationCompleted;
    private bool _usbConfigResetMigrationApplied;
    private bool _usbResetMigrationInfoShown;
    private readonly Dictionary<string, DateTimeOffset> _usbAttachedWithoutAckSinceUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _usbAttachedWithoutAckAttempts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _usbForceDetachFallbackBusIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _usbGuestManagedBusIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _usbVmNotRunningSinceUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _usbVmOffDetachManualRequiredBusIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTimeOffset FirstSeenUtc, DateTimeOffset LastSeenUtc, int Count)> _usbStaleExportHintStateByBusId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTimeOffset FirstSeenUtc, DateTimeOffset LastSeenUtc, int Count)> _usbRemovedSharedDeviceStateByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _resourceMonitorSync = new();
    private readonly Dictionary<string, VmResourceMonitorRuntimeState> _vmMonitorStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<double> _hostCpuHistory = new();
    private readonly Queue<double> _hostRamPressureHistory = new();
    private readonly Dictionary<string, string> _checkpointDescriptionOverridesByKey = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient UpdateDownloadClient = new();
    private int _uiNumLockWatcherIntervalSeconds = 30;
    private bool _lastAppliedDebugLoggingEnabled;
    private int _usbAutoDetachRetryAttempts = DefaultStaleUsbDetachRetryThreshold;
    private TimeSpan _usbAutoDetachGracePeriod = DefaultStaleUsbAttachGracePeriod;
    private TimeSpan _usbAutoDetachRetryDelay = TimeSpan.FromMilliseconds(450);
    private bool _monitorEnabled = true;
    private int _monitorIntervalMs = 1000;
    private int _monitorHistoryMinutes = 5;
    private int _monitorHistorySize = 300;
    private readonly SystemResourceSampler _resourceMonitorHostSampler = new();
    private DateTimeOffset _lastHostResourceSampleUtc = DateTimeOffset.MinValue;
    private double _hostCpuPercent;
    private double _hostRamUsedGb;
    private double _hostRamTotalGb;
    private DateTimeOffset _suppressVmOffUsbAutoDetachUntilUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _suppressGuestDisconnectUsbAutoDetachUntilUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastVmOffDetachSuppressionLogUtc = DateTimeOffset.MinValue;
    private int _suppressedVmOffDetachLogCount;
    private IReadOnlyList<HostVmSwitchInfo> _cachedGuestVmNetworkSwitches = [];
    private DateTimeOffset _cachedGuestVmNetworkSwitchesAtUtc = DateTimeOffset.MinValue;
    private string _cachedGuestVmResolutionSourceVmId = string.Empty;
    private string _cachedGuestVmResolutionGuestComputerName = string.Empty;
    private DateTimeOffset _cachedGuestVmResolutionAtUtc = DateTimeOffset.MinValue;
    private GuestVmNetworkCommandVmResolution? _cachedGuestVmResolution;
    private readonly object _startupReadCacheSync = new();
    private StartupReadCacheSnapshot? _startupReadCacheSnapshot;
    private string _startupReadCacheVmFingerprint = string.Empty;
    private readonly Dictionary<string, (DateTimeOffset CachedAtUtc, IReadOnlyList<HyperVVmNetworkAdapterInfo> Adapters)> _vmNetworkAdaptersRuntimeCacheByVmName = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _vmNetworkLiveRefreshSync = new();
    private readonly HashSet<string> _vmNetworkLiveRefreshPendingByVmName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _vmNetworkLiveRefreshLastStartedByVmName = new(StringComparer.OrdinalIgnoreCase);
    private bool _startupReadCacheApplied;
    private int _consecutiveEmptyVmRefreshCount;
    private bool _lastVmRefreshReturnedEmpty;
    private bool _lastVmRefreshEmptyWasConfirmed;

    private sealed class VmResourceMonitorRuntimeState
    {
        public string VmName { get; set; } = string.Empty;

        public string State { get; set; } = "Guest nicht erreichbar";

        public string ActiveSource { get; set; } = "none";

        public double GuestCpuPercent { get; set; }

        public double GuestRamUsedGb { get; set; }

        public double GuestRamTotalGb { get; set; }

        public DateTimeOffset LastGuestSeenUtc { get; set; } = DateTimeOffset.MinValue;

        public double HostCpuPercent { get; set; }

        public double HostRamUsedGb { get; set; }

        public double HostRamTotalGb { get; set; }

        public DateTimeOffset LastHostSeenUtc { get; set; } = DateTimeOffset.MinValue;

        public double CpuPercent { get; set; }

        public double RamUsedGb { get; set; }

        public double RamTotalGb { get; set; }

        public Queue<double> CpuHistory { get; } = new();

        public Queue<double> RamPressureHistory { get; } = new();
    }

    public event EventHandler? TrayStateChanged;
    public event EventHandler? StartupUpdateAvailable;

    public bool CanPromptSaveOnClose => HasPendingConfigChanges && !IsBusy;

    public bool HasUsbAutoShareConfigured => _usbAutoShareDeviceKeys.Count > 0;

    public bool MonitoringEnabled => _monitorEnabled;

    public int MonitoringIntervalMs => _monitorIntervalMs;

    public int MonitoringHistoryMinutes => _monitorHistoryMinutes;

    public int MonitoringHistorySize => _monitorHistorySize;

    public MainViewModel(
        ConfigLoadResult configResult,
        IHyperVService hyperVService,
        IHnsService hnsService,
        IConfigService configService,
        IStartupService startupService,
        IUpdateService updateService,
        IUsbIpService usbIpService,
        IUiInteropService uiInteropService)
    {
        _hyperVService = hyperVService;
        _hnsService = hnsService;
        _configService = configService;
        _startupService = startupService;
        _updateService = updateService;
        _usbIpService = usbIpService;
        _uiInteropService = uiInteropService;
        SelectedVmImportModeOption = VmImportModeOptions.FirstOrDefault();
        _configPath = configResult.ConfigPath;

        _configChangeSuppressionDepth++;

        WindowTitle = "HyperTool";
        DefaultVmName = configResult.Config.DefaultVmName;
        LastSelectedVmName = configResult.Config.LastSelectedVmName;
        DefaultSwitchName = configResult.Config.DefaultSwitchName;
        VmConnectComputerName = NormalizeVmConnectComputerName(configResult.Config.VmConnectComputerName);
        ConfigurationNotice = configResult.Notice;
        HnsEnabled = configResult.Config.Hns.Enabled;
        HnsAutoRestartAfterDefaultSwitch = configResult.Config.Hns.AutoRestartAfterDefaultSwitch;
        HnsAutoRestartAfterAnyConnect = configResult.Config.Hns.AutoRestartAfterAnyConnect;
        UiEnableTrayIcon = true;
        UiEnableTrayMenu = configResult.Config.Ui.EnableTrayMenu;
        UiStartMinimized = configResult.Config.Ui.StartMinimized;
        UiStartWithWindows = configResult.Config.Ui.StartWithWindows;
        UiOpenConsoleAfterVmStart = configResult.Config.Ui.OpenConsoleAfterVmStart;
        UiRestoreNumLockAfterVmStart = configResult.Config.Ui.RestoreNumLockAfterVmStart;
        UiDebugLoggingEnabled = configResult.Config.Ui.DebugLoggingEnabled;
        _lastAppliedDebugLoggingEnabled = UiDebugLoggingEnabled;
        _uiNumLockWatcherIntervalSeconds = Math.Clamp(configResult.Config.Ui.NumLockWatcherIntervalSeconds, 5, 600);
        UiOpenVmConnectWithSessionEdit = configResult.Config.Ui.OpenVmConnectWithSessionEdit;
        UiTheme = NormalizeUiTheme(configResult.Config.Ui.Theme);
        UpdateCheckOnStartup = configResult.Config.Update.CheckOnStartup;
        GithubOwner = configResult.Config.Update.GitHubOwner;
        GithubRepo = configResult.Config.Update.GitHubRepo;
        HostUsbSharingEnabled = configResult.Config.Usb.Enabled;
        UsbAutoDetachOnClientDisconnect = configResult.Config.Usb.AutoDetachOnClientDisconnect;
        _usbAutoDetachRetryAttempts = Math.Clamp(configResult.Config.Usb.AutoDetachRetryAttempts, 1, 10);
        _usbAutoDetachGracePeriod = TimeSpan.FromSeconds(Math.Clamp(configResult.Config.Usb.AutoDetachGracePeriodSeconds, 5, 300));
        _usbAutoDetachRetryDelay = TimeSpan.FromMilliseconds(Math.Clamp(configResult.Config.Usb.AutoDetachRetryDelayMs, 100, 5000));
        UsbUnshareOnExit = configResult.Config.Usb.UnshareOnExit;
        _monitorEnabled = configResult.Config.Monitoring.Enabled;
        _monitorIntervalMs = configResult.Config.Monitoring.IntervalMs;
        _monitorHistoryMinutes = configResult.Config.Monitoring.GraphHistoryMinutes;
        _monitorHistorySize = configResult.Config.Monitoring.GraphHistorySize;
        HostSharedFoldersEnabled = configResult.Config.SharedFolders.Enabled;
        DefaultVmImportDestinationPath = configResult.Config.DefaultVmImportDestinationPath?.Trim() ?? string.Empty;
        CloneDestinationPath = DefaultVmImportDestinationPath;
        _usbAutoShareDeviceKeys.Clear();
        foreach (var key in configResult.Config.Usb.AutoShareDeviceKeys)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                _usbAutoShareDeviceKeys.Add(key.Trim());
            }
        }
        _usbHardwareIdentityMigrationCompleted = configResult.Config.Usb.HardwareIdentityMigrationCompleted;
        _usbConfigResetMigrationApplied = configResult.Config.Usb.UsbConfigResetMigrationApplied;
        _usbDeviceMetadataByKey.Clear();
        _usbMetadataBusAliasByKey.Clear();
        _usbMetadataBusAliasExpiresUtc.Clear();
        LoadCheckpointDescriptionOverrides(configResult.Config);
        foreach (var metadata in configResult.Config.Usb.DeviceMetadata)
        {
            if (metadata is null)
            {
                continue;
            }

            var deviceKey = (metadata.DeviceKey ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(deviceKey))
            {
                continue;
            }

            var customName = (metadata.CustomName ?? string.Empty).Trim();
            var comment = (metadata.Comment ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(customName) && string.IsNullOrWhiteSpace(comment) && !metadata.BlockInGuest)
            {
                continue;
            }

            _usbDeviceMetadataByKey[deviceKey] = new UsbDeviceMetadataEntry
            {
                DeviceKey = deviceKey,
                CustomName = customName,
                Comment = comment,
                BlockInGuest = metadata.BlockInGuest
            };
        }

        if (!_usbConfigResetMigrationApplied)
        {
            _usbAutoShareDeviceKeys.Clear();
            _usbDeviceMetadataByKey.Clear();
            _usbMetadataBusAliasByKey.Clear();
            _usbMetadataBusAliasExpiresUtc.Clear();
            _usbHardwareIdentityMigrationCompleted = true;
            _usbConfigResetMigrationApplied = true;
            PersistUsbAutoShareConfig();
            AddNotification("USB-Konfiguration wurde für das neue Mapping einmalig zurückgesetzt. Bitte Auto-Share und Kommentare neu setzen.", "Info");
            ShowUsbResetMigrationInfoOnce();
        }

        var removedLegacyUsbKeysOnLoad = PurgeLegacyUsbBusIdKeysInMemory();
        ApplyConfiguredSharedFolders(configResult.Config.SharedFolders.HostDefinitions);

        if (removedLegacyUsbKeysOnLoad)
        {
            PersistUsbAutoShareConfig();
            AddNotification("Alte USB-BUSID-Einträge wurden bereinigt, um falsche Zuordnungen zu vermeiden.", "Info");
        }

        ApplyConfiguredVmDefinitions(configResult.Config.Vms);
        _trayVmNames = NormalizeTrayVmNames(configResult.Config.Ui.TrayVmNames);
        AppVersion = ResolveAppVersion();
        UpdateStatus = "Noch nicht geprüft";

        if (configResult.IsGenerated)
        {
            StatusText = "Beispiel-Konfiguration erzeugt";
        }
        else if (configResult.HasValidationFixes)
        {
            StatusText = "Konfiguration korrigiert geladen";
        }
        else
        {
            StatusText = "Konfiguration geladen";
        }

        StartSelectedVmCommand = new AsyncRelayCommand(StartSelectedVmAsync, CanExecuteStartVmAction);
        StopSelectedVmCommand = new AsyncRelayCommand(StopSelectedVmAsync, CanExecuteStopVmAction);
        TurnOffSelectedVmCommand = new AsyncRelayCommand(TurnOffSelectedVmAsync, CanExecuteStopVmAction);
        RestartSelectedVmCommand = new AsyncRelayCommand(RestartSelectedVmAsync, CanExecuteRestartVmAction);
        OpenConsoleCommand = new AsyncRelayCommand(OpenConsoleAsync, CanExecuteStopVmAction);
        ReopenConsoleWithSessionEditCommand = new AsyncRelayCommand(ReopenConsoleWithSessionEditAsync, CanExecuteVmAction);
        ExportSelectedVmCommand = new AsyncRelayCommand(ExportSelectedVmAsync, () => !IsBusy && SelectedVmForConfig is not null);
        CloneSelectedVmCommand = new AsyncRelayCommand(CloneSelectedVmAsync, () => !IsBusy && SelectedVmForConfig is not null);
        ImportVmCommand = new AsyncRelayCommand(ImportVmAsync, () => !IsBusy);

        LoadSwitchesCommand = new AsyncRelayCommand(() => RefreshSwitchesAsync(), () => !IsBusy);
        RefreshSwitchesCommand = new AsyncRelayCommand(() => RefreshSwitchesAsync(), () => !IsBusy);
        ConnectSelectedSwitchCommand = new AsyncRelayCommand(ConnectSelectedSwitchAsync, () => !IsBusy && SelectedVm is not null && SelectedVmNetworkAdapter is not null && SelectedSwitch is not null && AreSwitchesLoaded);
        DisconnectSwitchCommand = new AsyncRelayCommand(DisconnectSwitchAsync, () => !IsBusy && SelectedVm is not null && SelectedVmNetworkAdapter is not null);
        ConnectAdapterToSwitchByKeyCommand = new AsyncRelayCommand<string>(ConnectAdapterToSwitchByKeyAsync, _ => !IsBusy && SelectedVm is not null && AreSwitchesLoaded);
        DisconnectAdapterByNameCommand = new AsyncRelayCommand<string>(DisconnectAdapterByNameAsync, _ => !IsBusy && SelectedVm is not null);
        RefreshVmStatusCommand = new AsyncRelayCommand(RefreshRuntimeDataAsync, () => !IsBusy);

        LoadCheckpointsCommand = new AsyncRelayCommand(() => LoadCheckpointsAsync(), () => SelectedVm is not null);
        ApplyCheckpointCommand = new AsyncRelayCommand(ApplyCheckpointAsync, () => !IsBusy && SelectedVm is not null && SelectedCheckpoint is not null);
        DeleteCheckpointCommand = new AsyncRelayCommand(DeleteCheckpointAsync, () => !IsBusy && SelectedVm is not null && SelectedCheckpoint is not null);

        AddVmCommand = new RelayCommand(AddVm);
        RemoveVmCommand = new RelayCommand(RemoveSelectedVm);
        SetDefaultVmCommand = new RelayCommand(SetDefaultVmFromSelection);
        RenameVmAdapterCommand = new AsyncRelayCommand(RenameVmAdapterAsync, CanExecuteRenameVmAdapter);
        SaveConfigCommand = new AsyncRelayCommand(SaveConfigAsync, () => !IsBusy);
        ReloadConfigCommand = new AsyncRelayCommand(ReloadConfigAsync, () => !IsBusy);
        RestartHnsCommand = new AsyncRelayCommand(RestartHnsAsync, () => !IsBusy);
        CheckForUpdatesCommand = new AsyncRelayCommand(() => CheckForUpdatesAsync(), () => !IsBusy);
        InstallUpdateCommand = new AsyncRelayCommand(InstallUpdateAsync, () => !IsBusy && UpdateInstallAvailable && !string.IsNullOrWhiteSpace(InstallerDownloadUrl));
        OpenReleasePageCommand = new RelayCommand(OpenReleasePage);
        ToggleLogCommand = new RelayCommand(ToggleLog);
        OpenLogFileCommand = new RelayCommand(OpenLogFile);
        SelectVmFromChipCommand = new RelayCommand<VmDefinition>(SelectVmFromChip);
        ClearNotificationsCommand = new RelayCommand(ClearNotifications);
        CopyNotificationsCommand = new RelayCommand(CopyNotificationsToClipboard);

        StartVmByNameCommand = new AsyncRelayCommand<string>(StartVmByNameAsync, _ => !IsBusy);
        StopVmByNameCommand = new AsyncRelayCommand<string>(StopVmByNameAsync, _ => !IsBusy);
        TurnOffVmByNameCommand = new AsyncRelayCommand<string>(TurnOffVmByNameAsync, _ => !IsBusy);
        RestartVmByNameCommand = new AsyncRelayCommand<string>(RestartVmByNameAsync, _ => !IsBusy);
        OpenConsoleByNameCommand = new AsyncRelayCommand<string>(OpenConsoleByNameAsync, _ => !IsBusy);
        CreateSnapshotByNameCommand = new AsyncRelayCommand<string>(CreateSnapshotByNameAsync, _ => !IsBusy);

        RefreshUsbDevicesCommand = new AsyncRelayCommand(RefreshUsbDevicesAsync, () => !IsBusy && UsbRuntimeAvailable && HostUsbSharingEnabled);
        BindUsbDeviceCommand = new AsyncRelayCommand(BindSelectedUsbDeviceAsync, CanExecuteBindUsbAction);
        UnbindUsbDeviceCommand = new AsyncRelayCommand(UnbindSelectedUsbDeviceAsync, CanExecuteUnbindUsbAction);
        DetachUsbDeviceCommand = new AsyncRelayCommand(DetachSelectedUsbDeviceAsync, CanExecuteDetachUsbAction);
        UnbindAllUsbDevicesCommand = new AsyncRelayCommand(UnbindAllUsbDevicesAsync, CanExecuteUnbindAllUsbAction);

        StartDefaultVmCommand = new AsyncRelayCommand(StartDefaultVmAsync, () => !IsBusy);
        StopDefaultVmCommand = new AsyncRelayCommand(StopDefaultVmAsync, () => !IsBusy);
        CreateCheckpointCommand = new AsyncRelayCommand(CreateCheckpointAsync, CanExecuteVmAction);

        SelectedVmForConfig = SelectedVm;
        SelectedDefaultVmForConfig = SelectedVm;
        CloneRequestedName = BuildDefaultCloneName(SelectedVmForConfig?.Name);

        IsLogExpanded = false;
        Notifications.CollectionChanged += OnNotificationsChanged;

        _configChangeSuppressionDepth--;
        HasPendingConfigChanges = false;
        _lastSelectedMenuIndex = SelectedMenuIndex;

        _ = InitializeAsync();
        _ = RunNumLockWatcherAsync();
    }

    partial void OnIsLogExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(LogToggleText));
    }

    partial void OnAreSwitchesLoadedChanged(bool value)
    {
        ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
    }

    partial void OnConfigurationNoticeChanged(string? value)
    {
        OnPropertyChanged(nameof(HasConfigurationNotice));
    }

    partial void OnIsBusyChanged(bool value)
    {
        StartSelectedVmCommand.NotifyCanExecuteChanged();
        StopSelectedVmCommand.NotifyCanExecuteChanged();
        TurnOffSelectedVmCommand.NotifyCanExecuteChanged();
        RestartSelectedVmCommand.NotifyCanExecuteChanged();
        OpenConsoleCommand.NotifyCanExecuteChanged();
        ReopenConsoleWithSessionEditCommand.NotifyCanExecuteChanged();
        ExportSelectedVmCommand.NotifyCanExecuteChanged();
        CloneSelectedVmCommand.NotifyCanExecuteChanged();
        ImportVmCommand.NotifyCanExecuteChanged();
        LoadSwitchesCommand.NotifyCanExecuteChanged();
        RefreshSwitchesCommand.NotifyCanExecuteChanged();
        ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
        DisconnectSwitchCommand.NotifyCanExecuteChanged();
        ConnectAdapterToSwitchByKeyCommand.NotifyCanExecuteChanged();
        DisconnectAdapterByNameCommand.NotifyCanExecuteChanged();
        RefreshVmStatusCommand.NotifyCanExecuteChanged();
        CreateCheckpointCommand.NotifyCanExecuteChanged();
        LoadCheckpointsCommand.NotifyCanExecuteChanged();
        ApplyCheckpointCommand.NotifyCanExecuteChanged();
        DeleteCheckpointCommand.NotifyCanExecuteChanged();
        LoadCheckpointsCommand.NotifyCanExecuteChanged();
        StartDefaultVmCommand.NotifyCanExecuteChanged();
        StopDefaultVmCommand.NotifyCanExecuteChanged();
        SaveConfigCommand.NotifyCanExecuteChanged();
        ReloadConfigCommand.NotifyCanExecuteChanged();
        RestartHnsCommand.NotifyCanExecuteChanged();
        CheckForUpdatesCommand.NotifyCanExecuteChanged();
        InstallUpdateCommand.NotifyCanExecuteChanged();
        StartVmByNameCommand.NotifyCanExecuteChanged();
        StopVmByNameCommand.NotifyCanExecuteChanged();
        TurnOffVmByNameCommand.NotifyCanExecuteChanged();
        RestartVmByNameCommand.NotifyCanExecuteChanged();
        OpenConsoleByNameCommand.NotifyCanExecuteChanged();
        CreateSnapshotByNameCommand.NotifyCanExecuteChanged();
        RenameVmAdapterCommand.NotifyCanExecuteChanged();
        RefreshUsbDevicesCommand.NotifyCanExecuteChanged();
        BindUsbDeviceCommand.NotifyCanExecuteChanged();
        UnbindUsbDeviceCommand.NotifyCanExecuteChanged();
        DetachUsbDeviceCommand.NotifyCanExecuteChanged();
        UnbindAllUsbDevicesCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasBusyProgress));
    }

    partial void OnBusyProgressPercentChanged(int value)
    {
        OnPropertyChanged(nameof(HasBusyProgress));
    }

    partial void OnSelectedMenuIndexChanged(int value)
    {
        if (_isHandlingMenuSelectionChange)
        {
            _lastSelectedMenuIndex = value;

            if (value == 0)
            {
                _ = HandleNetworkTabActivatedAsync();
            }

            return;
        }

        if (ShouldPromptSaveWhenLeavingConfig(value) && !TryPromptSaveConfigChanges())
        {
            _isHandlingMenuSelectionChange = true;
            try
            {
                SelectedMenuIndex = ConfigMenuIndex;
            }
            finally
            {
                _isHandlingMenuSelectionChange = false;
            }

            _lastSelectedMenuIndex = ConfigMenuIndex;
            return;
        }

        _lastSelectedMenuIndex = value;

        if (value == 0)
        {
            _ = HandleNetworkTabActivatedAsync();
        }
        else if (value == 1)
        {
            _ = LoadUsbDevicesAsync(showNotification: false);
        }
    }

    partial void OnHnsAutoRestartAfterDefaultSwitchChanged(bool value) => MarkConfigDirty();

    partial void OnHnsAutoRestartAfterAnyConnectChanged(bool value) => MarkConfigDirty();

    partial void OnUiEnableTrayMenuChanged(bool value)
    {
        NotifyTrayStateChanged();
        MarkConfigDirty();
    }

    partial void OnUiStartMinimizedChanged(bool value) => MarkConfigDirty();

    partial void OnUiStartWithWindowsChanged(bool value) => MarkConfigDirty();

    partial void OnUiOpenConsoleAfterVmStartChanged(bool value) => MarkConfigDirty();

    partial void OnUiRestoreNumLockAfterVmStartChanged(bool value) => MarkConfigDirty();

    partial void OnUiDebugLoggingEnabledChanged(bool value) => MarkConfigDirty();

    partial void OnUiOpenVmConnectWithSessionEditChanged(bool value) => MarkConfigDirty();

    partial void OnDefaultVmImportDestinationPathChanged(string value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (!string.Equals(value, normalized, StringComparison.Ordinal))
        {
            DefaultVmImportDestinationPath = normalized;
            return;
        }

        MarkConfigDirty();
    }

    partial void OnCloneDestinationPathChanged(string value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (!string.Equals(value, normalized, StringComparison.Ordinal))
        {
            CloneDestinationPath = normalized;
        }
    }

    partial void OnCloneRequestedNameChanged(string value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (!string.Equals(value, normalized, StringComparison.Ordinal))
        {
            CloneRequestedName = normalized;
        }
    }

    partial void OnUiThemeChanged(string value)
    {
        MarkConfigDirty();
    }

    partial void OnVmConnectComputerNameChanged(string value) => MarkConfigDirty();

    partial void OnUpdateCheckOnStartupChanged(bool value) => MarkConfigDirty();

    partial void OnGithubOwnerChanged(string value) => MarkConfigDirty();

    partial void OnGithubRepoChanged(string value) => MarkConfigDirty();

    partial void OnHostUsbSharingEnabledChanged(bool value)
    {
        RefreshUsbDevicesCommand?.NotifyCanExecuteChanged();
        BindUsbDeviceCommand?.NotifyCanExecuteChanged();
        UnbindUsbDeviceCommand?.NotifyCanExecuteChanged();
        DetachUsbDeviceCommand?.NotifyCanExecuteChanged();
        UnbindAllUsbDevicesCommand?.NotifyCanExecuteChanged();

        if (!value)
        {
            UsbDevices.Clear();
            _lastFullUsbInventorySnapshot = [];
            SelectedUsbDevice = null;
            UsbStatusText = "USB Share ist global im Host deaktiviert.";
            UsbRuntimeHintText = string.Empty;
        }

        MarkConfigDirty();
        NotifyTrayStateChanged();
    }

    partial void OnUsbAutoDetachOnClientDisconnectChanged(bool value) => MarkConfigDirty();

    partial void OnUsbUnshareOnExitChanged(bool value) => MarkConfigDirty();

    partial void OnHostSharedFoldersEnabledChanged(bool value)
    {
        MarkConfigDirty();
    }

    public async Task SetHostUsbSharingEnabledAsync(bool enabled)
    {
        if (HostUsbSharingEnabled == enabled)
        {
            return;
        }

        if (!enabled)
        {
            if (!UsbRuntimeAvailable)
            {
                HostUsbSharingEnabled = false;
                return;
            }

            try
            {
                await UnshareAllSharedUsbAsync(
                    timeout: TimeSpan.FromSeconds(20),
                    successMessage: "Beim Deaktivieren wurden {0} USB-Freigabe(n) entfernt.",
                    failedMessage: "Beim Deaktivieren konnten {0} USB-Freigabe(n) nicht entfernt werden.",
                    logContext: "host-usb-disable");
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "USB-Freigaben konnten beim Deaktivieren nicht vollständig entfernt werden.");
                AddNotification("USB-Freigaben konnten nicht vollständig entfernt werden (usbipd ggf. nicht verfügbar).", "Warning");
            }
            finally
            {
                try
                {
                    await _usbIpService.ShutdownElevatedSessionAsync(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Log.Debug(ex, "Elevated USB session could not be closed after disabling host USB sharing.");
                }
            }
        }

        HostUsbSharingEnabled = enabled;
    }

    public Task SetHostSharedFoldersEnabledAsync(bool enabled)
    {
        if (HostSharedFoldersEnabled != enabled)
        {
            HostSharedFoldersEnabled = enabled;
        }

        return Task.CompletedTask;
    }

    partial void OnSelectedVmChanged(VmDefinition? value)
    {
        ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
        CreateCheckpointCommand.NotifyCanExecuteChanged();
        ReopenConsoleWithSessionEditCommand.NotifyCanExecuteChanged();
        SelectedVmForConfig = value;
        OnPropertyChanged(nameof(SelectedVmDisplayName));
        OnPropertyChanged(nameof(SelectedVmAdapterSwitchDisplay));
        NotifyTrayStateChanged();

        if (value is null)
        {
            SelectedVmState = "Unbekannt";
            SelectedVmCurrentSwitch = NotConnectedSwitchDisplay;
            AvailableVmNetworkAdapters.Clear();
            SelectedVmNetworkAdapter = null;
            SelectedSwitch = null;
            NetworkSwitchStatusHint = "Keine VM ausgewählt.";
            AvailableCheckpoints.Clear();
            AvailableCheckpointTree.Clear();
            SelectedCheckpoint = null;
            SelectedCheckpointNode = null;
            return;
        }

        if (_selectedVmChangeSuppressionDepth > 0)
        {
            return;
        }

        LastSelectedVmName = value.Name;
        SelectedVmState = string.IsNullOrWhiteSpace(value.RuntimeState) ? "Unbekannt" : value.RuntimeState;
        SelectedVmCurrentSwitch = NormalizeSwitchDisplayName(value.RuntimeSwitchName);
        AvailableCheckpoints.Clear();
        AvailableCheckpointTree.Clear();
        SelectedCheckpoint = null;
        SelectedCheckpointNode = null;

        var appliedCheckpointCache = TryApplyCheckpointCacheForVm(value.Name);
        SyncSelectedSwitchWithCurrentVm(showNotificationOnMissingSwitch: false);
        _ = PersistSelectedVmAsync(value.Name);

        _ = EnsureSelectedVmNetworkSelectionAsync(showNotificationOnMissingSwitch: false);

        _ = RefreshSelectedVmStatusAfterSelectionAsync(value.Name);
        _ = LoadCheckpointsAsync(showSuccessNotification: !appliedCheckpointCache);
    }

    private async Task RefreshSelectedVmStatusAfterSelectionAsync(string selectedVmName)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            if (SelectedVm is null
                || !string.Equals(SelectedVm.Name, selectedVmName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!IsBusy)
            {
                await RefreshVmStatusAsync();
                return;
            }

            await Task.Delay(200);
        }
    }

    private async Task HandleNetworkTabActivatedAsync()
    {
        if (!AreSwitchesLoaded)
        {
            await RefreshSwitchesAsync();
        }

        await EnsureSelectedVmNetworkSelectionAsync(showNotificationOnMissingSwitch: false);

        if (!_hostNetworkProfileLoadedOnce)
        {
            await RefreshHostNetworkProfileAsync();
        }

        SyncSelectedSwitchWithCurrentVm(showNotificationOnMissingSwitch: false);
    }

    partial void OnUpdateInstallAvailableChanged(bool value)
    {
        InstallUpdateCommand.NotifyCanExecuteChanged();
    }

    partial void OnInstallerDownloadUrlChanged(string value)
    {
        InstallUpdateCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedVmStateChanged(string value)
    {
        StartSelectedVmCommand.NotifyCanExecuteChanged();
        StopSelectedVmCommand.NotifyCanExecuteChanged();
        TurnOffSelectedVmCommand.NotifyCanExecuteChanged();
        RestartSelectedVmCommand.NotifyCanExecuteChanged();
        OpenConsoleCommand.NotifyCanExecuteChanged();
        ReopenConsoleWithSessionEditCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedVmCurrentSwitchChanged(string value)
    {
        OnPropertyChanged(nameof(SelectedVmAdapterSwitchDisplay));
    }

    partial void OnSelectedSwitchChanged(HyperVSwitchInfo? value)
    {
        ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedVmNetworkAdapterChanged(HyperVVmNetworkAdapterInfo? value)
    {
        ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
        DisconnectSwitchCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(SelectedVmAdapterSwitchDisplay));

        if (SelectedVm is null || value is null)
        {
            if (SelectedVm is not null && AvailableVmNetworkAdapters.Count == 0)
            {
                SelectedVmCurrentSwitch = NotConnectedSwitchDisplay;
                NetworkSwitchStatusHint = "Keine VM-Netzwerkkarten gefunden.";
                SelectedSwitch = null;
            }

            return;
        }

        SelectedVmCurrentSwitch = NormalizeSwitchDisplayName(value.SwitchName);

        var selectedVmEntry = AvailableVms.FirstOrDefault(vm =>
            string.Equals(vm.Name, SelectedVm.Name, StringComparison.OrdinalIgnoreCase));

        if (selectedVmEntry is not null)
        {
            selectedVmEntry.RuntimeSwitchName = SelectedVmCurrentSwitch;
        }

        SyncSelectedSwitchWithCurrentVm(showNotificationOnMissingSwitch: false);
    }

    partial void OnSelectedCheckpointChanged(HyperVCheckpointInfo? value)
    {
        ApplyCheckpointCommand.NotifyCanExecuteChanged();
        DeleteCheckpointCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedCheckpointNodeChanged(HyperVCheckpointTreeItem? value)
    {
        SelectedCheckpoint = value?.Checkpoint;
    }

    partial void OnSelectedUsbDeviceChanged(UsbIpDeviceInfo? value)
    {
        BindUsbDeviceCommand.NotifyCanExecuteChanged();
        UnbindUsbDeviceCommand.NotifyCanExecuteChanged();
        DetachUsbDeviceCommand.NotifyCanExecuteChanged();
        UnbindAllUsbDevicesCommand.NotifyCanExecuteChanged();
        _suppressUsbAutoShareToggleHandling = true;
        _suppressUsbGuestBlockToggleHandling = true;
        try
        {
            SelectedUsbDeviceAutoShareEnabled = value is not null && IsUsbAutoShareEnabledForDevice(value);
            SelectedUsbDeviceGuestAccessBlocked = value is not null && value.IsGuestConnectionBlocked;
        }
        finally
        {
            _suppressUsbAutoShareToggleHandling = false;
            _suppressUsbGuestBlockToggleHandling = false;
        }

        NotifyTrayStateChanged();
    }

    partial void OnSelectedUsbDeviceAutoShareEnabledChanged(bool value)
    {
        if (_suppressUsbAutoShareToggleHandling || SelectedUsbDevice is null)
        {
            return;
        }

        var key = BuildUsbAutoShareKey(SelectedUsbDevice);
        if (string.IsNullOrWhiteSpace(key))
        {
            AddNotification("Auto-Share konnte für dieses USB-Gerät nicht gespeichert werden (kein stabiler Schlüssel).", "Warning");
            return;
        }

        var changed = false;
        if (value)
        {
            changed = _usbAutoShareDeviceKeys.Add(key);

            foreach (var aliasKey in BuildUsbIdentityAliasKeys(SelectedUsbDevice)
                         .Where(aliasKey => !string.IsNullOrWhiteSpace(aliasKey)
                                            && !string.Equals(aliasKey, key, StringComparison.OrdinalIgnoreCase))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                // Remove stale alternate keys (especially broad hardware keys)
                // when a more stable key is now available.
                changed = _usbAutoShareDeviceKeys.Remove(aliasKey) || changed;
            }

            foreach (var legacyKey in BuildUsbLegacyAutoShareKeys(SelectedUsbDevice)
                         .Where(legacyKey => !string.IsNullOrWhiteSpace(legacyKey)
                                             && !string.Equals(legacyKey, key, StringComparison.OrdinalIgnoreCase))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                changed = _usbAutoShareDeviceKeys.Remove(legacyKey) || changed;
            }
        }
        else
        {
            changed = _usbAutoShareDeviceKeys.Remove(key);

            foreach (var aliasKey in BuildUsbIdentityAliasKeys(SelectedUsbDevice)
                         .Where(aliasKey => !string.IsNullOrWhiteSpace(aliasKey))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                changed = _usbAutoShareDeviceKeys.Remove(aliasKey) || changed;
            }

            foreach (var legacyKey in BuildUsbLegacyAutoShareKeys(SelectedUsbDevice))
            {
                changed = _usbAutoShareDeviceKeys.Remove(legacyKey) || changed;
            }
        }

        if (!changed)
        {
            return;
        }

        PersistUsbAutoShareConfig();
        AddNotification(value
                ? $"Auto-Share für USB-Gerät '{SelectedUsbDevice.Description}' aktiviert."
                : $"Auto-Share für USB-Gerät '{SelectedUsbDevice.Description}' deaktiviert.",
            "Info");

        if (value
            && !IsBusy
            && !SelectedUsbDevice.IsShared
            && !string.IsNullOrWhiteSpace(SelectedUsbDevice.BusId))
        {
            _ = BindSelectedUsbDeviceAsync();
        }
    }

    partial void OnSelectedUsbDeviceGuestAccessBlockedChanged(bool value)
    {
        if (_suppressUsbGuestBlockToggleHandling || SelectedUsbDevice is null)
        {
            return;
        }

        if (TryUpdateUsbMetadata(SelectedUsbDevice, SelectedUsbDevice.CustomName, SelectedUsbDevice.CustomComment, out _, value))
        {
            AddNotification(value
                ? "USB-Gerät für Guest-Verbindung gesperrt."
                : "USB-Gerät für Guest-Verbindung freigegeben.", "Info");
        }
    }

    partial void OnSelectedVmForConfigChanged(VmDefinition? value)
    {
        RemoveVmCommand.NotifyCanExecuteChanged();
        ExportSelectedVmCommand.NotifyCanExecuteChanged();
        CloneSelectedVmCommand.NotifyCanExecuteChanged();
        RenameVmAdapterCommand.NotifyCanExecuteChanged();
        UpdateVmAdapterRenameValidationState();
        CloneRequestedName = BuildDefaultCloneName(value?.Name);

        _configChangeSuppressionDepth++;
        try
        {
            SelectedVmOpenConsoleWithSessionEdit = value?.OpenConsoleWithSessionEdit ?? false;
        }
        finally
        {
            _configChangeSuppressionDepth--;
        }

        _ = LoadVmAdaptersForConfigAsync(value);
    }

    partial void OnSelectedVmOpenConsoleWithSessionEditChanged(bool value)
    {
        if (SelectedVmForConfig is null)
        {
            return;
        }

        SelectedVmForConfig.OpenConsoleWithSessionEdit = value;
        MarkConfigDirty();
    }

    partial void OnSelectedVmTrayAdapterOptionChanged(VmTrayAdapterOption? value)
    {
        if (SelectedVmForConfig is null || value is null)
        {
            return;
        }

        SelectedVmForConfig.TrayAdapterName = value.AdapterName?.Trim() ?? string.Empty;
        NotifyTrayStateChanged();
        MarkConfigDirty();
    }

    partial void OnSelectedVmAdapterForRenameChanged(HyperVVmNetworkAdapterInfo? value)
    {
        UpdateVmAdapterRenameValidationState();
        RenameVmAdapterCommand.NotifyCanExecuteChanged();
    }

    partial void OnNewVmAdapterNameChanged(string value)
    {
        UpdateVmAdapterRenameValidationState();
        RenameVmAdapterCommand.NotifyCanExecuteChanged();
    }

    private bool CanExecuteVmAction() => !IsBusy && SelectedVm is not null;

    private bool CanExecuteBindUsbAction()
    {
         return !IsBusy
                         && HostUsbSharingEnabled
             && UsbRuntimeAvailable
               && SelectedUsbDevice is not null
               && !string.IsNullOrWhiteSpace(SelectedUsbDevice.BusId)
               && !SelectedUsbDevice.IsShared;
    }

    private bool CanExecuteUnbindUsbAction()
    {
         return !IsBusy
                         && HostUsbSharingEnabled
             && UsbRuntimeAvailable
               && SelectedUsbDevice is not null
               && !string.IsNullOrWhiteSpace(SelectedUsbDevice.BusId)
               && SelectedUsbDevice.IsShared;
    }

    private bool CanExecuteDetachUsbAction()
    {
         return !IsBusy
                         && HostUsbSharingEnabled
             && UsbRuntimeAvailable
               && SelectedUsbDevice is not null
               && !string.IsNullOrWhiteSpace(SelectedUsbDevice.BusId)
               && SelectedUsbDevice.IsAttached;
    }

        private bool CanExecuteUnbindAllUsbAction()
        {
            return !IsBusy
                        && HostUsbSharingEnabled
               && UsbRuntimeAvailable;
        }

    private bool CanExecuteStartVmAction() => CanExecuteVmAction() && !IsRunningState(SelectedVmState);


    partial void OnUsbRuntimeAvailableChanged(bool value)
    {
        RefreshUsbDevicesCommand.NotifyCanExecuteChanged();
        BindUsbDeviceCommand.NotifyCanExecuteChanged();
        UnbindUsbDeviceCommand.NotifyCanExecuteChanged();
        DetachUsbDeviceCommand.NotifyCanExecuteChanged();
        UnbindAllUsbDevicesCommand.NotifyCanExecuteChanged();

        if (!value && HostUsbSharingEnabled)
        {
            HostUsbSharingEnabled = false;
        }
    }
    private bool CanExecuteStopVmAction() => CanExecuteVmAction() && IsRunningState(SelectedVmState);

    private bool CanExecuteRestartVmAction() => CanExecuteVmAction() && IsRunningState(SelectedVmState);

    private static bool IsRunningState(string? state)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return false;
        }

        return state.Contains("Running", StringComparison.OrdinalIgnoreCase)
               || state.Contains("Läuft", StringComparison.OrdinalIgnoreCase);
    }

    private async Task InitializeAsync()
    {
        LogHostDebug("host.init.begin SelectedMenuIndex={SelectedMenuIndex}; UpdateCheckOnStartup={UpdateCheckOnStartup}; TrayVmCount={TrayVmCount}",
            SelectedMenuIndex,
            UpdateCheckOnStartup,
            _trayVmNames.Count);

        TryApplyStartupReadCache();

        _ = RefreshStartupDataInBackgroundAsync();
        _ = RefreshUsbRuntimeAvailabilityAsync();
        _ = RefreshRestoreTransferMatrixFromLatestReportAsync();

        if (UpdateCheckOnStartup)
        {
            _ = CheckForUpdatesAsync(isStartupCheck: true);
        }

        LogHostDebug("host.init.scheduled StartupBackgroundRefresh=True; UsbRuntimeRefresh=True; UpdateCheckScheduled={UpdateCheckScheduled}", UpdateCheckOnStartup);

        await Task.CompletedTask;
    }

    public async Task RefreshUsbRuntimeAvailabilityAsync()
    {
        LogHostDebug("host.usb.runtime.refresh.begin");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await _usbIpService.GetDevicesAsync(cts.Token);

            UsbRuntimeAvailable = true;
            UsbRuntimeHintText = string.Empty;
            LogHostDebug("host.usb.runtime.refresh.ok RuntimeAvailable={RuntimeAvailable}", UsbRuntimeAvailable);
        }
        catch (Exception ex) when (IsUsbRuntimeMissing(ex.Message))
        {
            UsbRuntimeAvailable = false;
            UsbRuntimeHintText = "USB-Funktion deaktiviert: usbipd-win ist nicht installiert. Quelle: https://github.com/dorssel/usbipd-win";
            UsbStatusText = BuildUsbUnavailableStatus(ex.Message);
            LogHostDebug("host.usb.runtime.refresh.missing Message={Message}", ex.Message);

            if (HostUsbSharingEnabled)
            {
                HostUsbSharingEnabled = false;
            }
        }
        catch
        {
            LogHostDebug("host.usb.runtime.refresh.failed.unknown");
        }
    }

    private string GetStartupReadCachePath()
    {
        var appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(appDataPath, "HyperTool", "cache", "host-startup-read-cache.json");
    }

    private void TryApplyStartupReadCache()
    {
        if (!TryReadStartupReadCache(out var cache))
        {
            return;
        }

        if (DateTimeOffset.UtcNow - cache.CapturedAtUtc > StartupReadCacheMaxAge)
        {
            return;
        }

        if (cache.Vms.Count > 0)
        {
            ApplyRuntimeVmSnapshot(cache.Vms, showSuccessNotification: false);
            _startupReadCacheApplied = true;
        }

        if (cache.Switches.Count > 0)
        {
            AvailableSwitches.Clear();
            foreach (var vmSwitch in cache.Switches.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
            {
                AvailableSwitches.Add(vmSwitch);
            }

            AreSwitchesLoaded = true;
            SyncSelectedSwitchWithCurrentVm(showNotificationOnMissingSwitch: false);
            NotifyTrayStateChanged();
            _startupReadCacheApplied = true;
        }

        if (cache.VmNetworkAdapters.Count > 0)
        {
            foreach (var entry in cache.VmNetworkAdapters)
            {
                var vmName = (entry?.VmName ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(vmName))
                {
                    continue;
                }

                var normalizedAdapters = NormalizeVmNetworkAdapters(entry?.Adapters ?? []);
                if (normalizedAdapters.Count == 0)
                {
                    continue;
                }

                UpdateVmNetworkAdapterRuntimeCache(vmName, normalizedAdapters);
            }

            _startupReadCacheApplied = true;
        }

        // Apply cached adapter state for the currently selected VM immediately so the
        // network section is populated before slower live Hyper-V refreshes finish.
        if (SelectedVm is not null
            && TryGetStartupCachedVmNetworkAdapters(SelectedVm.Name, out var cachedSelectedVmAdapters))
        {
            ApplyVmNetworkAdaptersToSelection(
                SelectedVm.Name,
                cachedSelectedVmAdapters,
                SelectedVmNetworkAdapter?.Name,
                showNotificationOnMissingSwitch: false);
            _startupReadCacheApplied = true;
        }

        if (_startupReadCacheApplied)
        {
            AddNotification("Startup-Cache geladen. Live-Refresh läuft im Hintergrund.", "Info");
        }
    }

    private async Task RefreshStartupDataInBackgroundAsync()
    {
        LogHostDebug("host.startup.refresh.begin StartupCacheApplied={StartupCacheApplied}", _startupReadCacheApplied);
        try
        {
            // Prioritize VM + adapter/switch visibility first.
            await LoadVmsFromHyperVWithRetryAsync(showSuccessNotification: !_startupReadCacheApplied, useBusyIndicator: false, persistStartupCache: true);
            LogHostDebug("host.startup.refresh.vms.done VmCount={VmCount}", AvailableVms.Count);

            // Warm cache for selected/tray VMs in background so tray network menus open faster.
            _ = WarmVmNetworkAdapterCacheForPriorityVmsAsync();
            LogHostDebug("host.startup.refresh.adapterwarmup.scheduled");

            var selectedVmNetworkTask = EnsureSelectedVmNetworkSelectionAsync(showNotificationOnMissingSwitch: false);
            var switchesTask = RefreshSwitchesAsync(showSuccessNotification: !_startupReadCacheApplied, useBusyIndicator: false, persistStartupCache: true);
            await Task.WhenAll(selectedVmNetworkTask, switchesTask);
            LogHostDebug("host.startup.refresh.network.done SelectedVm={SelectedVm}; AdapterCount={AdapterCount}; SwitchCount={SwitchCount}",
                SelectedVm?.Name ?? "<none>",
                AvailableVmNetworkAdapters.Count,
                AvailableSwitches.Count);

            // Secondary startup data can complete afterward.
            await RefreshHostNetworkProfileAsync();
            await WarmHostNetworkAdapterCacheAsync();
            await RefreshVmStatusAsync();
            await LoadCheckpointsAsync();
            LogHostDebug("host.startup.refresh.final.done");
        }
        catch (OperationCanceledException)
        {
            LogHostDebug("host.startup.refresh.cancelled");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Startup background refresh failed.");
        }
    }

    private async Task WarmVmNetworkAdapterCacheForPriorityVmsAsync()
    {
        try
        {
            var priorityVmNames = new List<string>();

            if (SelectedVm is not null && !string.IsNullOrWhiteSpace(SelectedVm.Name))
            {
                priorityVmNames.Add(SelectedVm.Name.Trim());
            }

            if (_trayVmNames.Count > 0)
            {
                priorityVmNames.AddRange(_trayVmNames.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()));
            }

            if (priorityVmNames.Count == 0)
            {
                priorityVmNames.AddRange(AvailableVms.Select(vm => vm.Name).Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()));
            }

            var dedupedVmNames = priorityVmNames
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(StartupVmNetworkAdapterWarmupLimit)
                .ToList();

            foreach (var vmName in dedupedVmNames)
            {
                if (TryGetFreshVmNetworkAdapterRuntimeCache(vmName, out _))
                {
                    continue;
                }

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
                timeoutCts.CancelAfter(VmNetworkAdapterWarmupTimeout);

                IReadOnlyList<HyperVVmNetworkAdapterInfo> adapters;
                try
                {
                    adapters = await _hyperVService.GetVmNetworkAdaptersAsync(vmName, timeoutCts.Token);
                }
                catch (OperationCanceledException)
                {
                    continue;
                }

                var normalizedAdapters = NormalizeVmNetworkAdapters(adapters);
                if (normalizedAdapters.Count == 0)
                {
                    continue;
                }

                UpdateVmNetworkAdapterRuntimeCache(vmName, normalizedAdapters);
                UpdateStartupReadCache(vmNetworkAdaptersVmName: vmName, vmNetworkAdapters: normalizedAdapters);
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Startup VM network adapter cache warm-up failed.");
        }
    }

    private void ApplyRuntimeVmSnapshot(IReadOnlyList<HyperVVmInfo> vms, bool showSuccessNotification)
    {
        if (vms.Count == 0)
        {
            AvailableVms.Clear();
            SelectedVm = null;
            SelectedVmForConfig = null;
            SelectedDefaultVmForConfig = null;
            SelectedVmState = "Unbekannt";
            SelectedVmCurrentSwitch = NotConnectedSwitchDisplay;
            return;
        }

        var existingLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var existingTrayAdapters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var existingSessionEditPreference = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        foreach (var configured in _configuredVmDefinitions.Values)
        {
            if (!string.IsNullOrWhiteSpace(configured.Name))
            {
                existingLabels[configured.Name] = configured.Label;
                existingTrayAdapters[configured.Name] = configured.TrayAdapterName;
                existingSessionEditPreference[configured.Name] = configured.OpenConsoleWithSessionEdit;
            }
        }

        foreach (var vm in AvailableVms)
        {
            existingLabels[vm.Name] = vm.Label;
            existingTrayAdapters[vm.Name] = vm.TrayAdapterName;
            existingSessionEditPreference[vm.Name] = vm.OpenConsoleWithSessionEdit;
        }

        var orderedVms = vms.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList();

        if (IsRuntimeVmSnapshotUnchanged(orderedVms))
        {
            if (SelectedVm is not null)
            {
                var selectedVmRuntime = orderedVms.FirstOrDefault(item =>
                    string.Equals(item.Name, SelectedVm.Name, StringComparison.OrdinalIgnoreCase));
                if (selectedVmRuntime is not null)
                {
                    SelectedVmState = selectedVmRuntime.State;
                    SelectedVmCurrentSwitch = NormalizeSwitchDisplayName(selectedVmRuntime.CurrentSwitchName);
                }
            }

            ReconcileVmMonitoringRuntimeStates();
            NotifyTrayStateChanged();

            if (showSuccessNotification)
            {
                AddNotification($"{orderedVms.Count} Hyper-V VM(s) automatisch geladen.", "Info");
            }

            LogHostDebug("host.vms.snapshot.unchanged VmCount={VmCount}", orderedVms.Count);
            return;
        }

        AvailableVms.Clear();
        foreach (var vmInfo in orderedVms)
        {
            var label = existingLabels.TryGetValue(vmInfo.Name, out var existingLabel) && !string.IsNullOrWhiteSpace(existingLabel)
                ? existingLabel
                : vmInfo.Name;

            AvailableVms.Add(new VmDefinition
            {
                Name = vmInfo.Name,
                VmId = vmInfo.VmId,
                Label = label,
                RuntimeState = vmInfo.State,
                RuntimeSwitchName = NormalizeSwitchDisplayName(vmInfo.CurrentSwitchName),
                HasMountedIso = vmInfo.HasMountedIso,
                MountedIsoPath = vmInfo.MountedIsoPath,
                TrayAdapterName = existingTrayAdapters.TryGetValue(vmInfo.Name, out var trayAdapterName) ? trayAdapterName : string.Empty,
                OpenConsoleWithSessionEdit = existingSessionEditPreference.TryGetValue(vmInfo.Name, out var openWithSessionEdit) && openWithSessionEdit
            });
        }

        if (AvailableVms.Count > 0 && !AvailableVms.Any(vm => string.Equals(vm.Name, DefaultVmName, StringComparison.OrdinalIgnoreCase)))
        {
            DefaultVmName = AvailableVms[0].Name;
        }

        var preferredVmName = !string.IsNullOrWhiteSpace(LastSelectedVmName)
            ? LastSelectedVmName
            : DefaultVmName;

        SetSelectedVmInternal(AvailableVms.FirstOrDefault(vm => string.Equals(vm.Name, preferredVmName, StringComparison.OrdinalIgnoreCase))
                              ?? AvailableVms.FirstOrDefault());
        SelectedVmForConfig = SelectedVm;
        SelectedDefaultVmForConfig = AvailableVms.FirstOrDefault(vm => string.Equals(vm.Name, DefaultVmName, StringComparison.OrdinalIgnoreCase))
                                   ?? SelectedVm;
        ReconcileVmMonitoringRuntimeStates();
        NotifyTrayStateChanged();

        if (showSuccessNotification)
        {
            AddNotification($"{AvailableVms.Count} Hyper-V VM(s) automatisch geladen.", "Info");
        }
    }

    private bool IsRuntimeVmSnapshotUnchanged(IReadOnlyList<HyperVVmInfo> orderedVms)
    {
        if (orderedVms.Count != AvailableVms.Count)
        {
            return false;
        }

        for (var index = 0; index < orderedVms.Count; index++)
        {
            var incoming = orderedVms[index];
            var existing = AvailableVms[index];

            if (!string.Equals(existing.Name, incoming.Name, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(existing.VmId, incoming.VmId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(existing.RuntimeState, incoming.State, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(existing.RuntimeSwitchName, NormalizeSwitchDisplayName(incoming.CurrentSwitchName), StringComparison.OrdinalIgnoreCase)
                || existing.HasMountedIso != incoming.HasMountedIso
                || !string.Equals(existing.MountedIsoPath ?? string.Empty, incoming.MountedIsoPath ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private async Task LoadVmsFromHyperVWithRetryAsync(bool showSuccessNotification = true, bool useBusyIndicator = true, bool persistStartupCache = true)
    {
        using var telemetryScope = OrchestrationTelemetry.Begin(
            operation: "host.vm.list.refresh",
            source: "MainViewModel.LoadVmsFromHyperVWithRetryAsync",
            fingerprint: $"busy:{useBusyIndicator}|persist:{persistStartupCache}|notify:{showSuccessNotification}");

        var retryDelays = new[] { 300, 700, 1500 };
        Exception? lastException = null;
        var hadVmSnapshotBeforeRefresh = AvailableVms.Count > 0;
        LogHostDebug("host.vms.retry.begin HadSnapshot={HadSnapshot}; BusyIndicator={BusyIndicator}; PersistStartupCache={PersistStartupCache}",
            hadVmSnapshotBeforeRefresh,
            useBusyIndicator,
            persistStartupCache);

        for (var attempt = 0; attempt <= retryDelays.Length; attempt++)
        {
            LogHostDebug("host.vms.retry.attempt Attempt={Attempt}", attempt + 1);
            try
            {
                await LoadVmsFromHyperVAsync(showSuccessNotification, useBusyIndicator, persistStartupCache);

                if (StatusText.Equals("Keine Berechtigung", StringComparison.OrdinalIgnoreCase))
                {
                    lastException = new UnauthorizedAccessException("Keine Berechtigung für Hyper-V.");
                    break;
                }

                if (_lastVmRefreshReturnedEmpty)
                {
                    var isFinalAttempt = attempt >= retryDelays.Length;
                    if (_lastVmRefreshEmptyWasConfirmed && isFinalAttempt)
                    {
                        LogHostDebug("host.vms.retry.empty.confirmed.final Attempt={Attempt}", attempt + 1);
                        break;
                    }

                    LogHostDebug("host.vms.retry.empty.transient Attempt={Attempt}; Confirmed={Confirmed}", attempt + 1, _lastVmRefreshEmptyWasConfirmed);
                    continue;
                }

                if (AvailableVms.Count > 0)
                {
                    LogHostDebug("host.vms.retry.success Attempt={Attempt}; VmCount={VmCount}", attempt + 1, AvailableVms.Count);
                    telemetryScope.MarkSuccess($"attempt:{attempt + 1}|vm-count:{AvailableVms.Count}");
                    return;
                }
            }
            catch (Exception ex)
            {
                lastException = ex;
                LogHostDebug("host.vms.retry.exception Attempt={Attempt}; Type={Type}; Message={Message}",
                    attempt + 1,
                    ex.GetType().Name,
                    ex.Message);
            }

            if (attempt < retryDelays.Length)
            {
                await Task.Delay(retryDelays[attempt]);
            }
        }

        if (lastException is not null)
        {
            var message = lastException is UnauthorizedAccessException
                ? "Hyper-V Zugriff verweigert. Bitte HyperTool als Administrator starten oder Benutzerrechte für Hyper-V setzen."
                : $"Hyper-V scheint nicht verfügbar: {lastException.Message}";

            AddNotification(message, "Warning");
            StatusText = "Hyper-V nicht verfügbar";
            LogHostDebug("host.vms.retry.fail.exception FinalMessage={FinalMessage}", message);
            telemetryScope.MarkFailure("hyperv-unavailable", lastException);
            return;
        }

        if (AvailableVms.Count > 0)
        {
            StatusText = "Bereit";
            LogHostDebug("host.vms.retry.end.kept-existing VmCount={VmCount}", AvailableVms.Count);
            telemetryScope.MarkSuccess($"kept-existing|vm-count:{AvailableVms.Count}");
            return;
        }

        if (TryGetFreshStartupVmCacheSnapshot(out var cachedVms))
        {
            ApplyRuntimeVmSnapshot(cachedVms, showSuccessNotification: false);
            _consecutiveEmptyVmRefreshCount = 0;
            _lastVmRefreshReturnedEmpty = false;
            _lastVmRefreshEmptyWasConfirmed = false;

            var fallbackMessage = hadVmSnapshotBeforeRefresh
                ? "Live-Hyper-V lieferte vorübergehend keine VM-Liste. Letzte bekannte VM-Liste wurde aus dem Cache wiederhergestellt."
                : "Live-Hyper-V lieferte vorübergehend keine VM-Liste. VM-Liste wurde aus dem Startup-Cache geladen.";
            AddNotification(fallbackMessage, "Warning");
            StatusText = "Bereit";
            LogHostDebug("host.vms.retry.cache-fallback.applied VmCount={VmCount}", AvailableVms.Count);
            telemetryScope.MarkSuccess($"cache-fallback|vm-count:{AvailableVms.Count}");
            return;
        }

        AddNotification("Keine Hyper-V VMs gefunden. Bitte Hyper-V aktivieren/installieren.", "Warning");
        StatusText = "Keine Hyper-V VMs gefunden";
        LogHostDebug("host.vms.retry.end.empty");
        telemetryScope.MarkFailure("no-vms-found");
    }

    private async Task LoadVmsFromHyperVAsync(bool showSuccessNotification = true, bool useBusyIndicator = true, bool persistStartupCache = true)
    {
        async Task loadAction(CancellationToken token)
        {
            LogHostDebug("host.vms.load.begin");
            var vms = await _hyperVService.GetVmsAsync(token);
            LogHostDebug("host.vms.load.result RawVmCount={RawVmCount}", vms.Count);

            _lastVmRefreshReturnedEmpty = vms.Count == 0;
            _lastVmRefreshEmptyWasConfirmed = false;

            if (!_lastVmRefreshReturnedEmpty)
            {
                _consecutiveEmptyVmRefreshCount = 0;
                ApplyRuntimeVmSnapshot(vms, showSuccessNotification);
                LogHostDebug("host.vms.load.applied VmCount={VmCount}", AvailableVms.Count);
                if (persistStartupCache)
                {
                    if (TryPersistStartupVmCacheIfChanged(vms))
                    {
                        LogHostDebug("host.vms.load.cache.updated");
                    }
                    else
                    {
                        LogHostDebug("host.vms.load.cache.skip-unchanged");
                    }
                }

                return;
            }

            _consecutiveEmptyVmRefreshCount++;
            _lastVmRefreshEmptyWasConfirmed = _consecutiveEmptyVmRefreshCount >= 2;

            if (!_lastVmRefreshEmptyWasConfirmed)
            {
                Log.Warning(
                    "Hyper-V VM refresh returned an empty list. Keeping previous VM snapshot until a second consecutive empty refresh confirms it.");
                LogHostDebug("host.vms.load.empty.first-confirmation PendingCount={PendingCount}", _consecutiveEmptyVmRefreshCount);
                return;
            }

            ApplyRuntimeVmSnapshot(vms, showSuccessNotification);
            if (persistStartupCache)
            {
                if (TryPersistStartupVmCacheIfChanged(vms))
                {
                    LogHostDebug("host.vms.load.empty.confirmed.cache.updated");
                }
                else
                {
                    LogHostDebug("host.vms.load.empty.confirmed.cache.skip-unchanged");
                }
            }
        }

        if (useBusyIndicator)
        {
            await ExecuteBusyActionAsync("Hyper-V VMs werden geladen...", loadAction, showNotificationOnErrorOnly: true);
        }
        else
        {
            await loadAction(_lifetimeCancellation.Token);
        }
    }

    private async Task StartSelectedVmAsync()
    {
        await ExecuteBusyActionAsync("VM wird gestartet...", async token =>
        {
            await _hyperVService.StartVmAsync(SelectedVm!.Name, token);
            AddNotification($"VM '{SelectedVm.Name}' gestartet.", "Success");

            if (UiOpenConsoleAfterVmStart)
            {
                await OpenVmConsoleAfterStartAsync(SelectedVm.Name, token);
                AddNotification($"Konsole für '{SelectedVm.Name}' geöffnet.", "Info");
            }
        });
        await RefreshVmStatusAsync();
    }

    private async Task StopSelectedVmAsync()
    {
        await ExecuteBusyActionAsync("VM wird gestoppt...", async token =>
        {
            await _hyperVService.StopVmGracefulAsync(SelectedVm!.Name, token);
            AddNotification($"VM '{SelectedVm.Name}' graceful gestoppt.", "Success");
        });
        await RefreshVmStatusAsync();
    }

    private async Task TurnOffSelectedVmAsync()
    {
        await ExecuteBusyActionAsync("VM wird hart ausgeschaltet...", async token =>
        {
            await _hyperVService.TurnOffVmAsync(SelectedVm!.Name, token);
            AddNotification($"VM '{SelectedVm.Name}' hart ausgeschaltet.", "Warning");
        });
        await RefreshVmStatusAsync();
    }

    private async Task RestartSelectedVmAsync()
    {
        await ExecuteBusyActionAsync("VM wird neu gestartet...", async token =>
        {
            await _hyperVService.RestartVmAsync(SelectedVm!.Name, token);
            AddNotification($"VM '{SelectedVm.Name}' neu gestartet.", "Success");
        });
        await RefreshVmStatusAsync();
    }

    private async Task OpenConsoleAsync()
    {
        await ExecuteBusyActionAsync("vmconnect wird geöffnet...", async token =>
        {
            await _hyperVService.OpenVmConnectAsync(SelectedVm!.Name, VmConnectComputerName, ShouldOpenConsoleWithSessionEdit(SelectedVm!.Name), token);
            AddNotification($"Konsole für '{SelectedVm.Name}' geöffnet.", "Info");
        });
    }

    private async Task ReopenConsoleWithSessionEditAsync()
    {
        if (SelectedVm is null)
        {
            return;
        }

        var vmName = SelectedVm.Name;

        await ExecuteBusyActionAsync("Konsole wird mit Sitzungsbearbeitung neu aufgebaut...", async token =>
        {
            await _hyperVService.ReopenVmConnectWithSessionEditAsync(vmName, VmConnectComputerName, token);
            AddNotification($"Konsole für '{vmName}' wurde mit Sitzungsbearbeitung neu aufgebaut.", "Info");
        });
    }

    private async Task ExportSelectedVmAsync()
    {
        if (SelectedVmForConfig is null)
        {
            return;
        }

        var vmName = SelectedVmForConfig.Name;
        VmTransferOperationReport? report = null;
        var exportPath = string.Empty;

        try
        {
            var selectedFolder = PickFolderPath($"Zielordner für Backup-Export von '{vmName}' auswählen");
            if (string.IsNullOrWhiteSpace(selectedFolder))
            {
                AddNotification("VM-Export abgebrochen.", "Info");
                return;
            }

            exportPath = Path.Combine(selectedFolder, $"{vmName}-{DateTime.Now:yyyyMMdd-HHmmss}");
            report = new VmTransferOperationReport
            {
                OperationId = _vmTransferOperationReportService.CreateOperationId("export"),
                OperationType = "export",
                VmName = vmName,
                RequestedVmName = vmName,
                Mode = "export",
                SourcePath = vmName,
                DestinationPath = exportPath,
                StartedAtUtc = DateTimeOffset.UtcNow
            };

            var spaceCheck = await _hyperVService.CheckExportDiskSpaceAsync(vmName, exportPath, _lifetimeCancellation.Token);
            if (!spaceCheck.HasEnoughSpace)
            {
                AddNotification(
                    $"Zu wenig Speicherplatz auf {spaceCheck.TargetDrive}: benötigt {FormatByteSize(spaceCheck.RequiredBytes)}, verfügbar {FormatByteSize(spaceCheck.AvailableBytes)}.",
                    "Error");

                report.Success = false;
                report.VerificationPassed = false;
                report.FailureMessage = "Export wegen fehlendem Speicherplatz abgebrochen.";
                report.VerificationSummary = "Speicherplatzprüfung fehlgeschlagen.";
                return;
            }

            Directory.CreateDirectory(exportPath);

            var hasReliableProgress = false;
            var progress = new Progress<int>(percent =>
            {
                var clampedPercent = Math.Clamp(percent, 0, 100);

                if (!hasReliableProgress)
                {
                    if (clampedPercent < 2)
                    {
                        BusyProgressPercent = -1;
                        BusyText = $"VM '{vmName}' wird exportiert... (Fortschritt wird von Hyper-V ermittelt)";
                        return;
                    }

                    hasReliableProgress = true;
                }

                BusyProgressPercent = clampedPercent;
                BusyText = $"VM '{vmName}' wird exportiert... {clampedPercent}%";
            });

            await ExecuteBusyActionAsync($"VM '{vmName}' wird exportiert...", async token =>
            {
                BusyProgressPercent = -1;
                BusyText = $"VM '{vmName}' wird exportiert... (Fortschritt wird von Hyper-V ermittelt)";
                await _hyperVService.ExportVmAsync(vmName, exportPath, progress, token);
                AddNotification($"VM '{vmName}' exportiert nach: {exportPath}", "Success");
            });

            report.Success = true;
            report.VerificationPassed = VmTransferOperationReportService.ContainsVmConfigArtifacts(exportPath);
            report.VerificationSummary = report.VerificationPassed
                ? "Export enthält Hyper-V-Konfigurationsartefakte (.vmcx/.xml)."
                : "Export abgeschlossen, aber keine Hyper-V-Konfigurationsartefakte gefunden.";

            if (!report.VerificationPassed)
            {
                report.Warnings.Add("Keine Hyper-V-Konfigurationsartefakte im Export gefunden.");
                AddNotification("Export abgeschlossen, aber ohne erkennbare VM-Konfigurationsartefakte. Bitte Sicherung prüfen.", "Warning");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "VM export failed for {VmName}.", vmName);
            AddNotification($"VM-Export fehlgeschlagen: {ex.Message}", "Error");

            report ??= new VmTransferOperationReport
            {
                OperationId = _vmTransferOperationReportService.CreateOperationId("export"),
                OperationType = "export",
                VmName = vmName,
                RequestedVmName = vmName,
                Mode = "export",
                SourcePath = vmName,
                DestinationPath = exportPath,
                StartedAtUtc = DateTimeOffset.UtcNow
            };

            report.Success = false;
            report.VerificationPassed = false;
            report.FailureMessage = ex.Message;
            report.VerificationSummary = "Export ist mit Fehler abgebrochen.";
        }
        finally
        {
            if (report is not null)
            {
                report.CompletedAtUtc = DateTimeOffset.UtcNow;
                await PersistVmTransferReportAsync(report);
            }
        }
    }

    private async Task CloneSelectedVmAsync()
    {
        if (SelectedVmForConfig is null)
        {
            return;
        }

        var sourceVmName = SelectedVmForConfig.Name;
        var requestedCloneName = string.IsNullOrWhiteSpace(CloneRequestedName)
            ? BuildDefaultCloneName(sourceVmName)
            : CloneRequestedName.Trim();
        var destinationPath = (CloneDestinationPath ?? string.Empty).Trim();

        CloneRequestedName = requestedCloneName;

        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            destinationPath = PickFolderPath("Zielordner für den VM-Clone auswählen")?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(destinationPath))
            {
                CloneDestinationPath = destinationPath;
                AddNotification("Clone-Zielordner für künftige Klonvorgänge gesetzt.", "Info");
            }
        }

        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            AddNotification("VM-Clone abgebrochen (kein Zielordner ausgewählt).", "Info");
            return;
        }

        var stagingFolderName = BuildCloneStagingFolderName(sourceVmName);
        var stagingExportPath = Path.Combine(Path.GetTempPath(), "HyperTool", "vm-clone-staging", stagingFolderName);
        ImportVmResult? cloneImportResult = null;
        var stagingCleanupSucceeded = true;

        var report = new VmTransferOperationReport
        {
            OperationId = _vmTransferOperationReportService.CreateOperationId("clone"),
            OperationType = "clone",
            VmName = sourceVmName,
            RequestedVmName = requestedCloneName,
            Mode = "copy",
            SourcePath = sourceVmName,
            DestinationPath = destinationPath,
            StartedAtUtc = DateTimeOffset.UtcNow
        };

        try
        {
            AddNotification($"VM-Clone gestartet · Quelle: '{sourceVmName}' · Zielname: '{requestedCloneName}'", "Info");
            Directory.CreateDirectory(stagingExportPath);

            await ExecuteBusyActionAsync("VM wird geklont...", async token =>
            {
                BusyProgressPercent = -1;
                BusyText = $"VM '{sourceVmName}' wird für Clone exportiert...";
                await _hyperVService.ExportVmAsync(sourceVmName, stagingExportPath, progress: null, token);

                BusyText = $"Clone '{requestedCloneName}' wird importiert...";
                cloneImportResult = await _hyperVService.ImportVmAsync(
                    stagingExportPath,
                    destinationPath,
                    requestedCloneName,
                    requestedCloneName,
                    "copy",
                    progress: null,
                    token);
            });

            await LoadVmsFromHyperVAsync();
            await RefreshVmStatusAsync();

            if (cloneImportResult is not null)
            {
                report.VmName = cloneImportResult.VmName;
                report.RenamedDueToConflict = cloneImportResult.RenamedDueToConflict;
                report.SwitchFallbackMode = cloneImportResult.SwitchFallbackMode;
                report.SwitchFallbackAdjustedAdapters = cloneImportResult.SwitchFallbackAdjustedAdapters;

                var cloneVisibleInVmList = AvailableVms.Any(vm =>
                    string.Equals(vm.Name, cloneImportResult.VmName, StringComparison.OrdinalIgnoreCase));
                var cloneDestinationExists = string.IsNullOrWhiteSpace(cloneImportResult.DestinationFolderPath)
                    ? Directory.Exists(destinationPath)
                    : Directory.Exists(cloneImportResult.DestinationFolderPath);
                var nameConflictResolved = !cloneImportResult.RenamedDueToConflict
                                           || !string.Equals(cloneImportResult.OriginalName, cloneImportResult.VmName, StringComparison.OrdinalIgnoreCase);
                var switchFallbackResolved = !string.Equals(cloneImportResult.SwitchFallbackMode, "unresolved", StringComparison.OrdinalIgnoreCase);

                report.Success = true;
                report.VerificationPassed = cloneVisibleInVmList && cloneDestinationExists;
                report.VerificationSummary = report.VerificationPassed
                    ? "Clone erfolgreich importiert und in der VM-Liste bestätigt."
                    : "Clone importiert, aber Verifikation unvollständig (VM-Liste/Zielpfad prüfen).";
                report.MatrixImportCompleted = true;
                report.MatrixVmVisibleInHostList = cloneVisibleInVmList;
                report.MatrixDestinationValidated = cloneDestinationExists;
                report.MatrixNameConflictResolved = nameConflictResolved;
                report.MatrixSwitchFallbackResolved = switchFallbackResolved;

                foreach (var warning in VmTransferReportFormatter.BuildCloneFailureWarnings(
                             cloneVisibleInVmList,
                             cloneDestinationExists,
                             nameConflictResolved,
                             stagingCleanupSucceeded))
                {
                    report.Warnings.Add(warning);
                }

                if (!cloneVisibleInVmList)
                {
                    AddNotification("Clone wurde erstellt, ist aber noch nicht in der VM-Liste sichtbar. Bitte Refresh prüfen.", "Warning");
                }

                if (!cloneDestinationExists)
                {
                    AddNotification("Clone abgeschlossen, aber der Zielpfad konnte nicht verifiziert werden.", "Warning");
                }

                if (!nameConflictResolved)
                {
                    AddNotification("Clone abgeschlossen, aber ein Namenskonflikt wurde nicht eindeutig aufgelöst. Bitte VM-Name prüfen.", "Warning");
                }

                AddNotification($"VM-Clone abgeschlossen: '{sourceVmName}' -> '{cloneImportResult.VmName}'.", "Success");
            }
            else
            {
                report.Success = false;
                report.VerificationPassed = false;
                report.FailureMessage = "Clone-Import lieferte kein Ergebnisobjekt zurück.";
                report.VerificationSummary = "Clone wurde ohne verwertbares Importergebnis beendet.";
                report.MatrixImportCompleted = false;
                AddNotification("VM-Clone beendet ohne Importergebnis. Bitte Logs prüfen.", "Warning");
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "VM clone failed. SourceVmName={SourceVmName}; RequestedCloneName={RequestedCloneName}", sourceVmName, requestedCloneName);
            AddNotification($"VM-Clone fehlgeschlagen: {ex.Message}", "Error");

            report.Success = false;
            report.VerificationPassed = false;
            report.FailureMessage = ex.Message;
            report.VerificationSummary = "Clone ist mit Fehler abgebrochen.";
            report.MatrixImportCompleted = false;
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingExportPath))
                {
                    Directory.Delete(stagingExportPath, recursive: true);
                }
            }
            catch (Exception cleanupEx)
            {
                stagingCleanupSucceeded = false;
                report.Warnings.Add("Clone-Staging konnte nach Abschluss nicht vollständig bereinigt werden.");
                report.Warnings.Add("Cleanup-Details: " + cleanupEx.Message);
                AddNotification("Clone abgeschlossen, aber der temporäre Staging-Ordner konnte nicht vollständig bereinigt werden.", "Warning");
            }

            report.MatrixStagingCleanupSucceeded = stagingCleanupSucceeded;

            report.CompletedAtUtc = DateTimeOffset.UtcNow;
            await PersistVmTransferReportAsync(report);
        }
    }

    private async Task ImportVmAsync()
    {
        var importPath = PickFolderPath("Schritt 1/2: Ordner der zu importierenden Hyper-V VM auswählen");
        if (string.IsNullOrWhiteSpace(importPath))
        {
            AddNotification("VM-Import abgebrochen.", "Info");
            return;
        }

        try
        {
            var hasVmConfig = Directory.EnumerateFiles(importPath, "*.vmcx", SearchOption.AllDirectories).Any()
                              || Directory.EnumerateFiles(importPath, "*.xml", SearchOption.AllDirectories).Any();

            if (!hasVmConfig)
            {
                AddNotification("Im gewählten Quellordner wurde keine Hyper-V Konfigurationsdatei (.vmcx/.xml) gefunden.", "Error");
                return;
            }
        }
        catch (Exception ex)
        {
            AddNotification($"Quellordner konnte nicht geprüft werden: {ex.Message}", "Error");
            return;
        }

        var importMode = (SelectedVmImportModeOption?.Key ?? "copy").Trim().ToLowerInvariant();
        var isCopyMode = string.Equals(importMode, "copy", StringComparison.OrdinalIgnoreCase);
        var destinationPath = (DefaultVmImportDestinationPath ?? string.Empty).Trim();

        if (isCopyMode && string.IsNullOrWhiteSpace(destinationPath))
        {
            destinationPath = PickFolderPath("Schritt 2/2: Zielordner für den VM-Import (Kopieren) auswählen")?.Trim() ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(destinationPath))
            {
                DefaultVmImportDestinationPath = destinationPath;
                AddNotification("Import-Zielordner für künftige VM-Imports gesetzt.", "Info");
            }
        }

        if (isCopyMode && string.IsNullOrWhiteSpace(destinationPath))
        {
            AddNotification("VM-Import abgebrochen (kein Zielordner ausgewählt).", "Info");
            return;
        }

        var progress = new Progress<int>(percent =>
        {
            var clampedPercent = Math.Clamp(percent, 0, 100);

            BusyProgressPercent = -1;
            BusyText = clampedPercent >= 100
                ? "VM-Import wird abgeschlossen..."
                : "VM wird importiert... (Fortschritt wird von Hyper-V ermittelt)";
        });

        var requestedVmName = string.IsNullOrWhiteSpace(ImportVmRequestedName) ? null : ImportVmRequestedName.Trim();
        var requestedFolderName = requestedVmName;
        ImportVmResult? importResult = null;

        var report = new VmTransferOperationReport
        {
            OperationId = _vmTransferOperationReportService.CreateOperationId("import"),
            OperationType = "import",
            VmName = requestedVmName ?? string.Empty,
            RequestedVmName = requestedVmName ?? string.Empty,
            Mode = importMode,
            SourcePath = importPath,
            DestinationPath = destinationPath,
            StartedAtUtc = DateTimeOffset.UtcNow
        };

        AddNotification($"VM-Import gestartet · Modus: {SelectedVmImportModeOption?.Label ?? importMode}", "Info");

        try
        {
            await ExecuteBusyActionAsync("VM wird importiert...", async token =>
            {
                BusyProgressPercent = -1;
                BusyText = "VM wird importiert... (Fortschritt wird von Hyper-V ermittelt)";

                importResult = await _hyperVService.ImportVmAsync(
                    importPath,
                    destinationPath,
                    requestedVmName,
                    requestedFolderName,
                    importMode,
                    progress,
                    token);

                var modeLabel = SelectedVmImportModeOption?.Label ?? importResult.ImportMode;
                var destinationInfo = string.IsNullOrWhiteSpace(importResult.DestinationFolderPath)
                    ? (isCopyMode ? destinationPath : "aktueller Speicherort (keine Kopie)")
                    : importResult.DestinationFolderPath;

                AddNotification($"VM '{importResult.VmName}' importiert ({modeLabel}) · Ziel: {destinationInfo}", "Success");

                if (importResult.RenamedDueToConflict
                    && !string.Equals(importResult.OriginalName, importResult.VmName, StringComparison.OrdinalIgnoreCase))
                {
                    AddNotification($"Namenskonflikt erkannt: '{importResult.OriginalName}' wurde automatisch zu '{importResult.VmName}' umbenannt.", "Warning");
                }

                if (importResult.SwitchFallbackAdjustedAdapters > 0)
                {
                    if (string.Equals(importResult.SwitchFallbackMode, "default", StringComparison.OrdinalIgnoreCase))
                    {
                        AddNotification(
                            $"Import-Netzwerk angepasst: {importResult.SwitchFallbackAdjustedAdapters} Adapter auf 'Default Switch' umgestellt.",
                            "Info");
                    }
                    else if (string.Equals(importResult.SwitchFallbackMode, "disconnected", StringComparison.OrdinalIgnoreCase))
                    {
                        AddNotification(
                            $"Import-Netzwerk angepasst: {importResult.SwitchFallbackAdjustedAdapters} Adapter ohne verfügbaren Switch getrennt belassen.",
                            "Warning");
                    }
                    else if (string.Equals(importResult.SwitchFallbackMode, "unresolved", StringComparison.OrdinalIgnoreCase))
                    {
                        AddNotification(
                            $"Import-Netzwerk nur teilweise angepasst ({importResult.SwitchFallbackAdjustedAdapters} Adapter). Bitte VM-Netzwerk manuell prüfen.",
                            "Warning");
                    }
                }
            });

            await LoadVmsFromHyperVAsync();
            await RefreshVmStatusAsync();

            if (importResult is not null)
            {
                report.VmName = importResult.VmName;
                report.RenamedDueToConflict = importResult.RenamedDueToConflict;
                report.SwitchFallbackMode = importResult.SwitchFallbackMode;
                report.SwitchFallbackAdjustedAdapters = importResult.SwitchFallbackAdjustedAdapters;
                report.DestinationPath = string.IsNullOrWhiteSpace(importResult.DestinationFolderPath)
                    ? destinationPath
                    : importResult.DestinationFolderPath;

                var importedVmVisible = AvailableVms.Any(vm =>
                    string.Equals(vm.Name, importResult.VmName, StringComparison.OrdinalIgnoreCase));
                var destinationValidated = !isCopyMode
                    || Directory.Exists(report.DestinationPath);
                var nameConflictResolved = !importResult.RenamedDueToConflict
                                           || !string.Equals(importResult.OriginalName, importResult.VmName, StringComparison.OrdinalIgnoreCase);
                var switchFallbackResolved = !string.Equals(importResult.SwitchFallbackMode, "unresolved", StringComparison.OrdinalIgnoreCase);

                report.Success = true;
                report.VerificationPassed = importedVmVisible && destinationValidated;
                report.VerificationSummary = report.VerificationPassed
                    ? "Import erfolgreich und in Hostliste bestätigt."
                    : "Import erfolgreich, aber Verifikation unvollständig (VM-Liste/Zielpfad prüfen).";
                report.MatrixImportCompleted = true;
                report.MatrixVmVisibleInHostList = importedVmVisible;
                report.MatrixDestinationValidated = isCopyMode ? destinationValidated : null;
                report.MatrixNameConflictResolved = nameConflictResolved;
                report.MatrixSwitchFallbackResolved = switchFallbackResolved;

                if (!importedVmVisible)
                {
                    report.Warnings.Add("Importierte VM ist nach dem Import noch nicht in der Host-VM-Liste sichtbar.");
                    AddNotification("Import abgeschlossen, aber die VM ist noch nicht in der Host-Liste sichtbar. Bitte Refresh prüfen.", "Warning");
                }

                if (!destinationValidated)
                {
                    report.Warnings.Add("Import-Zielpfad konnte nach Abschluss nicht verifiziert werden.");
                }
            }
            else
            {
                report.Success = false;
                report.VerificationPassed = false;
                report.FailureMessage = "Import lieferte kein Ergebnisobjekt zurück.";
                report.VerificationSummary = "Import wurde ohne verwertbares Ergebnis beendet.";
                report.MatrixImportCompleted = false;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "VM import failed. ImportPath={ImportPath}; Mode={ImportMode}", importPath, importMode);
            AddNotification($"VM-Import fehlgeschlagen: {ex.Message}", "Error");
            report.Success = false;
            report.VerificationPassed = false;
            report.FailureMessage = ex.Message;
            report.VerificationSummary = "Import ist mit Fehler abgebrochen.";
            report.MatrixImportCompleted = false;
        }
        finally
        {
            report.CompletedAtUtc = DateTimeOffset.UtcNow;
            await PersistVmTransferReportAsync(report);

            if (string.Equals(importMode, "restore", StringComparison.OrdinalIgnoreCase))
            {
                await RefreshRestoreTransferMatrixFromLatestReportAsync();
            }
        }
    }

    private async Task PersistVmTransferReportAsync(VmTransferOperationReport report)
    {
        var reportPath = await _vmTransferOperationReportService.PersistAsync(report, _lifetimeCancellation.Token);
        if (!string.IsNullOrWhiteSpace(reportPath))
        {
            LogHostDebug(
                "vm.transfer.report.persisted OperationType={OperationType}; OperationId={OperationId}; Success={Success}; VerificationPassed={VerificationPassed}; Path={Path}",
                report.OperationType,
                report.OperationId,
                report.Success,
                report.VerificationPassed,
                reportPath);
        }
    }

    private async Task RefreshRestoreTransferMatrixFromLatestReportAsync()
    {
        try
        {
            var report = await _vmTransferOperationReportService.TryLoadLatestReportAsync(
                operationType: "import",
                mode: "restore",
                cancellationToken: _lifetimeCancellation.Token);

            RestoreReportMatrixText = VmTransferReportFormatter.BuildRestorePartialFailureMatrix(report);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            RestoreReportMatrixText = "Restore-Teilfehler-Matrix: Report konnte nicht geladen werden.";
            Log.Debug(ex, "Loading restore transfer matrix failed.");
        }
    }

    private static string BuildDefaultCloneName(string? sourceVmName)
    {
        var baseName = string.IsNullOrWhiteSpace(sourceVmName)
            ? "vm"
            : sourceVmName.Trim();

        return baseName + "-clone";
    }

    private static string BuildCloneStagingFolderName(string sourceVmName)
    {
        var sanitizedSource = (sourceVmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(sanitizedSource))
        {
            sanitizedSource = "vm";
        }

        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            sanitizedSource = sanitizedSource.Replace(invalid, '_');
        }

        if (sanitizedSource.Length > 40)
        {
            sanitizedSource = sanitizedSource[..40];
        }

        return $"{sanitizedSource}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
    }

    private async Task RefreshSwitchesAsync(bool showSuccessNotification = true, bool useBusyIndicator = true, bool persistStartupCache = true)
    {
        LogHostDebug("host.switches.refresh.begin BusyIndicator={BusyIndicator}; PersistStartupCache={PersistStartupCache}", useBusyIndicator, persistStartupCache);
        AreSwitchesLoaded = false;

        async Task refreshAction(CancellationToken token)
        {
            var switches = await _hyperVService.GetVmSwitchesAsync(token);
            LogHostDebug("host.switches.refresh.result SwitchCount={SwitchCount}", switches.Count);

            AvailableSwitches.Clear();
            foreach (var vmSwitch in switches.OrderBy(item => item.Name))
            {
                AvailableSwitches.Add(vmSwitch);
            }

            AreSwitchesLoaded = true;
            SyncSelectedSwitchWithCurrentVm(showNotificationOnMissingSwitch: true);
            NotifyTrayStateChanged();

            if (showSuccessNotification)
            {
                AddNotification($"{AvailableSwitches.Count} Switch(es) geladen.", "Info");
            }

            if (persistStartupCache)
            {
                UpdateStartupReadCache(switches: switches);
                LogHostDebug("host.switches.refresh.cache.updated");
            }
        }

        if (useBusyIndicator)
        {
            await ExecuteBusyActionAsync("Switches werden geladen...", refreshAction);
        }
        else
        {
            await refreshAction(_lifetimeCancellation.Token);
        }
    }

    private async Task RefreshRuntimeDataAsync()
    {
        await LoadVmsFromHyperVWithRetryAsync();
        await RefreshSwitchesAsync();
        await RefreshHostNetworkProfileAsync();
        await RefreshVmStatusAsync();
    }

    private async Task RefreshHostNetworkProfileAsync()
    {
        LogHostDebug("host.netprofile.refresh.begin");
        try
        {
            var profileCategory = await _hyperVService.GetHostNetworkProfileCategoryAsync(_lifetimeCancellation.Token);
            ApplyHostNetworkProfileCategory(profileCategory);
            _hostNetworkProfileLoadedOnce = true;
            LogHostDebug("host.netprofile.refresh.ok Category={Category}", HostNetworkProfileCategory);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Host-Netzprofil konnte nicht ermittelt werden.");
            ApplyHostNetworkProfileCategory("Unknown");
            LogHostDebug("host.netprofile.refresh.failed Message={Message}", ex.Message);
        }
    }

    private void ApplyHostNetworkProfileCategory(string? category)
    {
        HostNetworkProfileCategory = NormalizeHostNetworkProfileCategory(category);

        HostNetworkProfileDisplayText = HostNetworkProfileCategory switch
        {
            "Public" => "Host-Netzprofil: Öffentlich (Default Switch oft problematisch)",
            "DomainAuthenticated" => "Host-Netzprofil: Domäne",
            "Private" => "Host-Netzprofil: Privat",
            _ => "Host-Netzprofil: Unbekannt"
        };
    }

    private static string NormalizeHostNetworkProfileCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return "Unknown";
        }

        return category.Trim() switch
        {
            "Public" => "Public",
            "Private" => "Private",
            "DomainAuthenticated" => "DomainAuthenticated",
            _ => "Unknown"
        };
    }

    private async Task RefreshUsbDevicesAsync()
    {
        if (!HostUsbSharingEnabled)
        {
            UsbDevices.Clear();
            SelectedUsbDevice = null;
            UsbStatusText = "USB Share ist global im Host deaktiviert.";
            AddNotification(UsbStatusText, "Info");
            return;
        }

        if (!UsbRuntimeAvailable)
        {
            UsbStatusText = string.IsNullOrWhiteSpace(UsbRuntimeHintText)
                ? "USB ist deaktiviert. usbipd-win ist nicht installiert."
                : UsbRuntimeHintText;
            AddNotification(UsbStatusText, "Warning");
            return;
        }

        await LoadUsbDevicesAsync(showNotification: true);
    }

    private async Task LoadUsbDevicesAsync(
        bool showNotification,
        bool applyAutoShare = true,
        bool useBusyIndicator = true,
        bool runVmOffAutoDetachSweep = false,
        bool runInventoryCleanup = false)
    {
        using var telemetryScope = OrchestrationTelemetry.Begin(
            operation: "host.usb.refresh",
            source: "MainViewModel.LoadUsbDevicesAsync",
            fingerprint: $"notify:{showNotification}|autoshare:{applyAutoShare}|busy:{useBusyIndicator}|vmsweep:{runVmOffAutoDetachSweep}|cleanup:{runInventoryCleanup}");

        var refreshFailed = false;
        string? refreshFailureReason = null;

        LogHostDebug(
            "host.usb.load.begin ShowNotification={ShowNotification}; AutoShare={AutoShare}; BusyIndicator={BusyIndicator}; VmOffSweep={VmOffSweep}; InventoryCleanup={InventoryCleanup}",
            showNotification,
            applyAutoShare,
            useBusyIndicator,
            runVmOffAutoDetachSweep,
            runInventoryCleanup);

        if (!HostUsbSharingEnabled)
        {
            UsbDevices.Clear();
            SelectedUsbDevice = null;
            UsbStatusText = "USB Share ist global im Host deaktiviert.";
            UsbRuntimeHintText = string.Empty;

            if (showNotification)
            {
                AddNotification(UsbStatusText, "Info");
            }

            NotifyTrayStateChanged();
            LogHostDebug("host.usb.load.skip.disabled");
            telemetryScope.MarkSuccess("skipped-disabled");
            return;
        }

        var hadPreviousSelection = SelectedUsbDevice is not null;
        var previouslySelectedSelectionKey = hadPreviousSelection
            ? BuildUsbRuntimeSelectionKey(SelectedUsbDevice!)
            : string.Empty;
        var previousUsbSnapshot = UsbDevices.ToList();
        UsbStatusText = "USB-Geräte werden geladen...";

        async Task loadAction(CancellationToken token)
        {
            IReadOnlyList<UsbIpDeviceInfo> devices;
            var keepPreviousUsbSnapshot = false;
            try
            {
                devices = await _usbIpService.GetDevicesAsync(token);
                LogHostDebug("host.usb.load.inventory.raw RawCount={RawCount}", devices.Count);

                var transientInventoryGap = devices.Count == 0
                    && previousUsbSnapshot.Count > 0
                    && previousUsbSnapshot.Any(device => device.IsAttached || device.IsShared);

                if (transientInventoryGap)
                {
                    Log.Warning(
                        "Host USB inventory was temporarily empty while previously attached/shared devices existed. Running a short immediate recheck before accepting empty snapshot. PreviousCount={PreviousCount}",
                        previousUsbSnapshot.Count);

                    await Task.Delay(350, token);
                    var recheckedDevices = await _usbIpService.GetDevicesAsync(token);
                    if (recheckedDevices.Count == 0)
                    {
                        Log.Information(
                            "Host USB inventory remains empty after recheck. Accepting empty snapshot to avoid delayed remove visibility. PreviousCount={PreviousCount}",
                            previousUsbSnapshot.Count);
                    }
                    else
                    {
                        keepPreviousUsbSnapshot = true;
                        devices = recheckedDevices;
                    }
                }

                if (runInventoryCleanup)
                {
                    var staleDetachedCount = await TryDetachStaleDisconnectedAttachmentsAsync(devices, token);
                    if (staleDetachedCount > 0)
                    {
                        devices = await _usbIpService.GetDevicesAsync(token);
                    }
                }

                var canApplyAutoShareNow = applyAutoShare;

                var autoShareCandidates = canApplyAutoShareNow
                    ? devices
                        .Where(device =>
                            !string.IsNullOrWhiteSpace(device.BusId)
                            && !device.IsShared
                            && !device.IsAttached
                            && IsUsbAutoShareEnabledForDevice(device))
                        .ToList()
                    : [];

                if (autoShareCandidates.Count > 0)
                {
                    var autoShareApplied = 0;
                    var autoShareFailed = 0;

                    foreach (var candidate in autoShareCandidates)
                    {
                        try
                        {
                            await _usbIpService.BindAsync(candidate.BusId, force: false, token);
                            autoShareApplied++;
                        }
                        catch (Exception ex)
                        {
                            autoShareFailed++;
                            Log.Warning(ex, "Auto-Share für USB-Gerät {BusId} fehlgeschlagen.", candidate.BusId);
                        }
                    }

                    devices = await _usbIpService.GetDevicesAsync(token);

                    if (autoShareApplied > 0)
                    {
                        AddNotification($"Auto-Share: {autoShareApplied} USB-Gerät(e) automatisch freigegeben.", "Info");
                    }

                    if (autoShareFailed > 0)
                    {
                        AddNotification($"Auto-Share: {autoShareFailed} USB-Gerät(e) konnten nicht freigegeben werden.", "Warning");
                    }

                    LogHostDebug("host.usb.load.autoshare Applied={Applied}; Failed={Failed}", autoShareApplied, autoShareFailed);
                }

                // Keep routine refreshes non-destructive. VM-off stale detach sweep must only run
                // in explicit maintenance contexts, never during normal host/tray refresh cycles.
                if (runVmOffAutoDetachSweep && UsbAutoDetachOnClientDisconnect)
                {
                    var detachedNoVmCount = await TryDetachLoopbackAttachedDevicesWhenNoVmRunningAsync(devices, token);
                    if (detachedNoVmCount > 0)
                    {
                        devices = await _usbIpService.GetDevicesAsync(token);
                    }
                }
                else
                {
                    _usbAttachedWithoutAckSinceUtc.Clear();
                    _usbAttachedWithoutAckAttempts.Clear();
                    _usbVmNotRunningSinceUtc.Clear();
                    _usbVmOffDetachManualRequiredBusIds.Clear();
                }

                if (runInventoryCleanup && !keepPreviousUsbSnapshot)
                {
                    await TryUnshareRemovedHostDevicesAsync(previousUsbSnapshot, devices, token);
                }

                _lastFullUsbInventorySnapshot = devices
                    .Where(device => device is not null)
                    .Select(CloneUsbDeviceForSnapshot)
                    .ToList();
            }
            catch (Exception ex)
            {
                var preservePreviousSnapshot = previousUsbSnapshot.Count > 0
                    && !IsUsbRuntimeMissing(ex.Message)
                    && IsTransientUsbInventoryFailure(ex.Message);

                if (preservePreviousSnapshot)
                {
                    UsbStatusText = $"USB-Refresh temporär fehlgeschlagen (letzter Stand beibehalten): {ex.Message}";
                    NotifyTrayStateChanged();

                    if (showNotification)
                    {
                        AddNotification(UsbStatusText, "Warning");
                    }

                    LogHostDebug("host.usb.load.failed.transient_keep_previous Message={Message}; PreviousCount={PreviousCount}", ex.Message, previousUsbSnapshot.Count);
                }
                else
                {
                    UsbDevices.Clear();
                    _lastFullUsbInventorySnapshot = [];
                    SelectedUsbDevice = null;
                    UsbStatusText = BuildUsbUnavailableStatus(ex.Message);

                    if (IsUsbRuntimeMissing(ex.Message))
                    {
                        UsbRuntimeAvailable = false;
                        UsbRuntimeHintText = "USB-Funktion deaktiviert: usbipd-win ist nicht installiert. Quelle: https://github.com/dorssel/usbipd-win";
                    }

                    NotifyTrayStateChanged();

                    if (showNotification)
                    {
                        AddNotification(UsbStatusText, "Warning");
                    }

                    LogHostDebug("host.usb.load.failed Message={Message}", ex.Message);
                }

                refreshFailed = true;
                refreshFailureReason = ex.Message;

                return;
            }

            var previousDisplayOrderByKey = new Dictionary<string, Queue<int>>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < previousUsbSnapshot.Count; index++)
            {
                var previousKey = BuildUsbRuntimeSelectionKey(previousUsbSnapshot[index]);
                if (string.IsNullOrWhiteSpace(previousKey))
                {
                    continue;
                }

                if (!previousDisplayOrderByKey.TryGetValue(previousKey, out var positions))
                {
                    positions = new Queue<int>();
                    previousDisplayOrderByKey[previousKey] = positions;
                }

                positions.Enqueue(index);
            }

            var nextNewDisplayOrder = previousUsbSnapshot.Count;
            var preparedDevices = devices
                .Where(IsUsbDeviceVisibleInHostList)
                .Select(device =>
                {
                    var key = BuildUsbRuntimeSelectionKey(device);
                    if (!string.IsNullOrWhiteSpace(key)
                        && previousDisplayOrderByKey.TryGetValue(key, out var positions)
                        && positions.Count > 0)
                    {
                        return new { device, displayOrder = positions.Dequeue() };
                    }

                    var order = nextNewDisplayOrder;
                    nextNewDisplayOrder++;
                    return new { device, displayOrder = order };
                })
                .OrderBy(entry => entry.displayOrder)
                .ThenBy(entry => entry.device.BusId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.device.Description, StringComparer.OrdinalIgnoreCase)
                .Select(entry => entry.device)
                .ToList();

            var previousBySelectionKey = previousUsbSnapshot
                .Where(device => device is not null)
                .GroupBy(BuildUsbRuntimeSelectionKey, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            TryMigrateLegacyUsbIdentityKeys(preparedDevices);
            foreach (var device in preparedDevices)
            {
                device.DeviceIdentityKey = BuildUsbDeviceIdentityKey(device);
                ApplyUsbDeviceMetadata(device);

                var hasFreshVmId = false;
                if (device.IsAttached
                    && UsbGuestConnectionRegistry.TryGetFreshGuestVmId(device, GuestAckChannelHealthyWindow, out var sourceVmId))
                {
                    hasFreshVmId = true;
                    var vmNameById = ResolveVmNameByVmId(sourceVmId);
                    device.AttachedGuestComputerName = !string.IsNullOrWhiteSpace(vmNameById)
                        ? vmNameById
                        : sourceVmId;
                    continue;
                }

                if (device.IsAttached
                    && !hasFreshVmId
                    && !string.IsNullOrWhiteSpace(device.BusId)
                    && UsbGuestConnectionRegistry.TryGetFreshGuestComputerName(device, GuestAckChannelHealthyWindow, out var guestComputerName))
                {
                    device.AttachedGuestComputerName = guestComputerName;
                    continue;
                }

                if (device.IsAttached
                    && string.IsNullOrWhiteSpace((device.AttachedGuestComputerName ?? string.Empty).Trim()))
                {
                    var selectionKey = BuildUsbRuntimeSelectionKey(device);
                    if (!string.IsNullOrWhiteSpace(selectionKey)
                        && previousBySelectionKey.TryGetValue(selectionKey, out var previousDevice)
                        && previousDevice.IsAttached
                        && !string.IsNullOrWhiteSpace((previousDevice.AttachedGuestComputerName ?? string.Empty).Trim()))
                    {
                        device.AttachedGuestComputerName = (previousDevice.AttachedGuestComputerName ?? string.Empty).Trim();
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(device.BusId)
                        && UsbGuestConnectionRegistry.TryGetGuestComputerName(device.BusId, out var knownGuestName)
                        && !string.IsNullOrWhiteSpace(knownGuestName))
                    {
                        device.AttachedGuestComputerName = knownGuestName.Trim();
                    }
                }
            }

            if (!UsbDeviceListsMatch(UsbDevices, preparedDevices))
            {
                if (UsbDeviceIdentityOrderMatch(UsbDevices, preparedDevices))
                {
                    for (var i = 0; i < preparedDevices.Count; i++)
                    {
                        UsbDevices[i] = preparedDevices[i];
                    }
                }
                else if (UsbDeviceIdentitySetMatch(UsbDevices, preparedDevices))
                {
                    var preparedBySelectionKey = preparedDevices
                        .GroupBy(BuildUsbRuntimeSelectionKey, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(
                            group => group.Key,
                            group => new Queue<UsbIpDeviceInfo>(group),
                            StringComparer.OrdinalIgnoreCase);

                    for (var i = 0; i < UsbDevices.Count; i++)
                    {
                        var selectionKey = BuildUsbRuntimeSelectionKey(UsbDevices[i]);
                        if (!string.IsNullOrWhiteSpace(selectionKey)
                            && preparedBySelectionKey.TryGetValue(selectionKey, out var preparedQueue)
                            && preparedQueue.Count > 0)
                        {
                            UsbDevices[i] = preparedQueue.Dequeue();
                        }
                    }
                }
                else
                {
                    UsbDevices.Clear();
                    foreach (var device in preparedDevices)
                    {
                        UsbDevices.Add(device);
                    }
                }
            }

            var restoredSelection = UsbDevices.FirstOrDefault(device =>
                !string.IsNullOrWhiteSpace(previouslySelectedSelectionKey)
                && string.Equals(BuildUsbRuntimeSelectionKey(device), previouslySelectedSelectionKey, StringComparison.OrdinalIgnoreCase));

            SelectedUsbDevice = hadPreviousSelection ? restoredSelection : null;

            UsbStatusText = UsbDevices.Count == 0
                ? "Keine USB-Geräte gefunden."
                : $"{UsbDevices.Count} USB-Gerät(e) geladen.";
            LogHostDebug("host.usb.load.applied VisibleCount={VisibleCount}", UsbDevices.Count);

            UsbRuntimeAvailable = true;
            UsbRuntimeHintText = string.Empty;

            NotifyTrayStateChanged();

            if (showNotification)
            {
                AddNotification(UsbStatusText, UsbDevices.Count == 0 ? "Warning" : "Info");
            }
        }

        if (useBusyIndicator)
        {
            await ExecuteBusyActionAsync("USB-Geräte werden geladen...", loadAction, showNotificationOnErrorOnly: true);
        }
        else
        {
            await loadAction(_lifetimeCancellation.Token);
        }

        if (refreshFailed)
        {
            telemetryScope.MarkFailure(string.IsNullOrWhiteSpace(refreshFailureReason)
                ? "usb-refresh-failed"
                : $"usb-refresh-failed:{refreshFailureReason}");
            return;
        }

        telemetryScope.MarkSuccess($"visible-count:{UsbDevices.Count}");
    }

    private async Task<int> TryUnshareRemovedHostDevicesAsync(
        IReadOnlyList<UsbIpDeviceInfo> previousDevices,
        IReadOnlyList<UsbIpDeviceInfo> currentDevices,
        CancellationToken token)
    {
        if (previousDevices.Count == 0)
        {
            return 0;
        }

        var currentIdentityKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var current in currentDevices)
        {
            var key = BuildUsbDeviceIdentityKey(current);
            if (!string.IsNullOrWhiteSpace(key))
            {
                currentIdentityKeys.Add(key);
            }

            foreach (var aliasKey in BuildUsbIdentityAliasKeys(current))
            {
                if (!string.IsNullOrWhiteSpace(aliasKey))
                {
                    currentIdentityKeys.Add(aliasKey);
                }
            }
        }

        var removedSharedCandidates = previousDevices
            // Only auto-unshare previously shared-but-not-attached entries.
            // Attached entries can disappear transiently while guest attach state is settling.
            .Where(device => device is not null && device.IsShared && !device.IsAttached)
            .Where(device =>
            {
                var identityKeys = BuildUsbIdentityAliasKeys(device)
                    .Where(aliasKey => !string.IsNullOrWhiteSpace(aliasKey))
                    .ToList();

                var primaryKey = BuildUsbDeviceIdentityKey(device);
                if (!string.IsNullOrWhiteSpace(primaryKey))
                {
                    identityKeys.Add(primaryKey);
                }

                if (identityKeys.Count == 0)
                {
                    return false;
                }

                return !identityKeys.Any(currentIdentityKeys.Contains);
            })
            .ToList();

        if (removedSharedCandidates.Count == 0)
        {
            _usbRemovedSharedDeviceStateByKey.Clear();
            return 0;
        }

        var now = DateTimeOffset.UtcNow;
        var activeCandidateKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var removedSharedDevices = new List<UsbIpDeviceInfo>();

        foreach (var candidate in removedSharedCandidates)
        {
            var candidateKey = BuildUsbRemovedSharedCandidateKey(candidate);
            if (string.IsNullOrWhiteSpace(candidateKey))
            {
                continue;
            }

            activeCandidateKeys.Add(candidateKey);

            if (!_usbRemovedSharedDeviceStateByKey.TryGetValue(candidateKey, out var state))
            {
                state = (now, now, 0);
            }

            state = (state.FirstSeenUtc, now, state.Count + 1);
            _usbRemovedSharedDeviceStateByKey[candidateKey] = state;

            if (state.Count < RemovedSharedUsbUnshareThreshold)
            {
                continue;
            }

            if ((now - state.FirstSeenUtc) < RemovedSharedUsbUnshareMinAge)
            {
                continue;
            }

            removedSharedDevices.Add(candidate);
        }

        foreach (var staleKey in _usbRemovedSharedDeviceStateByKey.Keys.Except(activeCandidateKeys).ToList())
        {
            _usbRemovedSharedDeviceStateByKey.Remove(staleKey);
        }

        if (removedSharedDevices.Count == 0)
        {
            return 0;
        }

        var releasedCount = 0;
        foreach (var removed in removedSharedDevices)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(removed.PersistedGuid))
                {
                    await _usbIpService.UnbindByPersistedGuidAsync(removed.PersistedGuid.Trim(), token);
                    releasedCount++;
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(removed.BusId))
                {
                    await _usbIpService.UnbindAsync(removed.BusId.Trim(), token);
                    releasedCount++;
                }
            }
            catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
            {
                return releasedCount;
            }
            catch (Exception ex)
            {
                if (IsBenignUsbUnshareCleanupFailure(ex))
                {
                    continue;
                }

                Log.Debug(ex,
                    "USB share cleanup for removed device failed. BusId={BusId}; Guid={Guid}",
                    removed.BusId,
                    removed.PersistedGuid);
            }
        }

        if (releasedCount > 0)
        {
            Log.Information("Released share for removed USB devices. Count={Count}", releasedCount);
        }

        return releasedCount;
    }

    private static string BuildUsbRemovedSharedCandidateKey(UsbIpDeviceInfo device)
    {
        var key = BuildUsbDeviceIdentityKey(device);
        if (!string.IsNullOrWhiteSpace(key))
        {
            return key;
        }

        if (!string.IsNullOrWhiteSpace(device.PersistedGuid))
        {
            return "guid:" + device.PersistedGuid.Trim();
        }

        if (!string.IsNullOrWhiteSpace(device.BusId))
        {
            return "busid:" + device.BusId.Trim();
        }

        return string.Empty;
    }

    private async Task<int> TryDetachStaleDisconnectedAttachmentsAsync(IReadOnlyList<UsbIpDeviceInfo> devices, CancellationToken token)
    {
        if (devices.Count == 0)
        {
            return 0;
        }

        var staleAttachedDevices = devices
            .Where(device => device.IsAttached
                             && !device.IsConnected
                             && !string.IsNullOrWhiteSpace(device.BusId))
            .ToList();

        if (staleAttachedDevices.Count == 0)
        {
            return 0;
        }

        var detachedCount = 0;
        foreach (var device in staleAttachedDevices)
        {
            var busId = device.BusId.Trim();
            try
            {
                await _usbIpService.DetachAsync(busId, token);
                detachedCount++;
            }
            catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
            {
                return detachedCount;
            }
            catch (Exception ex) when (IsUsbDetachNoOpError(ex))
            {
                detachedCount++;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "USB stale-attach cleanup detach failed. BusId={BusId}", busId);
            }
        }

        if (detachedCount > 0)
        {
            Log.Information(
                "Detached stale USB attachments for physically disconnected devices. Count={Count}",
                detachedCount);
        }

        return detachedCount;
    }

    private static int GetUsbStatusSortRank(UsbIpDeviceInfo device)
    {
        if (device is null)
        {
            return 4;
        }

        if (device.IsAttached || device.IsAttachedByOtherGuest)
        {
            return 0;
        }

        if (device.IsShared)
        {
            return 1;
        }

        if (device.IsConnected)
        {
            return 2;
        }

        return 3;
    }

    private static bool IsUsbDeviceVisibleInHostList(UsbIpDeviceInfo device)
    {
        var hasConcreteBusId = !string.IsNullOrWhiteSpace(device.BusId)
            && !string.Equals(device.BusId.Trim(), "-", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(device.BusId.Trim(), "--", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(device.BusId.Trim(), "n/a", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(device.BusId.Trim(), "na", StringComparison.OrdinalIgnoreCase);

        // Hide phantom shared remnants that keep stale instance metadata but no concrete BUSID.
        if (device.IsShared && !hasConcreteBusId && !device.IsAttached)
        {
            return false;
        }

        // Hide stale persisted/shared remnants when a dongle was unplugged and may later appear with a new BUSID.
        if (device.IsShared && !device.IsConnected && !device.IsAttached)
        {
            return false;
        }

        return true;
    }

    private static bool IsBenignUsbUnshareCleanupFailure(Exception ex)
    {
        if (ex is not InvalidOperationException)
        {
            return false;
        }

        var message = ex.Message ?? string.Empty;
        return message.Contains("konnte nicht entfernt werden", StringComparison.OrdinalIgnoreCase)
               && message.Contains("ExitCode=1", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<int> TryDetachLoopbackAttachedDevicesWhenNoVmRunningAsync(IReadOnlyList<UsbIpDeviceInfo> devices, CancellationToken token)
    {
        if (devices.Count == 0)
        {
            _usbVmNotRunningSinceUtc.Clear();
            _usbVmOffDetachManualRequiredBusIds.Clear();
            _usbAttachedWithoutAckSinceUtc.Clear();
            _usbAttachedWithoutAckAttempts.Clear();
            return 0;
        }

        var loopbackAttachedDevices = devices
            .Where(device => device.IsAttached
                             && !string.IsNullOrWhiteSpace(device.BusId)
                             && string.Equals(device.ClientIpAddress?.Trim(), HyperVSocketUsbTunnelDefaults.LoopbackAddress, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (loopbackAttachedDevices.Count == 0)
        {
            _usbVmNotRunningSinceUtc.Clear();
            _usbVmOffDetachManualRequiredBusIds.Clear();
            _usbAttachedWithoutAckSinceUtc.Clear();
            _usbAttachedWithoutAckAttempts.Clear();
            return 0;
        }

        var activeLoopbackBusIds = loopbackAttachedDevices
            .Select(device => device.BusId.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var obsoleteBusId in _usbVmNotRunningSinceUtc.Keys.Where(key => !activeLoopbackBusIds.Contains(key)).ToList())
        {
            _usbVmNotRunningSinceUtc.Remove(obsoleteBusId);
            _usbVmOffDetachManualRequiredBusIds.Remove(obsoleteBusId);
        }

        foreach (var obsoleteBusId in _usbAttachedWithoutAckSinceUtc.Keys.Where(key => !activeLoopbackBusIds.Contains(key)).ToList())
        {
            _usbAttachedWithoutAckSinceUtc.Remove(obsoleteBusId);
            _usbAttachedWithoutAckAttempts.Remove(obsoleteBusId);
            _usbForceDetachFallbackBusIds.Remove(obsoleteBusId);
        }

        if (IsVmOffUsbAutoDetachSuppressed(out var suppressionRemainingSeconds))
        {
            foreach (var busId in activeLoopbackBusIds)
            {
                _usbVmNotRunningSinceUtc.Remove(busId);
                _usbVmOffDetachManualRequiredBusIds.Remove(busId);
                _usbAttachedWithoutAckSinceUtc.Remove(busId);
                _usbAttachedWithoutAckAttempts.Remove(busId);
                _usbForceDetachFallbackBusIds.Remove(busId);
            }

            LogVmOffDetachSuppressionHeartbeat(activeLoopbackBusIds.Count, suppressionRemainingSeconds);

            return 0;
        }

        IReadOnlyList<HyperVVmInfo> runtimeVms;
        try
        {
            runtimeVms = await _hyperVService.GetVmsAsync(token);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Could not refresh VM runtime states before VM-off USB detach evaluation.");
            return 0;
        }

        var runningVmIds = runtimeVms
            .Where(vm => IsRunningState(vm.State) && !string.IsNullOrWhiteSpace(vm.VmId))
            .Select(vm => NormalizeVmId(vm.VmId))
            .Where(vmId => !string.IsNullOrWhiteSpace(vmId))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var runningVmNames = runtimeVms
            .Where(vm => IsRunningState(vm.State) && !string.IsNullOrWhiteSpace(vm.Name))
            .Select(vm => vm.Name.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var now = DateTimeOffset.UtcNow;
        var detachedCount = 0;

        foreach (var device in loopbackAttachedDevices)
        {
            var busId = device.BusId.Trim();

            var hasFreshGuestActivity = UsbGuestConnectionRegistry.TryGetFreshGuestVmId(device, VmOffDetachRecentGuestAckGracePeriod, out _)
                || UsbGuestConnectionRegistry.TryGetFreshGuestComputerName(device, VmOffDetachRecentGuestAckGracePeriod, out _);

            if (hasFreshGuestActivity)
            {
                _usbVmNotRunningSinceUtc.Remove(busId);
                _usbVmOffDetachManualRequiredBusIds.Remove(busId);
                _usbAttachedWithoutAckSinceUtc.Remove(busId);
                _usbAttachedWithoutAckAttempts.Remove(busId);
                _usbForceDetachFallbackBusIds.Remove(busId);
                continue;
            }

            if (!_usbAttachedWithoutAckSinceUtc.TryGetValue(busId, out var withoutAckSinceUtc))
            {
                withoutAckSinceUtc = now;
                _usbAttachedWithoutAckSinceUtc[busId] = withoutAckSinceUtc;
            }

            var withoutAckDuration = now - withoutAckSinceUtc;

            var hasSourceVmId = UsbGuestConnectionRegistry.TryGetGuestVmId(busId, out var sourceVmIdRaw)
                                && !string.IsNullOrWhiteSpace(sourceVmIdRaw);
            var sourceVmId = hasSourceVmId
                ? NormalizeVmId(sourceVmIdRaw)
                : string.Empty;

            if (hasSourceVmId && string.IsNullOrWhiteSpace(sourceVmId))
            {
                hasSourceVmId = false;
            }

            var sourceVmIsRunning = hasSourceVmId && runningVmIds.Contains(sourceVmId);

            if (hasSourceVmId
                && sourceVmIsRunning
                && withoutAckDuration < VmOffDetachVmWideFreshActivityGracePeriod)
            {
                if (withoutAckDuration >= LoopbackManagedUsbAttachGraceFloor)
                {
                    Log.Debug(
                        "USB attach has known VM ownership but guest activity is temporarily stale; auto-detach deferred. BusId={BusId}; SourceVmId={SourceVmId}; AckAgeSeconds={AckAgeSeconds}; GraceSeconds={GraceSeconds}",
                        busId,
                        sourceVmId,
                        (int)withoutAckDuration.TotalSeconds,
                        (int)VmOffDetachVmWideFreshActivityGracePeriod.TotalSeconds);
                }

                _usbVmNotRunningSinceUtc.Remove(busId);
                _usbVmOffDetachManualRequiredBusIds.Remove(busId);
                _usbAttachedWithoutAckSinceUtc.Remove(busId);
                _usbAttachedWithoutAckAttempts.Remove(busId);
                _usbForceDetachFallbackBusIds.Remove(busId);
                continue;
            }

            if (hasSourceVmId
                && sourceVmIsRunning
                && UsbGuestConnectionRegistry.TryGetGuestComputerNameBySourceVmId(
                    sourceVmId,
                    out _,
                    VmOffDetachVmWideFreshActivityGracePeriod))
            {
                if (withoutAckDuration >= LoopbackManagedUsbAttachGraceFloor)
                {
                    Log.Debug(
                        "USB stale guest activity detected but VM-wide USB activity is still fresh; auto-detach skipped. BusId={BusId}; SourceVmId={SourceVmId}; AckAgeSeconds={AckAgeSeconds}",
                        busId,
                        sourceVmId,
                        (int)withoutAckDuration.TotalSeconds);
                }

                _usbVmNotRunningSinceUtc.Remove(busId);
                _usbVmOffDetachManualRequiredBusIds.Remove(busId);
                _usbAttachedWithoutAckSinceUtc.Remove(busId);
                _usbAttachedWithoutAckAttempts.Remove(busId);
                _usbForceDetachFallbackBusIds.Remove(busId);
                continue;
            }

            if (hasSourceVmId)
            {
                if (sourceVmIsRunning)
                {
                    if (withoutAckDuration >= LoopbackManagedUsbAttachGraceFloor)
                    {
                        Log.Debug(
                            "USB attach has known VM ownership and VM is still running; VM-off auto-detach skipped. BusId={BusId}; SourceVmId={SourceVmId}; AckAgeSeconds={AckAgeSeconds}",
                            busId,
                            sourceVmId,
                            (int)withoutAckDuration.TotalSeconds);
                    }

                    _usbVmNotRunningSinceUtc.Remove(busId);
                    _usbVmOffDetachManualRequiredBusIds.Remove(busId);
                    _usbAttachedWithoutAckSinceUtc.Remove(busId);
                    _usbAttachedWithoutAckAttempts.Remove(busId);
                    _usbForceDetachFallbackBusIds.Remove(busId);
                    continue;
                }

                if (_usbVmOffDetachManualRequiredBusIds.Contains(busId))
                {
                    continue;
                }

                if (!_usbVmNotRunningSinceUtc.TryGetValue(busId, out var vmNotRunningSinceUtc))
                {
                    _usbVmNotRunningSinceUtc[busId] = now;
                    _usbAttachedWithoutAckAttempts[busId] = 0;
                    continue;
                }

                var vmOffDuration = now - vmNotRunningSinceUtc;
                if (vmOffDuration < VmAutoDetachDelayAfterVmStop)
                {
                    continue;
                }

                var confirmationTarget = Math.Clamp(_usbAutoDetachRetryAttempts, 1, 2);
                _usbAttachedWithoutAckAttempts.TryGetValue(busId, out var confirmationAttempts);
                confirmationAttempts++;
                _usbAttachedWithoutAckAttempts[busId] = confirmationAttempts;

                if (confirmationAttempts < confirmationTarget)
                {
                    Log.Debug(
                        "USB VM-off auto-detach pending confirmation. BusId={BusId}; SourceVmId={SourceVmId}; Attempt={Attempt}/{Target}; VmOffSeconds={VmOffSeconds}",
                        busId,
                        sourceVmId,
                        confirmationAttempts,
                        confirmationTarget,
                        (int)vmOffDuration.TotalSeconds);
                    continue;
                }

                var detached = await TryDetachBusWithRetryAsync(busId, _usbAutoDetachRetryDelay, token, "vm-off-known-owner");
                if (detached)
                {
                    detachedCount++;
                    _usbVmNotRunningSinceUtc.Remove(busId);
                    _usbVmOffDetachManualRequiredBusIds.Remove(busId);
                    _usbAttachedWithoutAckSinceUtc.Remove(busId);
                    _usbAttachedWithoutAckAttempts.Remove(busId);
                    _usbForceDetachFallbackBusIds.Remove(busId);
                }
                else
                {
                    _usbVmOffDetachManualRequiredBusIds.Add(busId);
                }

                continue;
            }

            if (!hasSourceVmId)
            {
                var attachedGuestName = (device.AttachedGuestComputerName ?? string.Empty).Trim();

                if (!string.IsNullOrWhiteSpace(attachedGuestName)
                    && runningVmNames.Contains(attachedGuestName))
                {
                    // Keep loopback attach stable while the mapped VM is running.
                    // Guest diagnostics can pause transiently; detaching here causes false disconnects.
                    if (withoutAckDuration >= LoopbackManagedUsbAttachGraceFloor)
                    {
                        Log.Debug(
                            "USB attach without fresh guest activity observed while VM still runs; auto-detach skipped. BusId={BusId}; AttachedGuestName={AttachedGuestName}; AckAgeSeconds={AckAgeSeconds}",
                            busId,
                            attachedGuestName,
                            (int)withoutAckDuration.TotalSeconds);
                    }

                    _usbVmNotRunningSinceUtc.Remove(busId);
                    _usbVmOffDetachManualRequiredBusIds.Remove(busId);
                    _usbAttachedWithoutAckSinceUtc.Remove(busId);
                    _usbAttachedWithoutAckAttempts.Remove(busId);
                    _usbForceDetachFallbackBusIds.Remove(busId);
                    continue;
                }

                // If at least one VM is running and no ownership mapping exists yet,
                // avoid false-detach during short startup/reconnect windows.
                if (runningVmNames.Count > 0 && string.IsNullOrWhiteSpace(attachedGuestName))
                {
                    if (withoutAckDuration >= LoopbackManagedUsbAttachGraceFloor)
                    {
                        Log.Debug(
                            "USB attach without owner mapping while at least one VM runs; auto-detach skipped. BusId={BusId}; AckAgeSeconds={AckAgeSeconds}",
                            busId,
                            (int)withoutAckDuration.TotalSeconds);
                    }

                    _usbVmNotRunningSinceUtc.Remove(busId);
                    _usbVmOffDetachManualRequiredBusIds.Remove(busId);
                    _usbAttachedWithoutAckSinceUtc.Remove(busId);
                    _usbAttachedWithoutAckAttempts.Remove(busId);
                    _usbForceDetachFallbackBusIds.Remove(busId);
                    continue;
                }

                if (_usbVmOffDetachManualRequiredBusIds.Contains(busId))
                {
                    continue;
                }

                if (!_usbVmNotRunningSinceUtc.TryGetValue(busId, out var unknownOwnerNotRunningSinceUtc))
                {
                    _usbVmNotRunningSinceUtc[busId] = now;
                    continue;
                }

                if ((now - unknownOwnerNotRunningSinceUtc) < VmAutoDetachDelayAfterVmStop)
                {
                    continue;
                }

                Log.Debug(
                    "USB auto-detach skipped because ownership is not confirmed. BusId={BusId}; AttachedGuestName={AttachedGuestName}",
                    busId,
                    string.IsNullOrWhiteSpace(attachedGuestName) ? "-" : attachedGuestName);

                continue;
            }
        }

        return detachedCount;
    }

    private static bool UsbDeviceListsMatch(IList<UsbIpDeviceInfo> current, IReadOnlyList<UsbIpDeviceInfo> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (!UsbDeviceVisualMatch(current[i], next[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool UsbDeviceIdentityOrderMatch(IList<UsbIpDeviceInfo> current, IReadOnlyList<UsbIpDeviceInfo> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        for (var i = 0; i < current.Count; i++)
        {
            if (!string.Equals(BuildUsbRuntimeSelectionKey(current[i]), BuildUsbRuntimeSelectionKey(next[i]), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool UsbDeviceIdentitySetMatch(IList<UsbIpDeviceInfo> current, IReadOnlyList<UsbIpDeviceInfo> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        var currentCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in current)
        {
            var key = BuildUsbRuntimeSelectionKey(device);
            if (!currentCounts.TryAdd(key, 1))
            {
                currentCounts[key]++;
            }
        }

        foreach (var device in next)
        {
            var key = BuildUsbRuntimeSelectionKey(device);
            if (!currentCounts.TryGetValue(key, out var count) || count <= 0)
            {
                return false;
            }

            if (count == 1)
            {
                currentCounts.Remove(key);
            }
            else
            {
                currentCounts[key] = count - 1;
            }
        }

        return currentCounts.Count == 0;
    }

    private static bool UsbDeviceVisualMatch(UsbIpDeviceInfo left, UsbIpDeviceInfo right)
    {
        return string.Equals(left.BusId?.Trim(), right.BusId?.Trim(), StringComparison.OrdinalIgnoreCase)
               && string.Equals(left.Description?.Trim(), right.Description?.Trim(), StringComparison.Ordinal)
               && string.Equals(left.HardwareId?.Trim(), right.HardwareId?.Trim(), StringComparison.OrdinalIgnoreCase)
             && string.Equals(left.HardwareIdentityKey?.Trim(), right.HardwareIdentityKey?.Trim(), StringComparison.OrdinalIgnoreCase)
               && string.Equals(left.InstanceId?.Trim(), right.InstanceId?.Trim(), StringComparison.OrdinalIgnoreCase)
               && string.Equals(left.PersistedGuid?.Trim(), right.PersistedGuid?.Trim(), StringComparison.OrdinalIgnoreCase)
                             && left.IsConnected == right.IsConnected
                             && left.IsShared == right.IsShared
                             && left.IsAttached == right.IsAttached
                             && left.IsAttachedByOtherGuest == right.IsAttachedByOtherGuest
               && string.Equals(left.ClientIpAddress?.Trim(), right.ClientIpAddress?.Trim(), StringComparison.OrdinalIgnoreCase)
               && string.Equals(left.AttachedGuestComputerName?.Trim(), right.AttachedGuestComputerName?.Trim(), StringComparison.OrdinalIgnoreCase)
                             && string.Equals(left.StateText?.Trim(), right.StateText?.Trim(), StringComparison.Ordinal)
               && string.Equals(left.DeviceIdentityKey?.Trim(), right.DeviceIdentityKey?.Trim(), StringComparison.OrdinalIgnoreCase)
               && string.Equals(left.CustomName?.Trim(), right.CustomName?.Trim(), StringComparison.Ordinal)
               && string.Equals(left.CustomComment?.Trim(), right.CustomComment?.Trim(), StringComparison.Ordinal);
    }

    private static string BuildUsbUnavailableStatus(string? details)
    {
        if (string.IsNullOrWhiteSpace(details))
        {
            return "USB nicht verfügbar (usbipd fehlt oder Dienst läuft nicht).";
        }

        if (details.Contains("nicht installiert", StringComparison.OrdinalIgnoreCase)
            || details.Contains("nicht gefunden", StringComparison.OrdinalIgnoreCase)
            || details.Contains("winget", StringComparison.OrdinalIgnoreCase))
        {
            return "USB nicht verfügbar: usbipd-win fehlt. Optional im Setup installieren oder manuell von https://github.com/dorssel/usbipd-win";
        }

        if (details.Contains("Dienst", StringComparison.OrdinalIgnoreCase)
            || details.Contains("service", StringComparison.OrdinalIgnoreCase))
        {
            return "USB nicht verfügbar: usbipd-Dienst läuft nicht.";
        }

        return "USB nicht verfügbar. Details im Log/Benachrichtigung prüfen.";
    }

    private static bool IsUsbRuntimeMissing(string? details)
    {
        if (string.IsNullOrWhiteSpace(details))
        {
            return false;
        }

        return details.Contains("nicht installiert", StringComparison.OrdinalIgnoreCase)
               || details.Contains("nicht gefunden", StringComparison.OrdinalIgnoreCase)
               || details.Contains("usbipd-win", StringComparison.OrdinalIgnoreCase)
               || details.Contains("usbipd.exe", StringComparison.OrdinalIgnoreCase)
               || details.Contains("winget", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTransientUsbInventoryFailure(string? details)
    {
        if (string.IsNullOrWhiteSpace(details))
        {
            return false;
        }

        return details.Contains("timeout", StringComparison.OrdinalIgnoreCase)
               || details.Contains("timed out", StringComparison.OrdinalIgnoreCase)
               || details.Contains("temporarily unavailable", StringComparison.OrdinalIgnoreCase)
               || details.Contains("resource busy", StringComparison.OrdinalIgnoreCase)
               || details.Contains("no buffer space", StringComparison.OrdinalIgnoreCase)
               || details.Contains("queue full", StringComparison.OrdinalIgnoreCase)
               || details.Contains("forcibly closed", StringComparison.OrdinalIgnoreCase)
               || details.Contains("connection reset", StringComparison.OrdinalIgnoreCase)
               || details.Contains("connection aborted", StringComparison.OrdinalIgnoreCase)
               || details.Contains("vom remotehost geschlossen", StringComparison.OrdinalIgnoreCase)
               || details.Contains("verbindungsversuch", StringComparison.OrdinalIgnoreCase)
               || details.Contains("aktiv verweigert", StringComparison.OrdinalIgnoreCase)
               || details.Contains("actively refused", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildUsbDeviceIdentityKey(UsbIpDeviceInfo device)
    {
        var hardwareId = GetUsbHardwareIdentityCandidate(device);
        if (!string.IsNullOrWhiteSpace(hardwareId) && IsPreciseUsbHardwareIdentity(hardwareId))
        {
            return "hardware:" + hardwareId;
        }

        if (!string.IsNullOrWhiteSpace(device.InstanceId))
        {
            return "instance:" + device.InstanceId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(device.PersistedGuid))
        {
            return "guid:" + device.PersistedGuid.Trim();
        }

        if (!string.IsNullOrWhiteSpace(hardwareId))
        {
            return "hardware:" + hardwareId;
        }

        if (!string.IsNullOrWhiteSpace(device.BusId))
        {
            return "busid:" + device.BusId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(device.Description))
        {
            return "description:" + device.Description.Trim();
        }

        return string.Empty;
    }

    private static IEnumerable<string> BuildUsbIdentityAliasKeys(UsbIpDeviceInfo device)
    {
        var hardwareId = GetUsbHardwareIdentityCandidate(device);
        if (!string.IsNullOrWhiteSpace(hardwareId))
        {
            yield return "hardware:" + hardwareId;
        }

        var fallbackHardwareId = NormalizeUsbHardwareId(device.HardwareId);
        if (!string.IsNullOrWhiteSpace(fallbackHardwareId)
            && !string.Equals(fallbackHardwareId, hardwareId, StringComparison.OrdinalIgnoreCase))
        {
            yield return "hardware:" + fallbackHardwareId;
        }

        if (!string.IsNullOrWhiteSpace(device.InstanceId))
        {
            yield return "instance:" + device.InstanceId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(device.PersistedGuid))
        {
            yield return "guid:" + device.PersistedGuid.Trim();
        }

    }

    private static string BuildUsbAutoShareKey(UsbIpDeviceInfo device)
    {
        return BuildUsbDeviceIdentityKey(device);
    }

    private static IEnumerable<string> BuildUsbLegacyAutoShareKeys(UsbIpDeviceInfo device)
    {
        if (!string.IsNullOrWhiteSpace(device.BusId))
        {
            yield return "busid:" + device.BusId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(device.InstanceId))
        {
            yield return "instance:" + device.InstanceId.Trim();
        }

        var hardwareId = NormalizeUsbHardwareId(device.HardwareId);
        if (!string.IsNullOrWhiteSpace(hardwareId))
        {
            yield return "hardware:" + hardwareId;
        }

        var preciseHardwareId = NormalizeUsbHardwareId(device.HardwareIdentityKey);
        if (!string.IsNullOrWhiteSpace(preciseHardwareId)
            && !string.Equals(preciseHardwareId, hardwareId, StringComparison.OrdinalIgnoreCase))
        {
            yield return "hardware:" + preciseHardwareId;
        }

    }

    private void TryMigrateLegacyUsbIdentityKeys(IReadOnlyList<UsbIpDeviceInfo> devices)
    {
        var hasLegacyBusIdKeys = _usbAutoShareDeviceKeys.Any(key => IsLegacyBusIdKey(key))
                                 || _usbDeviceMetadataByKey.Keys.Any(key => IsLegacyBusIdKey(key));
        var hasLegacyGuidKeys = _usbAutoShareDeviceKeys.Any(key => IsLegacyGuidKey(key))
                                || _usbDeviceMetadataByKey.Keys.Any(key => IsLegacyGuidKey(key));

        if (_usbHardwareIdentityMigrationCompleted && !hasLegacyBusIdKeys && !hasLegacyGuidKeys)
        {
            return;
        }

        if (!hasLegacyBusIdKeys && !hasLegacyGuidKeys)
        {
            _usbHardwareIdentityMigrationCompleted = true;
            PersistUsbAutoShareConfig();
            return;
        }

        var hardwareByBusIdKey = devices
            .Where(device => !string.IsNullOrWhiteSpace(device.BusId))
            .Select(device => new
            {
                BusKey = "busid:" + device.BusId.Trim(),
                HardwareKey = BuildUsbHardwareIdentityKey(device)
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.HardwareKey))
            .ToDictionary(item => item.BusKey, item => item.HardwareKey, StringComparer.OrdinalIgnoreCase);

        var preferredIdentityByGuidKey = devices
            .Where(device => !string.IsNullOrWhiteSpace(device.PersistedGuid))
            .Select(device => new
            {
                GuidKey = "guid:" + device.PersistedGuid.Trim(),
                PreferredKey = BuildPreferredUsbMigrationKey(device)
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.PreferredKey)
                           && !string.Equals(item.GuidKey, item.PreferredKey, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(item => item.GuidKey, item => item.PreferredKey, StringComparer.OrdinalIgnoreCase);

        if (hardwareByBusIdKey.Count == 0 && preferredIdentityByGuidKey.Count == 0)
        {
            return;
        }

        var changed = false;

        foreach (var legacyKey in _usbAutoShareDeviceKeys.Where(IsLegacyBusIdKey).ToList())
        {
            if (!hardwareByBusIdKey.TryGetValue(legacyKey, out var hardwareKey))
            {
                continue;
            }

            changed = _usbAutoShareDeviceKeys.Remove(legacyKey) || changed;
            changed = _usbAutoShareDeviceKeys.Add(hardwareKey) || changed;
        }

        foreach (var legacyKey in _usbAutoShareDeviceKeys.Where(IsLegacyGuidKey).ToList())
        {
            if (!preferredIdentityByGuidKey.TryGetValue(legacyKey, out var mappedKey))
            {
                continue;
            }

            changed = _usbAutoShareDeviceKeys.Remove(legacyKey) || changed;
            changed = _usbAutoShareDeviceKeys.Add(mappedKey) || changed;
        }

        foreach (var legacyKey in _usbDeviceMetadataByKey.Keys.Where(IsLegacyBusIdKey).ToList())
        {
            if (!hardwareByBusIdKey.TryGetValue(legacyKey, out var hardwareKey)
                || !_usbDeviceMetadataByKey.TryGetValue(legacyKey, out var legacyMetadata))
            {
                continue;
            }

            if (_usbDeviceMetadataByKey.TryGetValue(hardwareKey, out var existingMetadata))
            {
                var mergedName = string.IsNullOrWhiteSpace(existingMetadata.CustomName)
                    ? legacyMetadata.CustomName
                    : existingMetadata.CustomName;
                var mergedComment = string.IsNullOrWhiteSpace(existingMetadata.Comment)
                    ? legacyMetadata.Comment
                    : existingMetadata.Comment;
                var mergedBlockInGuest = existingMetadata.BlockInGuest || legacyMetadata.BlockInGuest;

                _usbDeviceMetadataByKey[hardwareKey] = new UsbDeviceMetadataEntry
                {
                    DeviceKey = hardwareKey,
                    CustomName = (mergedName ?? string.Empty).Trim(),
                    Comment = (mergedComment ?? string.Empty).Trim(),
                    BlockInGuest = mergedBlockInGuest
                };
            }
            else
            {
                _usbDeviceMetadataByKey[hardwareKey] = new UsbDeviceMetadataEntry
                {
                    DeviceKey = hardwareKey,
                    CustomName = (legacyMetadata.CustomName ?? string.Empty).Trim(),
                    Comment = (legacyMetadata.Comment ?? string.Empty).Trim(),
                    BlockInGuest = legacyMetadata.BlockInGuest
                };
            }

            changed = _usbDeviceMetadataByKey.Remove(legacyKey) || changed;
        }

        foreach (var legacyKey in _usbDeviceMetadataByKey.Keys.Where(IsLegacyGuidKey).ToList())
        {
            if (!preferredIdentityByGuidKey.TryGetValue(legacyKey, out var mappedKey)
                || !_usbDeviceMetadataByKey.TryGetValue(legacyKey, out var legacyMetadata))
            {
                continue;
            }

            if (_usbDeviceMetadataByKey.TryGetValue(mappedKey, out var existingMetadata))
            {
                var mergedName = string.IsNullOrWhiteSpace(existingMetadata.CustomName)
                    ? legacyMetadata.CustomName
                    : existingMetadata.CustomName;
                var mergedComment = string.IsNullOrWhiteSpace(existingMetadata.Comment)
                    ? legacyMetadata.Comment
                    : existingMetadata.Comment;
                var mergedBlockInGuest = existingMetadata.BlockInGuest || legacyMetadata.BlockInGuest;

                _usbDeviceMetadataByKey[mappedKey] = new UsbDeviceMetadataEntry
                {
                    DeviceKey = mappedKey,
                    CustomName = (mergedName ?? string.Empty).Trim(),
                    Comment = (mergedComment ?? string.Empty).Trim(),
                    BlockInGuest = mergedBlockInGuest
                };
            }
            else
            {
                _usbDeviceMetadataByKey[mappedKey] = new UsbDeviceMetadataEntry
                {
                    DeviceKey = mappedKey,
                    CustomName = (legacyMetadata.CustomName ?? string.Empty).Trim(),
                    Comment = (legacyMetadata.Comment ?? string.Empty).Trim(),
                    BlockInGuest = legacyMetadata.BlockInGuest
                };
            }

            changed = _usbDeviceMetadataByKey.Remove(legacyKey) || changed;
        }

        var hasRemainingLegacyBusIdKeys = _usbAutoShareDeviceKeys.Any(IsLegacyBusIdKey)
                                          || _usbDeviceMetadataByKey.Keys.Any(IsLegacyBusIdKey);
        var hasRemainingLegacyGuidKeys = _usbAutoShareDeviceKeys.Any(IsLegacyGuidKey)
                                         || _usbDeviceMetadataByKey.Keys.Any(IsLegacyGuidKey);
        if (!hasRemainingLegacyBusIdKeys && !hasRemainingLegacyGuidKeys)
        {
            _usbHardwareIdentityMigrationCompleted = true;
            changed = true;
        }

        if (!changed)
        {
            return;
        }

        PersistUsbAutoShareConfig();
    }

    private static bool IsLegacyBusIdKey(string? key)
    {
        return !string.IsNullOrWhiteSpace(key)
               && key.StartsWith("busid:", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLegacyGuidKey(string? key)
    {
        return !string.IsNullOrWhiteSpace(key)
               && key.StartsWith("guid:", StringComparison.OrdinalIgnoreCase);
    }

    private bool PurgeLegacyUsbBusIdKeysInMemory()
    {
        var changed = false;

        foreach (var legacyKey in _usbAutoShareDeviceKeys.Where(IsLegacyBusIdKey).ToList())
        {
            changed = _usbAutoShareDeviceKeys.Remove(legacyKey) || changed;
        }

        foreach (var legacyKey in _usbDeviceMetadataByKey.Keys.Where(IsLegacyBusIdKey).ToList())
        {
            changed = _usbDeviceMetadataByKey.Remove(legacyKey) || changed;
        }

        if (changed)
        {
            _usbHardwareIdentityMigrationCompleted = true;
        }

        return changed;
    }

    private static string BuildUsbHardwareIdentityKey(UsbIpDeviceInfo device)
    {
        var hardwareId = GetUsbHardwareIdentityCandidate(device);
        return string.IsNullOrWhiteSpace(hardwareId) ? string.Empty : "hardware:" + hardwareId;
    }

    private static string BuildPreciseUsbHardwareIdentityKey(UsbIpDeviceInfo device)
    {
        var preciseHardwareId = NormalizeUsbHardwareId(device.HardwareIdentityKey);
        if (string.IsNullOrWhiteSpace(preciseHardwareId) || !IsPreciseUsbHardwareIdentity(preciseHardwareId))
        {
            return string.Empty;
        }

        return "hardware:" + preciseHardwareId;
    }

    private static string BuildPreferredUsbMigrationKey(UsbIpDeviceInfo device)
    {
        var preciseHardwareKey = BuildPreciseUsbHardwareIdentityKey(device);
        if (!string.IsNullOrWhiteSpace(preciseHardwareKey))
        {
            return preciseHardwareKey;
        }

        if (!string.IsNullOrWhiteSpace(device.InstanceId))
        {
            return "instance:" + device.InstanceId.Trim();
        }

        return string.Empty;
    }

    private bool IsUsbAutoShareEnabledForDevice(UsbIpDeviceInfo device)
    {
        var key = BuildUsbAutoShareKey(device);
        if (!string.IsNullOrWhiteSpace(key) && _usbAutoShareDeviceKeys.Contains(key))
        {
            return true;
        }

        foreach (var aliasKey in BuildUsbIdentityAliasKeys(device))
        {
            if (_usbAutoShareDeviceKeys.Contains(aliasKey))
            {
                return true;
            }
        }

        foreach (var legacyKey in BuildUsbLegacyAutoShareKeys(device))
        {
            if (_usbAutoShareDeviceKeys.Contains(legacyKey))
            {
                return true;
            }
        }

        return false;
    }

    private void ApplyUsbDeviceMetadata(UsbIpDeviceInfo device)
    {
        if (device is null)
        {
            return;
        }

        var deviceKey = !string.IsNullOrWhiteSpace(device.DeviceIdentityKey)
            ? device.DeviceIdentityKey.Trim()
            : BuildUsbDeviceIdentityKey(device);

        device.DeviceIdentityKey = deviceKey;

        _usbDeviceMetadataByKey.TryGetValue(deviceKey, out var metadata);
        if (metadata is null)
        {
            foreach (var lookupKey in BuildUsbIdentityAliasKeys(device))
            {
                if (_usbDeviceMetadataByKey.TryGetValue(lookupKey, out metadata))
                {
                    break;
                }
            }
        }

        if (metadata is null)
        {
            device.CustomName = string.Empty;
            device.CustomComment = string.Empty;
            device.IsGuestConnectionBlocked = false;
            return;
        }

        device.CustomName = (metadata.CustomName ?? string.Empty).Trim();
        device.CustomComment = (metadata.Comment ?? string.Empty).Trim();
        device.IsGuestConnectionBlocked = metadata.BlockInGuest;
    }

    private void PersistUsbAutoShareConfig()
    {
        try
        {
            var configResult = _configService.LoadOrCreate(_configPath);
            configResult.Config.Usb.AutoShareDeviceKeys = _usbAutoShareDeviceKeys
                .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
                .ToList();
            configResult.Config.Usb.DeviceMetadata = _usbDeviceMetadataByKey.Values
                .Select(entry => new UsbDeviceMetadataEntry
                {
                    DeviceKey = (entry.DeviceKey ?? string.Empty).Trim(),
                    CustomName = (entry.CustomName ?? string.Empty).Trim(),
                    Comment = (entry.Comment ?? string.Empty).Trim(),
                    BlockInGuest = entry.BlockInGuest
                })
                .Where(entry => !string.IsNullOrWhiteSpace(entry.DeviceKey)
                                && (!string.IsNullOrWhiteSpace(entry.CustomName)
                                    || !string.IsNullOrWhiteSpace(entry.Comment)
                                    || entry.BlockInGuest))
                .OrderBy(entry => entry.DeviceKey, StringComparer.OrdinalIgnoreCase)
                .ToList();
            configResult.Config.Usb.HardwareIdentityMigrationCompleted = _usbHardwareIdentityMigrationCompleted;
            configResult.Config.Usb.UsbConfigResetMigrationApplied = _usbConfigResetMigrationApplied;

            if (!_configService.TrySave(_configPath, configResult.Config, out var errorMessage))
            {
                AddNotification($"USB Auto-Share-Konfiguration konnte nicht gespeichert werden: {errorMessage}", "Warning");
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "USB Auto-Share-Konfiguration konnte nicht gespeichert werden.");
            AddNotification("USB Auto-Share-Konfiguration konnte nicht gespeichert werden.", "Warning");
        }
    }

    private async Task BindSelectedUsbDeviceAsync()
    {
        if (SelectedUsbDevice is null || string.IsNullOrWhiteSpace(SelectedUsbDevice.BusId))
        {
            return;
        }

        var busId = SelectedUsbDevice.BusId;
        if (!IsProcessElevated())
        {
            AddNotification("UAC wird angefordert für USB Share...", "Info");
        }

        await ExecuteBusyActionAsync($"USB-Gerät {busId} wird freigegeben...", async token =>
        {
            await _usbIpService.BindAsync(busId, force: false, token);
            AddNotification($"USB-Gerät '{busId}' wurde freigegeben.", "Success");
        });

        try
        {
            await LoadUsbDevicesAsync(showNotification: false);

            await Task.Delay(TimeSpan.FromSeconds(2), _lifetimeCancellation.Token);
            await LoadUsbDevicesAsync(showNotification: false, useBusyIndicator: false);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "USB-Liste konnte nach Share nicht vollständig aktualisiert werden. BusId={BusId}", busId);
            AddNotification("USB-Liste konnte nach Share nicht vollständig aktualisiert werden.", "Warning");
        }
    }

    private async Task UnbindSelectedUsbDeviceAsync()
    {
        if (SelectedUsbDevice is null || string.IsNullOrWhiteSpace(SelectedUsbDevice.BusId))
        {
            return;
        }

        var busId = SelectedUsbDevice.BusId;
        if (!IsProcessElevated())
        {
            AddNotification("UAC wird angefordert für USB Unshare...", "Info");
        }

        await ExecuteBusyActionAsync($"USB-Freigabe für {busId} wird entfernt...", async token =>
        {
            await _usbIpService.UnbindAsync(busId, token);
            AddNotification($"USB-Freigabe für '{busId}' wurde entfernt.", "Success");
        });

        try
        {
            await LoadUsbDevicesAsync(showNotification: false, applyAutoShare: false);

            await Task.Delay(TimeSpan.FromSeconds(2), _lifetimeCancellation.Token);
            await LoadUsbDevicesAsync(showNotification: false, applyAutoShare: false, useBusyIndicator: false);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "USB-Liste konnte nach Unshare nicht vollständig aktualisiert werden. BusId={BusId}", busId);
            AddNotification("USB-Liste konnte nach Unshare nicht vollständig aktualisiert werden.", "Warning");
        }
    }

    private async Task DetachSelectedUsbDeviceAsync()
    {
        if (SelectedUsbDevice is null || string.IsNullOrWhiteSpace(SelectedUsbDevice.BusId))
        {
            return;
        }

        var busId = SelectedUsbDevice.BusId;

        await ExecuteBusyActionAsync($"USB-Gerät {busId} wird getrennt...", async token =>
        {
            await _usbIpService.DetachAsync(busId, token);
            AddNotification($"USB-Gerät '{busId}' wurde getrennt.", "Success");
        });

        await LoadUsbDevicesAsync(showNotification: false);
    }

    private async Task UnbindAllUsbDevicesAsync()
    {
        if (!IsProcessElevated())
        {
            AddNotification("UAC wird angefordert für USB Unbind All...", "Info");
        }

        await ExecuteBusyActionAsync("Alle USB-Freigaben werden entfernt...", async token =>
        {
            await _usbIpService.UnbindAllAsync(token);
            AddNotification("Alle USB-Freigaben wurden entfernt.", "Success");
        });

        try
        {
            await LoadUsbDevicesAsync(showNotification: false, applyAutoShare: false);

            await Task.Delay(TimeSpan.FromSeconds(2), _lifetimeCancellation.Token);
            await LoadUsbDevicesAsync(showNotification: false, applyAutoShare: false, useBusyIndicator: false);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "USB-Liste konnte nach Unbind All nicht vollständig aktualisiert werden.");
            AddNotification("USB-Liste konnte nach Unbind All nicht vollständig aktualisiert werden.", "Warning");
        }
    }

    private async Task EnsureSelectedVmNetworkSelectionAsync(bool showNotificationOnMissingSwitch)
    {
        if (SelectedVm is null)
        {
            AvailableVmNetworkAdapters.Clear();
            SelectedVmNetworkAdapter = null;
            SelectedSwitch = null;
            NetworkSwitchStatusHint = "Keine VM ausgewählt.";
            LogHostDebug("host.vmnet.ensure.skip.no-vm");
            return;
        }

        try
        {
            var selectedVmName = SelectedVm.Name;
            var previouslySelectedAdapterName = SelectedVmNetworkAdapter?.Name;
            var appliedFromCache = false;

            if (TryGetFreshVmNetworkAdapterRuntimeCache(selectedVmName, out var cachedRuntimeAdapters))
            {
                ApplyVmNetworkAdaptersToSelection(selectedVmName, cachedRuntimeAdapters, previouslySelectedAdapterName, showNotificationOnMissingSwitch);
                appliedFromCache = true;
                LogHostDebug("host.vmnet.ensure.cache-hit.runtime VmName={VmName}; AdapterCount={AdapterCount}", selectedVmName, cachedRuntimeAdapters.Count);
            }

            if (!appliedFromCache && TryGetStartupCachedVmNetworkAdapters(selectedVmName, out var cachedStartupAdapters))
            {
                ApplyVmNetworkAdaptersToSelection(selectedVmName, cachedStartupAdapters, previouslySelectedAdapterName, showNotificationOnMissingSwitch: false);
                appliedFromCache = true;
                LogHostDebug("host.vmnet.ensure.cache-hit.startup VmName={VmName}; AdapterCount={AdapterCount}", selectedVmName, cachedStartupAdapters.Count);
            }

            if (appliedFromCache)
            {
                if (TryMarkVmNetworkLiveRefreshPending(selectedVmName, force: false))
                {
                    _ = RefreshSelectedVmNetworkSelectionFromLiveAsync(
                        selectedVmName,
                        previouslySelectedAdapterName,
                        showNotificationOnMissingSwitch);
                }

                LogHostDebug("host.vmnet.ensure.cache-applied VmName={VmName}", selectedVmName);

                return;
            }

            var adaptersTask = _hyperVService.GetVmNetworkAdaptersAsync(selectedVmName, _lifetimeCancellation.Token);
            var foregroundTimeoutTask = Task.Delay(TimeSpan.FromSeconds(4), _lifetimeCancellation.Token);
            var completedTask = await Task.WhenAny(adaptersTask, foregroundTimeoutTask);

            if (completedTask != adaptersTask)
            {
                NetworkSwitchStatusHint = "Netzwerkdaten werden im Hintergrund geladen...";
                LogHostDebug("host.vmnet.ensure.timeout.background VmName={VmName}", selectedVmName);

                if (TryMarkVmNetworkLiveRefreshPending(selectedVmName, force: true))
                {
                    _ = RefreshSelectedVmNetworkSelectionFromLiveAsync(
                        selectedVmName,
                        previouslySelectedAdapterName,
                        showNotificationOnMissingSwitch);
                }

                return;
            }

            var adapters = await adaptersTask;

            if (SelectedVm is null || !string.Equals(SelectedVm.Name, selectedVmName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var normalizedAdapters = NormalizeVmNetworkAdapters(adapters);
            UpdateVmNetworkAdapterRuntimeCache(selectedVmName, normalizedAdapters);
            UpdateStartupReadCache(vmNetworkAdaptersVmName: selectedVmName, vmNetworkAdapters: normalizedAdapters);
            ApplyVmNetworkAdaptersToSelection(selectedVmName, normalizedAdapters, previouslySelectedAdapterName, showNotificationOnMissingSwitch);
            LogHostDebug("host.vmnet.ensure.live-applied VmName={VmName}; AdapterCount={AdapterCount}", selectedVmName, normalizedAdapters.Count);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Netzwerkkarten für VM {VmName} konnten nicht gelesen werden.", SelectedVm.Name);
            LogHostDebug("host.vmnet.ensure.failed VmName={VmName}; Message={Message}", SelectedVm.Name, ex.Message);
        }
    }

    private async Task RefreshSelectedVmNetworkSelectionFromLiveAsync(
        string selectedVmName,
        string? previouslySelectedAdapterName,
        bool showNotificationOnMissingSwitch)
    {
        LogHostDebug("host.vmnet.live-refresh.begin VmName={VmName}", selectedVmName);
        try
        {
            var adapters = await _hyperVService.GetVmNetworkAdaptersAsync(selectedVmName, _lifetimeCancellation.Token);

            if (SelectedVm is null || !string.Equals(SelectedVm.Name, selectedVmName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var normalizedAdapters = NormalizeVmNetworkAdapters(adapters);
            UpdateVmNetworkAdapterRuntimeCache(selectedVmName, normalizedAdapters);
            UpdateStartupReadCache(vmNetworkAdaptersVmName: selectedVmName, vmNetworkAdapters: normalizedAdapters);
            ApplyVmNetworkAdaptersToSelection(selectedVmName, normalizedAdapters, previouslySelectedAdapterName, showNotificationOnMissingSwitch);
            LogHostDebug("host.vmnet.live-refresh.ok VmName={VmName}; AdapterCount={AdapterCount}", selectedVmName, normalizedAdapters.Count);
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Live refresh der VM-Netzwerkkarten im Hintergrund fehlgeschlagen. VmName={VmName}", selectedVmName);
        }
        finally
        {
            UnmarkVmNetworkLiveRefreshPending(selectedVmName);
            LogHostDebug("host.vmnet.live-refresh.end VmName={VmName}", selectedVmName);
        }
    }

    private bool TryMarkVmNetworkLiveRefreshPending(string vmName, bool force)
    {
        var normalizedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedVmName))
        {
            return false;
        }

        lock (_vmNetworkLiveRefreshSync)
        {
            if (_vmNetworkLiveRefreshPendingByVmName.Contains(normalizedVmName))
            {
                return false;
            }

            if (!force
                && _vmNetworkLiveRefreshLastStartedByVmName.TryGetValue(normalizedVmName, out var lastStartedAtUtc)
                && (DateTimeOffset.UtcNow - lastStartedAtUtc) < VmNetworkAdapterLiveRefreshMinInterval)
            {
                return false;
            }

            _vmNetworkLiveRefreshPendingByVmName.Add(normalizedVmName);
            _vmNetworkLiveRefreshLastStartedByVmName[normalizedVmName] = DateTimeOffset.UtcNow;
            return true;
        }
    }

    private void UnmarkVmNetworkLiveRefreshPending(string vmName)
    {
        var normalizedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedVmName))
        {
            return;
        }

        lock (_vmNetworkLiveRefreshSync)
        {
            _vmNetworkLiveRefreshPendingByVmName.Remove(normalizedVmName);
        }
    }

    private void ApplyVmNetworkAdaptersToSelection(
        string selectedVmName,
        IReadOnlyList<HyperVVmNetworkAdapterInfo> adapters,
        string? previouslySelectedAdapterName,
        bool showNotificationOnMissingSwitch)
    {
        if (SelectedVm is null || !string.Equals(SelectedVm.Name, selectedVmName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AvailableVmNetworkAdapters.Clear();
        foreach (var adapter in adapters)
        {
            AvailableVmNetworkAdapters.Add(new HyperVVmNetworkAdapterInfo
            {
                Name = adapter.Name,
                SwitchName = adapter.SwitchName,
                MacAddress = adapter.MacAddress,
                IpAddresses = [.. adapter.IpAddresses],
                Ipv4Address = adapter.Ipv4Address,
                Ipv4SubnetMask = adapter.Ipv4SubnetMask,
                Ipv4Gateway = adapter.Ipv4Gateway,
                GuestComputerName = adapter.GuestComputerName
            });
        }

        if (AvailableVmNetworkAdapters.Count == 0)
        {
            SelectedVmNetworkAdapter = null;
            SelectedVmCurrentSwitch = NotConnectedSwitchDisplay;
            SelectedSwitch = null;
            NetworkSwitchStatusHint = "Keine VM-Netzwerkkarten gefunden.";
            ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
            DisconnectSwitchCommand.NotifyCanExecuteChanged();
            return;
        }

        SelectedVmNetworkAdapter = AvailableVmNetworkAdapters.FirstOrDefault(item =>
                                      string.Equals(item.Name, previouslySelectedAdapterName, StringComparison.OrdinalIgnoreCase))
                                  ?? AvailableVmNetworkAdapters.FirstOrDefault();

        SelectedVmCurrentSwitch = NormalizeSwitchDisplayName(SelectedVmNetworkAdapter?.SwitchName);

        var selectedVmEntry = AvailableVms.FirstOrDefault(vm =>
            string.Equals(vm.Name, selectedVmName, StringComparison.OrdinalIgnoreCase));

        if (selectedVmEntry is not null)
        {
            selectedVmEntry.RuntimeSwitchName = SelectedVmCurrentSwitch;
        }

        SyncSelectedSwitchWithCurrentVm(showNotificationOnMissingSwitch);
        NotifyTrayStateChanged();
    }

    private IReadOnlyList<HyperVVmNetworkAdapterInfo> NormalizeVmNetworkAdapters(IEnumerable<HyperVVmNetworkAdapterInfo> adapters)
    {
        var normalized = adapters
            .Where(adapter => adapter is not null)
            .Select(adapter => new HyperVVmNetworkAdapterInfo
            {
                Name = (adapter.Name ?? string.Empty).Trim(),
                SwitchName = NormalizeSwitchDisplayName(adapter.SwitchName),
                MacAddress = (adapter.MacAddress ?? string.Empty).Trim(),
                IpAddresses = [.. adapter.IpAddresses],
                Ipv4Address = (adapter.Ipv4Address ?? string.Empty).Trim(),
                Ipv4SubnetMask = (adapter.Ipv4SubnetMask ?? string.Empty).Trim(),
                Ipv4Gateway = (adapter.Ipv4Gateway ?? string.Empty).Trim(),
                GuestComputerName = (adapter.GuestComputerName ?? string.Empty).Trim()
            })
            .Where(adapter => !string.IsNullOrWhiteSpace(adapter.Name))
            .GroupBy(adapter => adapter.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(adapter => adapter.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var adapter in normalized)
        {
            ApplyGuestNetworkDiagnosticsToAdapter(adapter);
        }

        return normalized;
    }

    private bool TryGetFreshVmNetworkAdapterRuntimeCache(string vmName, out IReadOnlyList<HyperVVmNetworkAdapterInfo> adapters)
    {
        adapters = [];
        if (string.IsNullOrWhiteSpace(vmName))
        {
            return false;
        }

        if (!_vmNetworkAdaptersRuntimeCacheByVmName.TryGetValue(vmName.Trim(), out var cacheEntry))
        {
            return false;
        }

        if ((DateTimeOffset.UtcNow - cacheEntry.CachedAtUtc) > VmNetworkAdapterRuntimeCacheTtl)
        {
            return false;
        }

        adapters = cacheEntry.Adapters;
        return adapters.Count > 0;
    }

    private void UpdateVmNetworkAdapterRuntimeCache(string vmName, IReadOnlyList<HyperVVmNetworkAdapterInfo> adapters)
    {
        var normalizedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedVmName))
        {
            return;
        }

        _vmNetworkAdaptersRuntimeCacheByVmName[normalizedVmName] =
            (DateTimeOffset.UtcNow, NormalizeVmNetworkAdapters(adapters));
    }

    private bool TryGetStartupCachedVmNetworkAdapters(string vmName, out IReadOnlyList<HyperVVmNetworkAdapterInfo> adapters)
    {
        adapters = [];
        var normalizedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedVmName))
        {
            return false;
        }

        if (!TryReadStartupReadCache(out var snapshot))
        {
            return false;
        }

        var vmNetworkAdapterEntries = snapshot.VmNetworkAdapters ?? [];
        var cacheEntry = vmNetworkAdapterEntries.FirstOrDefault(entry =>
            string.Equals(entry.VmName, normalizedVmName, StringComparison.OrdinalIgnoreCase));
        if (cacheEntry is null)
        {
            return false;
        }

        if ((DateTimeOffset.UtcNow - cacheEntry.CachedAtUtc) > StartupReadCacheMaxAge)
        {
            return false;
        }

        var normalized = NormalizeVmNetworkAdapters(cacheEntry.Adapters ?? []);
        if (normalized.Count == 0)
        {
            return false;
        }

        adapters = normalized;
        UpdateVmNetworkAdapterRuntimeCache(normalizedVmName, normalized);
        return true;
    }

    private void SyncSelectedSwitchWithCurrentVm(bool showNotificationOnMissingSwitch)
    {
        if (!AreSwitchesLoaded)
        {
            SelectedSwitch = null;
            NetworkSwitchStatusHint = "Switch-Liste noch nicht geladen.";
            ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
            return;
        }

        if (SelectedVmNetworkAdapter is null)
        {
            SelectedSwitch = null;
            NetworkSwitchStatusHint = "Bitte VM-Netzwerkkarte auswählen.";
            ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
            return;
        }

        if (AvailableSwitches.Count == 0)
        {
            SelectedSwitch = null;
            NetworkSwitchStatusHint = "Keine Switches verfügbar.";
            ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
            return;
        }

        if (IsNotConnectedSwitchDisplay(SelectedVmCurrentSwitch))
        {
            SelectedSwitch = null;
            NetworkSwitchStatusHint = $"{GetAdapterDisplayName(SelectedVmNetworkAdapter)}: {NotConnectedSwitchDisplay}";
            ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
            return;
        }

        var matchingSwitch = AvailableSwitches.FirstOrDefault(item =>
            string.Equals(item.Name, SelectedVmCurrentSwitch, StringComparison.OrdinalIgnoreCase));

        if (matchingSwitch is null)
        {
            SelectedSwitch = null;
            NetworkSwitchStatusHint = $"Aktiver Switch '{SelectedVmCurrentSwitch}' für '{GetAdapterDisplayName(SelectedVmNetworkAdapter)}' ist nicht in der aktuellen Liste.";
            if (showNotificationOnMissingSwitch)
            {
                AddNotification(NetworkSwitchStatusHint, "Warning");
            }

            ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
            return;
        }

        SelectedSwitch = matchingSwitch;
        NetworkSwitchStatusHint = $"Aktiver Switch ({GetAdapterDisplayName(SelectedVmNetworkAdapter)}): {matchingSwitch.Name}";
        ConnectSelectedSwitchCommand.NotifyCanExecuteChanged();
    }

    private static string NormalizeSwitchDisplayName(string? switchName)
    {
        return string.IsNullOrWhiteSpace(switchName) ? NotConnectedSwitchDisplay : switchName.Trim();
    }

    private static bool IsNotConnectedSwitchDisplay(string? switchName)
    {
        return string.IsNullOrWhiteSpace(switchName)
               || string.Equals(switchName, "-", StringComparison.Ordinal)
               || string.Equals(switchName, NotConnectedSwitchDisplay, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetAdapterDisplayName(HyperVVmNetworkAdapterInfo? adapter)
    {
        if (adapter is null)
        {
            return "Network Adapter";
        }

        return string.IsNullOrWhiteSpace(adapter.Name) ? "Network Adapter" : adapter.Name;
    }

    private static void ApplyGuestNetworkDiagnosticsToAdapter(HyperVVmNetworkAdapterInfo adapter)
    {
        adapter.Ipv4Address = adapter.IpAddresses
            .Select(address => (address ?? string.Empty).Trim())
            .FirstOrDefault(IsValidIpv4Address)
            ?? string.Empty;

        adapter.Ipv4SubnetMask = string.Empty;
        adapter.Ipv4Gateway = string.Empty;
        adapter.GuestComputerName = string.Empty;

        if (string.IsNullOrWhiteSpace(adapter.Ipv4Address))
        {
            return;
        }

        if (!GuestNetworkDiagnosticsRegistry.TryGetFreshEntryByIpv4(adapter.Ipv4Address, GuestNetworkDiagnosticsFreshness, out var networkEntry))
        {
            if (!GuestNetworkDiagnosticsRegistry.TryGetSingleFreshEntry(GuestNetworkDiagnosticsFreshness, out networkEntry))
            {
                return;
            }
        }

        adapter.Ipv4SubnetMask = networkEntry.SubnetMask;
        adapter.Ipv4Gateway = networkEntry.Gateway;
        adapter.GuestComputerName = networkEntry.GuestComputerName;
    }

    private static bool IsValidIpv4Address(string address)
    {
        return IPAddress.TryParse(address, out var parsed)
               && parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;
    }

    public void RefreshVmNetworkDiagnosticsFromRegistry()
    {
        if (AvailableVmNetworkAdapters.Count == 0)
        {
            return;
        }

        var selectedAdapterName = SelectedVmNetworkAdapter?.Name ?? string.Empty;
        var updatedAdapters = AvailableVmNetworkAdapters
            .Select(adapter => new HyperVVmNetworkAdapterInfo
            {
                Name = adapter.Name,
                SwitchName = adapter.SwitchName,
                MacAddress = adapter.MacAddress,
                IpAddresses = [.. adapter.IpAddresses],
                Ipv4Address = adapter.Ipv4Address,
                Ipv4SubnetMask = adapter.Ipv4SubnetMask,
                Ipv4Gateway = adapter.Ipv4Gateway,
                GuestComputerName = adapter.GuestComputerName
            })
            .ToList();

        foreach (var adapter in updatedAdapters)
        {
            ApplyGuestNetworkDiagnosticsToAdapter(adapter);
        }

        AvailableVmNetworkAdapters.Clear();
        foreach (var adapter in updatedAdapters)
        {
            AvailableVmNetworkAdapters.Add(adapter);
        }

        SelectedVmNetworkAdapter = AvailableVmNetworkAdapters.FirstOrDefault(adapter =>
            !string.IsNullOrWhiteSpace(selectedAdapterName)
            && string.Equals(adapter.Name, selectedAdapterName, StringComparison.OrdinalIgnoreCase))
            ?? AvailableVmNetworkAdapters.FirstOrDefault();

        OnPropertyChanged(nameof(SelectedVmAdapterSwitchDisplay));
    }

    private async Task ConnectSelectedSwitchAsync()
    {
        if (SelectedSwitch is null || SelectedVm is null || SelectedVmNetworkAdapter is null)
        {
            return;
        }

        await ExecuteBusyActionAsync("VM-Netzwerk wird verbunden...", async token =>
        {
            await _hyperVService.ConnectVmNetworkAdapterAsync(SelectedVm.Name, SelectedSwitch.Name, SelectedVmNetworkAdapter.Name, token);
            AddNotification($"'{SelectedVm.Name}' Adapter '{GetAdapterDisplayName(SelectedVmNetworkAdapter)}' mit '{SelectedSwitch.Name}' verbunden.", "Success");

            if (ShouldAutoRestartHnsAfterConnect(SelectedSwitch.Name))
            {
                var hnsResult = await _hnsService.RestartHnsElevatedAsync(token);
                AddNotification(
                    hnsResult.Success ? hnsResult.Message : $"HNS Neustart fehlgeschlagen: {hnsResult.Message}",
                    hnsResult.Success ? "Success" : "Error");
            }
        });
        await RefreshVmStatusByNameAsync(SelectedVm.Name);
    }

    private async Task DisconnectSwitchAsync()
    {
        if (SelectedVm is null || SelectedVmNetworkAdapter is null)
        {
            return;
        }

        await ExecuteBusyActionAsync("VM-Netzwerk wird getrennt...", async token =>
        {
            await _hyperVService.DisconnectVmNetworkAdapterAsync(SelectedVm.Name, SelectedVmNetworkAdapter.Name, token);
            AddNotification($"Netzwerkkarte '{GetAdapterDisplayName(SelectedVmNetworkAdapter)}' von '{SelectedVm.Name}' getrennt.", "Warning");
        });
        await RefreshVmStatusByNameAsync(SelectedVm.Name);
    }

    private async Task ConnectAdapterToSwitchByKeyAsync(string? adapterSwitchKey)
    {
        if (SelectedVm is null || string.IsNullOrWhiteSpace(adapterSwitchKey))
        {
            return;
        }

        var separatorIndex = adapterSwitchKey.IndexOf("|||", StringComparison.Ordinal);
        if (separatorIndex <= 0 || separatorIndex >= adapterSwitchKey.Length - 3)
        {
            return;
        }

        var adapterName = adapterSwitchKey[..separatorIndex].Trim();
        var switchName = adapterSwitchKey[(separatorIndex + 3)..].Trim();
        if (string.IsNullOrWhiteSpace(adapterName) || string.IsNullOrWhiteSpace(switchName))
        {
            return;
        }

        var targetAdapter = AvailableVmNetworkAdapters.FirstOrDefault(item => string.Equals(item.Name, adapterName, StringComparison.OrdinalIgnoreCase));
        var targetSwitch = AvailableSwitches.FirstOrDefault(item => string.Equals(item.Name, switchName, StringComparison.OrdinalIgnoreCase));
        if (targetAdapter is null || targetSwitch is null)
        {
            return;
        }

        SelectedVmNetworkAdapter = targetAdapter;
        SelectedSwitch = targetSwitch;
        await ConnectSelectedSwitchAsync();
    }

    private async Task DisconnectAdapterByNameAsync(string? adapterName)
    {
        if (SelectedVm is null || string.IsNullOrWhiteSpace(adapterName))
        {
            return;
        }

        var targetAdapter = AvailableVmNetworkAdapters.FirstOrDefault(item => string.Equals(item.Name, adapterName, StringComparison.OrdinalIgnoreCase));
        if (targetAdapter is null)
        {
            return;
        }

        SelectedVmNetworkAdapter = targetAdapter;
        await DisconnectSwitchAsync();
    }

    private bool ShouldAutoRestartHnsAfterConnect(string connectedSwitch)
    {
        if (HnsAutoRestartAfterAnyConnect)
        {
            return true;
        }

        return HnsAutoRestartAfterDefaultSwitch
               && string.Equals(connectedSwitch, DefaultSwitchName, StringComparison.OrdinalIgnoreCase);
    }

    private async Task StartDefaultVmAsync()
    {
        var targetVm = AvailableVms.FirstOrDefault(vm => string.Equals(vm.Name, DefaultVmName, StringComparison.OrdinalIgnoreCase))?.Name
                       ?? SelectedVm?.Name
                       ?? AvailableVms.FirstOrDefault()?.Name;
        if (string.IsNullOrWhiteSpace(targetVm))
        {
            AddNotification("Keine VM zum Starten gefunden.", "Error");
            return;
        }

        await ExecuteBusyActionAsync("Default VM wird gestartet...", async token =>
        {
            await _hyperVService.StartVmAsync(targetVm, token);
            AddNotification($"'{targetVm}' gestartet.", "Success");

            if (UiOpenConsoleAfterVmStart)
            {
                await OpenVmConsoleAfterStartAsync(targetVm, token);
                AddNotification($"Konsole für '{targetVm}' geöffnet.", "Info");
            }
        });
        await RefreshVmStatusAsync();
    }

    private async Task StopDefaultVmAsync()
    {
        var targetVm = AvailableVms.FirstOrDefault(vm => string.Equals(vm.Name, DefaultVmName, StringComparison.OrdinalIgnoreCase))?.Name
                       ?? SelectedVm?.Name
                       ?? AvailableVms.FirstOrDefault()?.Name;
        if (string.IsNullOrWhiteSpace(targetVm))
        {
            AddNotification("Keine VM zum Stoppen gefunden.", "Error");
            return;
        }

        await ExecuteBusyActionAsync("Default VM wird gestoppt...", async token =>
        {
            await _hyperVService.StopVmGracefulAsync(targetVm, token);
            AddNotification($"'{targetVm}' gestoppt.", "Success");
        });
        await RefreshVmStatusAsync();
    }

    private async Task RefreshVmStatusAsync()
    {
        if (SelectedVm is null)
        {
            return;
        }

        var gateAcquired = false;

        try
        {
            gateAcquired = await _vmStatusRefreshGate.WaitAsync(TimeSpan.FromSeconds(2));
            if (!gateAcquired)
            {
                return;
            }

            var targetVmName = SelectedVm.Name;

            await ExecuteBusyActionAsync("VM-Status wird aktualisiert...", async token =>
            {
                var vmInfo = await _hyperVService.GetVmAsync(targetVmName, token);
                if (vmInfo is not null)
                {
                    UpdateSingleVmRuntimeState(vmInfo);
                }

                SelectedVmState = vmInfo?.State ?? "Unbekannt";
                SelectedVmCurrentSwitch = NormalizeSwitchDisplayName(vmInfo?.CurrentSwitchName);
                NotifyTrayStateChanged();
                StatusText = vmInfo is null ? "VM nicht gefunden" : $"{vmInfo.Name}: {vmInfo.State}";
            }, showNotificationOnErrorOnly: true);

            await EnsureSelectedVmNetworkSelectionAsync(showNotificationOnMissingSwitch: false);
        }
        finally
        {
            if (gateAcquired)
            {
                _vmStatusRefreshGate.Release();
            }
        }
    }

    private void UpdateVmRuntimeStates(IReadOnlyList<HyperVVmInfo> runtimeVms)
    {
        if (runtimeVms.Count == 0 || AvailableVms.Count == 0)
        {
            return;
        }

        var labelsByName = AvailableVms
            .GroupBy(vm => vm.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Label, StringComparer.OrdinalIgnoreCase);

        var trayAdapterByName = AvailableVms
            .GroupBy(vm => vm.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().TrayAdapterName, StringComparer.OrdinalIgnoreCase);

        var vmIdByName = AvailableVms
            .GroupBy(vm => vm.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().VmId, StringComparer.OrdinalIgnoreCase);

        var sessionEditByName = AvailableVms
            .GroupBy(vm => vm.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().OpenConsoleWithSessionEdit, StringComparer.OrdinalIgnoreCase);

        var monitorStateByName = AvailableVms
            .GroupBy(vm => vm.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().MonitorStateText, StringComparer.OrdinalIgnoreCase);

        var monitorCpuByName = AvailableVms
            .GroupBy(vm => vm.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().MonitorCpuText, StringComparer.OrdinalIgnoreCase);

        var monitorRamByName = AvailableVms
            .GroupBy(vm => vm.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().MonitorRamText, StringComparer.OrdinalIgnoreCase);

        var selectedName = SelectedVm?.Name;
        var defaultName = DefaultVmName;

        var rebuilt = runtimeVms
            .OrderBy(vm => vm.Name, StringComparer.OrdinalIgnoreCase)
            .Select(vm => new VmDefinition
            {
                Name = vm.Name,
                VmId = string.IsNullOrWhiteSpace(vm.VmId)
                    ? (vmIdByName.TryGetValue(vm.Name, out var existingVmId) ? existingVmId : string.Empty)
                    : vm.VmId,
                Label = labelsByName.TryGetValue(vm.Name, out var label) && !string.IsNullOrWhiteSpace(label) ? label : vm.Name,
                RuntimeState = vm.State,
                RuntimeSwitchName = NormalizeSwitchDisplayName(vm.CurrentSwitchName),
                HasMountedIso = vm.HasMountedIso,
                MountedIsoPath = vm.MountedIsoPath,
                TrayAdapterName = trayAdapterByName.TryGetValue(vm.Name, out var trayAdapter) ? trayAdapter : string.Empty,
                OpenConsoleWithSessionEdit = sessionEditByName.TryGetValue(vm.Name, out var openWithSessionEdit) && openWithSessionEdit,
                MonitorStateText = monitorStateByName.TryGetValue(vm.Name, out var monitorState) && !string.IsNullOrWhiteSpace(monitorState)
                    ? monitorState
                    : "Guest nicht erreichbar",
                MonitorCpuText = monitorCpuByName.TryGetValue(vm.Name, out var monitorCpu) && !string.IsNullOrWhiteSpace(monitorCpu)
                    ? monitorCpu
                    : "CPU -",
                MonitorRamText = monitorRamByName.TryGetValue(vm.Name, out var monitorRam) && !string.IsNullOrWhiteSpace(monitorRam)
                    ? monitorRam
                    : "RAM -"
            })
            .ToList();

        AvailableVms.Clear();
        foreach (var vm in rebuilt)
        {
            AvailableVms.Add(vm);
        }

        SetSelectedVmInternal(AvailableVms.FirstOrDefault(vm => string.Equals(vm.Name, selectedName, StringComparison.OrdinalIgnoreCase))
                      ?? AvailableVms.FirstOrDefault());
        SelectedVmForConfig = SelectedVm;
        SelectedDefaultVmForConfig = AvailableVms.FirstOrDefault(vm => string.Equals(vm.Name, defaultName, StringComparison.OrdinalIgnoreCase))
                                   ?? SelectedVm;

        if (SelectedVm is null)
        {
            SelectedVmState = "Unbekannt";
            SelectedVmCurrentSwitch = NotConnectedSwitchDisplay;
        }
        else
        {
            SelectedVmState = string.IsNullOrWhiteSpace(SelectedVm.RuntimeState) ? "Unbekannt" : SelectedVm.RuntimeState;
            SelectedVmCurrentSwitch = NormalizeSwitchDisplayName(SelectedVm.RuntimeSwitchName);
        }

        NotifyTrayStateChanged();
    }

    private void UpdateSingleVmRuntimeState(HyperVVmInfo runtimeVm)
    {
        if (runtimeVm is null || string.IsNullOrWhiteSpace(runtimeVm.Name))
        {
            return;
        }

        var existing = AvailableVms.FirstOrDefault(vm =>
            string.Equals(vm.Name, runtimeVm.Name, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(runtimeVm.VmId))
        {
            existing.VmId = runtimeVm.VmId;
        }

        existing.RuntimeState = runtimeVm.State;
        existing.RuntimeSwitchName = NormalizeSwitchDisplayName(runtimeVm.CurrentSwitchName);
        existing.HasMountedIso = runtimeVm.HasMountedIso;
        existing.MountedIsoPath = runtimeVm.MountedIsoPath;
    }

    private async Task LoadCheckpointsAsync(bool showSuccessNotification = true)
    {
        if (SelectedVm is null)
        {
            return;
        }

        var vmName = SelectedVm.Name;
        LogHostDebug("host.checkpoints.load.begin VmName={VmName}", vmName);

        try
        {
            var checkpoints = await _hyperVService.GetCheckpointsAsync(vmName, _lifetimeCancellation.Token);
            ApplyCheckpointDescriptionOverrides(vmName, checkpoints);

            if (SelectedVm is null
                || !string.Equals(SelectedVm.Name, vmName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ApplyCheckpointSnapshotToUi(vmName, checkpoints, showSuccessNotification);
            UpdateStartupReadCache(checkpointVmName: vmName, vmCheckpoints: checkpoints);
            LogHostDebug("host.checkpoints.load.ok VmName={VmName}; Count={Count}", vmName, checkpoints.Count);
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Warning(ex, "Checkpoint laden fehlgeschlagen (Berechtigung) für VM {VmName}", vmName);
            AddNotification(ex.Message, "Warning");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Checkpoint laden fehlgeschlagen für VM {VmName}", vmName);
            AddNotification($"Fehler beim Laden der Checkpoints: {ex.Message}", "Error");
            LogHostDebug("host.checkpoints.load.failed VmName={VmName}; Message={Message}", vmName, ex.Message);
        }
    }

    private bool TryApplyCheckpointCacheForVm(string vmName)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            return false;
        }

        if (!TryReadStartupReadCache(out var snapshot))
        {
            return false;
        }

        var cacheEntry = snapshot.VmCheckpoints.FirstOrDefault(entry =>
            string.Equals(entry.VmName, vmName, StringComparison.OrdinalIgnoreCase));
        if (cacheEntry is null)
        {
            return false;
        }

        if (DateTimeOffset.UtcNow - cacheEntry.CachedAtUtc > StartupReadCacheMaxAge)
        {
            return false;
        }

        ApplyCheckpointSnapshotToUi(vmName, cacheEntry.Checkpoints, showSuccessNotification: false);
        return true;
    }

    private void ApplyCheckpointSnapshotToUi(string vmName, IReadOnlyList<HyperVCheckpointInfo> checkpoints, bool showSuccessNotification)
    {
        if (SelectedVm is null || !string.Equals(SelectedVm.Name, vmName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var ordered = checkpoints
            .OrderByDescending(item => item.Created)
            .ThenByDescending(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        AvailableCheckpoints.Clear();
        foreach (var checkpoint in ordered)
        {
            AvailableCheckpoints.Add(checkpoint);
        }

        RebuildCheckpointTree(ordered);

        var newestCheckpoint = ordered.FirstOrDefault();
        if (newestCheckpoint is null)
        {
            SelectedCheckpointNode = null;
            SelectedCheckpoint = null;
        }
        else
        {
            SelectedCheckpointNode = FindCheckpointNodeById(newestCheckpoint.Id);
            SelectedCheckpoint = newestCheckpoint;
        }

        if (showSuccessNotification)
        {
            AddNotification($"{AvailableCheckpoints.Count} Checkpoint(s) für '{vmName}' geladen.", "Info");
        }
    }

    private async Task CreateCheckpointAsync()
    {
        if (SelectedVm is null)
        {
            return;
        }

        var checkpointName = string.IsNullOrWhiteSpace(NewCheckpointName)
            ? $"checkpoint-{DateTime.Now:yyyyMMdd-HHmmss}"
            : NewCheckpointName.Trim();
        var checkpointDescription = (NewCheckpointDescription ?? string.Empty).Trim();
        var vmName = SelectedVm.Name;
        var createStartedUtc = DateTimeOffset.UtcNow;

        await ExecuteBusyActionAsync("Checkpoint wird erstellt...", async token =>
        {
            await _hyperVService.CreateCheckpointAsync(
                vmName,
                checkpointName,
                string.IsNullOrWhiteSpace(checkpointDescription) ? null : checkpointDescription,
                token);

            AddNotification($"Checkpoint '{checkpointName}' für '{vmName}' erstellt.", "Success");
        });

        NewCheckpointName = string.Empty;
        NewCheckpointDescription = string.Empty;
        await LoadCheckpointsAsync();

        if (!string.IsNullOrWhiteSpace(checkpointDescription))
        {
            TryApplyCheckpointDescriptionFallback(vmName, checkpointName, checkpointDescription, createStartedUtc);
        }
    }

    private void ApplyCheckpointDescriptionOverrides(string vmName, IReadOnlyList<HyperVCheckpointInfo> checkpoints)
    {
        if (checkpoints.Count == 0)
        {
            return;
        }

        foreach (var checkpoint in checkpoints)
        {
            if (!string.IsNullOrWhiteSpace(checkpoint.Description))
            {
                continue;
            }

            var key = BuildCheckpointDescriptionOverrideKey(vmName, checkpoint);
            if (_checkpointDescriptionOverridesByKey.TryGetValue(key, out var description)
                && !string.IsNullOrWhiteSpace(description))
            {
                checkpoint.Description = description;
            }
        }
    }

    private void TryApplyCheckpointDescriptionFallback(string vmName, string checkpointName, string description, DateTimeOffset createdAfterUtc)
    {
        if (string.IsNullOrWhiteSpace(vmName)
            || string.IsNullOrWhiteSpace(checkpointName)
            || string.IsNullOrWhiteSpace(description)
            || AvailableCheckpoints.Count == 0)
        {
            return;
        }

        var candidate = AvailableCheckpoints
            .Where(item => string.Equals(item.Name, checkpointName, StringComparison.Ordinal))
            .Where(item => item.Created == default || item.Created >= createdAfterUtc.AddMinutes(-2).LocalDateTime)
            .OrderByDescending(item => item.Created)
            .FirstOrDefault();

        if (candidate is null)
        {
            return;
        }

        var key = BuildCheckpointDescriptionOverrideKey(vmName, candidate);
        var shouldPersistOverride = !_checkpointDescriptionOverridesByKey.TryGetValue(key, out var existingDescription)
            || !string.Equals(existingDescription, description, StringComparison.Ordinal);
        _checkpointDescriptionOverridesByKey[key] = description;

        if (shouldPersistOverride)
        {
            PersistCheckpointDescriptionOverrides();
        }

        if (string.IsNullOrWhiteSpace(candidate.Description))
        {
            candidate.Description = description;
        }

        RebuildCheckpointTree(AvailableCheckpoints.ToList());
        SelectedCheckpointNode = FindCheckpointNodeById(candidate.Id);
        SelectedCheckpoint = candidate;
    }

    private static string BuildCheckpointDescriptionOverrideKey(string vmName, HyperVCheckpointInfo checkpoint)
    {
        var normalizedVm = (vmName ?? string.Empty).Trim();
        var checkpointId = (checkpoint.Id ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(checkpointId))
        {
            return normalizedVm + "|id:" + checkpointId;
        }

        var name = (checkpoint.Name ?? string.Empty).Trim();
        var created = checkpoint.Created == default ? string.Empty : checkpoint.Created.ToString("o");
        return normalizedVm + "|name:" + name + "|created:" + created;
    }

    private void LoadCheckpointDescriptionOverrides(HyperToolConfig config)
    {
        _checkpointDescriptionOverridesByKey.Clear();

        var entries = config.Checkpoints?.DescriptionOverrides;
        if (entries is null || entries.Count == 0)
        {
            return;
        }

        foreach (var entry in entries)
        {
            if (entry is null)
            {
                continue;
            }

            var key = (entry.Key ?? string.Empty).Trim();
            var description = (entry.Description ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(description))
            {
                continue;
            }

            _checkpointDescriptionOverridesByKey[key] = description;
        }
    }

    private static List<CheckpointDescriptionOverrideEntry> BuildCheckpointDescriptionOverrideEntries(IDictionary<string, string> overridesByKey)
    {
        return overridesByKey
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key)
                           && !string.IsNullOrWhiteSpace(pair.Value))
            .Select(pair => new CheckpointDescriptionOverrideEntry
            {
                Key = pair.Key.Trim(),
                Description = pair.Value.Trim()
            })
            .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void PersistCheckpointDescriptionOverrides()
    {
        try
        {
            var configResult = _configService.LoadOrCreate(_configPath);
            configResult.Config.Checkpoints ??= new CheckpointSettings();
            configResult.Config.Checkpoints.DescriptionOverrides = BuildCheckpointDescriptionOverrideEntries(_checkpointDescriptionOverridesByKey);

            if (!_configService.TrySave(_configPath, configResult.Config, out var errorMessage))
            {
                AddNotification($"Checkpoint-Beschreibungen konnten nicht gespeichert werden: {errorMessage}", "Warning");
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Checkpoint-Beschreibungen konnten nicht gespeichert werden.");
            AddNotification("Checkpoint-Beschreibungen konnten nicht gespeichert werden.", "Warning");
        }
    }

    private async Task ApplyCheckpointAsync()
    {
        if (SelectedVm is null || SelectedCheckpoint is null)
        {
            return;
        }

        await ExecuteBusyActionAsync("Checkpoint wird wiederhergestellt...", async token =>
        {
            await _hyperVService.ApplyCheckpointAsync(SelectedVm.Name, SelectedCheckpoint.Name, SelectedCheckpoint.Id, token);
            AddNotification($"Checkpoint '{SelectedCheckpoint.Name}' auf '{SelectedVm.Name}' wiederhergestellt.", "Warning");
        });

        await RefreshVmStatusAsync();
        await LoadCheckpointsAsync();
    }

    private async Task DeleteCheckpointAsync()
    {
        if (SelectedVm is null || SelectedCheckpoint is null)
        {
            return;
        }

        var checkpointName = SelectedCheckpoint.Name;
        var checkpointId = SelectedCheckpoint.Id;
        await ExecuteBusyActionAsync("Checkpoint wird gelöscht...", async token =>
        {
            await _hyperVService.RemoveCheckpointAsync(SelectedVm.Name, checkpointName, checkpointId, token);
            AddNotification($"Checkpoint '{checkpointName}' von '{SelectedVm.Name}' gelöscht.", "Warning");
        });

        await LoadCheckpointsAsync();
    }

    private void RebuildCheckpointTree(IReadOnlyList<HyperVCheckpointInfo> checkpoints)
    {
        AvailableCheckpointTree.Clear();
        if (checkpoints.Count == 0)
        {
            return;
        }

        var latestId = checkpoints
            .OrderByDescending(item => item.Created)
            .ThenByDescending(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(item => item.Id)
            .FirstOrDefault() ?? string.Empty;

        var nodesById = new Dictionary<string, HyperVCheckpointTreeItem>(StringComparer.OrdinalIgnoreCase);
        var allNodes = checkpoints
            .Select(checkpoint => new HyperVCheckpointTreeItem
            {
                Checkpoint = checkpoint,
                IsLatest = !string.IsNullOrWhiteSpace(checkpoint.Id)
                           && string.Equals(checkpoint.Id, latestId, StringComparison.OrdinalIgnoreCase)
            })
            .ToList();

        foreach (var node in allNodes)
        {
            if (!string.IsNullOrWhiteSpace(node.Checkpoint.Id)
                && !nodesById.ContainsKey(node.Checkpoint.Id))
            {
                nodesById.Add(node.Checkpoint.Id, node);
            }
        }

        var rootNodes = new List<HyperVCheckpointTreeItem>();
        foreach (var node in allNodes)
        {
            var parentId = node.Checkpoint.ParentId;
            if (!string.IsNullOrWhiteSpace(parentId)
                && nodesById.TryGetValue(parentId, out var parentNode)
                && !ReferenceEquals(parentNode, node))
            {
                parentNode.Children.Add(node);
            }
            else
            {
                rootNodes.Add(node);
            }
        }

        foreach (var root in rootNodes
                     .OrderBy(item => item.Created)
                     .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            SortCheckpointTreeRecursively(root);
            AvailableCheckpointTree.Add(root);
        }
    }

    private static void SortCheckpointTreeRecursively(HyperVCheckpointTreeItem node)
    {
        if (node.Children.Count == 0)
        {
            return;
        }

        var orderedChildren = node.Children
            .OrderBy(item => item.Created)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        node.Children.Clear();
        foreach (var child in orderedChildren)
        {
            SortCheckpointTreeRecursively(child);
            node.Children.Add(child);
        }
    }

    private HyperVCheckpointTreeItem? FindCheckpointNodeById(string checkpointId)
    {
        if (string.IsNullOrWhiteSpace(checkpointId))
        {
            return null;
        }

        foreach (var root in AvailableCheckpointTree)
        {
            var found = FindCheckpointNodeByIdRecursive(root, checkpointId);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static HyperVCheckpointTreeItem? FindCheckpointNodeByIdRecursive(HyperVCheckpointTreeItem node, string checkpointId)
    {
        if (string.Equals(node.Checkpoint.Id, checkpointId, StringComparison.OrdinalIgnoreCase))
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            var found = FindCheckpointNodeByIdRecursive(child, checkpointId);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private void AddVm()
    {
        var vmName = NewVmName.Trim();
        if (string.IsNullOrWhiteSpace(vmName))
        {
            AddNotification("VM-Name darf nicht leer sein.", "Error");
            return;
        }

        if (AvailableVms.Any(vm => string.Equals(vm.Name, vmName, StringComparison.OrdinalIgnoreCase)))
        {
            AddNotification("VM existiert bereits in der Konfiguration.", "Warning");
            return;
        }

        var vmLabel = string.IsNullOrWhiteSpace(NewVmLabel) ? vmName : NewVmLabel.Trim();
        var vm = new VmDefinition
        {
            Name = vmName,
            Label = vmLabel
        };

        AvailableVms.Add(vm);
        SelectedVmForConfig = vm;
        SelectedDefaultVmForConfig ??= vm;

        NewVmName = string.Empty;
        NewVmLabel = string.Empty;
        MarkConfigDirty();
        AddNotification($"VM '{vmName}' zur Konfiguration hinzugefügt.", "Success");
    }

    private void RemoveSelectedVm()
    {
        if (SelectedVmForConfig is null)
        {
            AddNotification("Keine VM zum Entfernen ausgewählt.", "Warning");
            return;
        }

        RemoveVmFromConfiguration(SelectedVmForConfig, showNotification: true);
    }

    public async Task<bool> RemoveVmByNameAsync(string? vmName)
    {
        var resolvedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(resolvedVmName))
        {
            AddNotification("VM entfernen abgebrochen: VM-Name fehlt.", "Warning");
            return false;
        }

        var removedFromHyperV = false;
        await ExecuteBusyActionAsync($"VM '{resolvedVmName}' wird aus Hyper-V entfernt...", async token =>
        {
            await _hyperVService.RemoveVmAsync(resolvedVmName, token);
            removedFromHyperV = true;
            AddNotification($"VM '{resolvedVmName}' aus Hyper-V entfernt.", "Success");
        }, showNotificationOnErrorOnly: true);

        if (!removedFromHyperV)
        {
            return false;
        }

        var vmInConfig = AvailableVms.FirstOrDefault(item => string.Equals(item.Name, resolvedVmName, StringComparison.OrdinalIgnoreCase));
        if (vmInConfig is not null)
        {
            RemoveVmFromConfiguration(vmInConfig, showNotification: false);
        }

        await LoadVmsFromHyperVAsync();
        await RefreshVmStatusAsync();
        NotifyTrayStateChanged();
        return true;
    }

    private void RemoveVmFromConfiguration(VmDefinition vmToRemove, bool showNotification)
    {
        if (vmToRemove is null)
        {
            return;
        }

        AvailableVms.Remove(vmToRemove);

        if (SelectedVm == vmToRemove)
        {
            SelectedVm = AvailableVms.FirstOrDefault();
        }

        if (SelectedDefaultVmForConfig == vmToRemove)
        {
            SelectedDefaultVmForConfig = AvailableVms.FirstOrDefault();
            DefaultVmName = SelectedDefaultVmForConfig?.Name ?? string.Empty;
        }

        SelectedVmForConfig = AvailableVms.FirstOrDefault();
        MarkConfigDirty();

        if (showNotification)
        {
            AddNotification($"VM '{vmToRemove.Name}' aus Konfiguration entfernt.", "Warning");
        }
    }

    private void SetDefaultVmFromSelection()
    {
        var targetVm = SelectedVmForConfig ?? SelectedDefaultVmForConfig;
        if (targetVm is null)
        {
            AddNotification("Keine Default-VM ausgewählt.", "Warning");
            return;
        }

        DefaultVmName = targetVm.Name;
        SelectedDefaultVmForConfig = targetVm;
        MarkConfigDirty();
        AddNotification($"Default VM gesetzt: '{DefaultVmName}'.", "Info");
    }

    private async Task LoadVmAdaptersForConfigAsync(VmDefinition? vm)
    {
        AvailableVmTrayAdapterOptions.Clear();
        AvailableVmAdaptersForRename.Clear();
        SelectedVmTrayAdapterOption = null;
        SelectedVmAdapterForRename = null;
        NewVmAdapterName = string.Empty;

        if (vm is null || string.IsNullOrWhiteSpace(vm.Name))
        {
            return;
        }

        try
        {
            var adapters = await _hyperVService.GetVmNetworkAdaptersAsync(vm.Name, _lifetimeCancellation.Token);

            if (SelectedVmForConfig is null || !string.Equals(SelectedVmForConfig.Name, vm.Name, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var orderedAdapters = adapters
                .OrderBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var option in BuildTrayAdapterOptions(orderedAdapters))
            {
                AvailableVmTrayAdapterOptions.Add(option);
            }

            foreach (var adapter in orderedAdapters)
            {
                AvailableVmAdaptersForRename.Add(adapter);
            }

            var initialTrayAdapterOption = AvailableVmTrayAdapterOptions.FirstOrDefault(option =>
                                               string.Equals(option.AdapterName, vm.TrayAdapterName, StringComparison.OrdinalIgnoreCase))
                                           ?? AvailableVmTrayAdapterOptions.FirstOrDefault();

            var initialAdapterForRename = AvailableVmAdaptersForRename.FirstOrDefault(option =>
                string.Equals(option.Name, vm.TrayAdapterName, StringComparison.OrdinalIgnoreCase))
                ?? AvailableVmAdaptersForRename.FirstOrDefault();

            _configChangeSuppressionDepth++;
            try
            {
                SelectedVmTrayAdapterOption = initialTrayAdapterOption;
                SelectedVmAdapterForRename = initialAdapterForRename;
            }
            finally
            {
                _configChangeSuppressionDepth--;
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Adapterliste für Config-VM {VmName} konnte nicht geladen werden.", vm.Name);
        }

        UpdateVmAdapterRenameValidationState();
        RenameVmAdapterCommand.NotifyCanExecuteChanged();
    }

    private bool CanExecuteRenameVmAdapter() => !IsBusy && string.IsNullOrWhiteSpace(ValidateVmAdapterRenameInput());

    private void UpdateVmAdapterRenameValidationState()
    {
        VmAdapterRenameValidationMessage = ValidateVmAdapterRenameInput();
    }

    private string ValidateVmAdapterRenameInput()
    {
        if (SelectedVmForConfig is null)
        {
            return "";
        }

        if (SelectedVmAdapterForRename is null)
        {
            return "Bitte zuerst einen Adapter auswählen.";
        }

        var oldName = SelectedVmAdapterForRename.Name?.Trim() ?? string.Empty;
        var newName = NewVmAdapterName?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(newName))
        {
            return "Neuer Adaptername darf nicht leer sein.";
        }

        if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
        {
            return "Neuer Name ist identisch mit dem aktuellen Namen.";
        }

        if (newName.IndexOfAny(VmAdapterInvalidNameChars) >= 0)
        {
            return "Der Name enthält ungültige Zeichen: \\ / : * ? \" < > |";
        }

        if (AvailableVmAdaptersForRename.Any(adapter =>
                !string.Equals(adapter.Name, oldName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(adapter.Name, newName, StringComparison.OrdinalIgnoreCase)))
        {
            return "Ein Adapter mit diesem Namen existiert bereits auf der VM.";
        }

        return "";
    }

    private static IReadOnlyList<VmTrayAdapterOption> BuildTrayAdapterOptions(IReadOnlyList<HyperVVmNetworkAdapterInfo> adapters)
    {
        var options = new List<VmTrayAdapterOption>
        {
            new()
            {
                AdapterName = string.Empty,
                DisplayName = "Alle Adapter (Standard)"
            }
        };

        options.AddRange(adapters.Select(adapter => new VmTrayAdapterOption
        {
            AdapterName = adapter.Name,
            DisplayName = adapter.DisplayName
        }));

        return options;
    }

    private async Task RenameVmAdapterAsync()
    {
        if (SelectedVmForConfig is null || SelectedVmAdapterForRename is null)
        {
            return;
        }

        var validationMessage = ValidateVmAdapterRenameInput();
        if (!string.IsNullOrWhiteSpace(validationMessage))
        {
            AddNotification($"Adapter umbenennen abgebrochen: {validationMessage}", "Warning");
            return;
        }

        var vmName = SelectedVmForConfig.Name;
        var oldName = SelectedVmAdapterForRename.Name?.Trim() ?? string.Empty;
        var newName = NewVmAdapterName?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        await ExecuteBusyActionAsync($"Adapter '{oldName}' wird umbenannt...", async token =>
        {
            await _hyperVService.RenameVmNetworkAdapterAsync(vmName, oldName, newName, token);

            if (string.Equals(SelectedVmForConfig.TrayAdapterName, oldName, StringComparison.OrdinalIgnoreCase))
            {
                SelectedVmForConfig.TrayAdapterName = newName;
            }

            var liveVm = AvailableVms.FirstOrDefault(vm => string.Equals(vm.Name, vmName, StringComparison.OrdinalIgnoreCase));
            if (liveVm is not null && string.Equals(liveVm.TrayAdapterName, oldName, StringComparison.OrdinalIgnoreCase))
            {
                liveVm.TrayAdapterName = newName;
            }

            AddNotification($"VM-Adapter '{oldName}' wurde in '{newName}' umbenannt.", "Success");
        });

        NewVmAdapterName = string.Empty;
        await LoadVmAdaptersForConfigAsync(SelectedVmForConfig);
        await RefreshVmStatusAsync();
        NotifyTrayStateChanged();
    }

    public async Task CreateVmSwitchAsync(string switchName, string switchType, string? netAdapterName, bool allowManagementOs)
    {
        var normalizedName = (switchName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            AddNotification("Switch erstellen abgebrochen: Name fehlt.", "Warning");
            return;
        }

        await ExecuteBusyActionAsync($"Switch '{normalizedName}' wird erstellt...", async token =>
        {
            await _hyperVService.CreateVmSwitchAsync(normalizedName, switchType, netAdapterName, allowManagementOs, token);
            AddNotification($"Switch '{normalizedName}' wurde erstellt.", "Success");
        });

        await RefreshSwitchesAsync();
        await RefreshVmStatusAsync();
    }

    public async Task EditVmSwitchAsync(string currentSwitchName, string newSwitchName, string switchType, string? netAdapterName, bool allowManagementOs)
    {
        var normalizedCurrent = (currentSwitchName ?? string.Empty).Trim();
        var normalizedNew = (newSwitchName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedCurrent) || string.IsNullOrWhiteSpace(normalizedNew))
        {
            AddNotification("Switch bearbeiten abgebrochen: Name fehlt.", "Warning");
            return;
        }

        await ExecuteBusyActionAsync($"Switch '{normalizedCurrent}' wird aktualisiert...", async token =>
        {
            await _hyperVService.UpdateVmSwitchAsync(normalizedCurrent, normalizedNew, switchType, netAdapterName, allowManagementOs, token);
            AddNotification($"Switch '{normalizedCurrent}' wurde aktualisiert.", "Success");
        });

        await RefreshSwitchesAsync();
        await RefreshVmStatusAsync();
    }

    public async Task RemoveVmSwitchAsync(string switchName, bool force)
    {
        var normalizedName = (switchName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            AddNotification("Switch löschen abgebrochen: Name fehlt.", "Warning");
            return;
        }

        await ExecuteBusyActionAsync($"Switch '{normalizedName}' wird gelöscht...", async token =>
        {
            await _hyperVService.RemoveVmSwitchAsync(normalizedName, force, token);
            AddNotification($"Switch '{normalizedName}' wurde gelöscht.", "Success");
        });

        await RefreshSwitchesAsync();
        await RefreshVmStatusAsync();
    }

    public async Task AddVmNetworkAdapterToSelectedVmAsync(string adapterName, string? switchName)
    {
        if (SelectedVm is null)
        {
            AddNotification("Bitte zuerst eine VM auswählen.", "Warning");
            return;
        }

        var normalizedAdapter = (adapterName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedAdapter))
        {
            AddNotification("Adapter anlegen abgebrochen: Name fehlt.", "Warning");
            return;
        }

        if (AvailableVmNetworkAdapters.Any(item => string.Equals(item.Name, normalizedAdapter, StringComparison.OrdinalIgnoreCase)))
        {
            AddNotification($"Adapter '{normalizedAdapter}' existiert bereits auf der VM.", "Warning");
            return;
        }

        await ExecuteBusyActionAsync($"Adapter '{normalizedAdapter}' wird erstellt...", async token =>
        {
            await _hyperVService.AddVmNetworkAdapterAsync(SelectedVm.Name, normalizedAdapter, switchName, token);
            AddNotification($"Adapter '{normalizedAdapter}' wurde erstellt.", "Success");
        });

        await RefreshVmStatusAsync();
        await EnsureSelectedVmNetworkSelectionAsync(showNotificationOnMissingSwitch: false);
        await LoadVmAdaptersForConfigAsync(SelectedVmForConfig ?? SelectedVm);
    }

    public async Task EditVmNetworkAdapterOnSelectedVmAsync(string currentAdapterName, string? newAdapterName, string? targetSwitchName, bool disconnect)
    {
        if (SelectedVm is null)
        {
            AddNotification("Bitte zuerst eine VM auswählen.", "Warning");
            return;
        }

        var currentName = (currentAdapterName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(currentName))
        {
            AddNotification("Adapter bearbeiten abgebrochen: Name fehlt.", "Warning");
            return;
        }

        var renameTarget = (newAdapterName ?? string.Empty).Trim();

        await ExecuteBusyActionAsync($"Adapter '{currentName}' wird aktualisiert...", async token =>
        {
            if (!string.IsNullOrWhiteSpace(renameTarget)
                && !string.Equals(currentName, renameTarget, StringComparison.OrdinalIgnoreCase))
            {
                await _hyperVService.RenameVmNetworkAdapterAsync(SelectedVm.Name, currentName, renameTarget, token);
                currentName = renameTarget;
            }

            if (disconnect)
            {
                await _hyperVService.DisconnectVmNetworkAdapterAsync(SelectedVm.Name, currentName, token);
            }
            else if (!string.IsNullOrWhiteSpace(targetSwitchName))
            {
                await _hyperVService.ConnectVmNetworkAdapterAsync(SelectedVm.Name, targetSwitchName.Trim(), currentName, token);

                if (ShouldAutoRestartHnsAfterConnect(targetSwitchName.Trim()))
                {
                    var hnsResult = await _hnsService.RestartHnsElevatedAsync(token);
                    AddNotification(
                        hnsResult.Success ? hnsResult.Message : $"HNS Neustart fehlgeschlagen: {hnsResult.Message}",
                        hnsResult.Success ? "Success" : "Error");
                }
            }

            AddNotification($"Adapter '{currentName}' wurde aktualisiert.", "Success");
        });

        await RefreshVmStatusAsync();
        await EnsureSelectedVmNetworkSelectionAsync(showNotificationOnMissingSwitch: false);
        await LoadVmAdaptersForConfigAsync(SelectedVmForConfig ?? SelectedVm);
    }

    public async Task RemoveVmNetworkAdapterFromSelectedVmAsync(string adapterName)
    {
        if (SelectedVm is null)
        {
            AddNotification("Bitte zuerst eine VM auswählen.", "Warning");
            return;
        }

        var normalizedAdapter = (adapterName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedAdapter))
        {
            AddNotification("Adapter löschen abgebrochen: Name fehlt.", "Warning");
            return;
        }

        await ExecuteBusyActionAsync($"Adapter '{normalizedAdapter}' wird gelöscht...", async token =>
        {
            await _hyperVService.RemoveVmNetworkAdapterAsync(SelectedVm.Name, normalizedAdapter, token);
            AddNotification($"Adapter '{normalizedAdapter}' wurde gelöscht.", "Success");
        });

        await RefreshVmStatusAsync();
        await EnsureSelectedVmNetworkSelectionAsync(showNotificationOnMissingSwitch: false);
        await LoadVmAdaptersForConfigAsync(SelectedVmForConfig ?? SelectedVm);
    }

    private async Task SaveConfigAsync()
    {
        await ExecuteBusyActionAsync("Konfiguration wird gespeichert...", _ =>
        {
            var existingConfig = _configService.LoadOrCreate(_configPath).Config;

            var config = new HyperToolConfig
            {
                LastSeenHostToolVersion = existingConfig.LastSeenHostToolVersion,
                LastSeenHostWhatsNewNoticeVersion = existingConfig.LastSeenHostWhatsNewNoticeVersion,
                DefaultVmName = DefaultVmName,
                LastSelectedVmName = SelectedVm?.Name ?? LastSelectedVmName,
                Vms = AvailableVms
                    .Select(vm => new VmDefinition
                    {
                        Name = vm.Name,
                        Label = string.IsNullOrWhiteSpace(vm.Label) ? vm.Name : vm.Label,
                        TrayAdapterName = vm.TrayAdapterName?.Trim() ?? string.Empty,
                        OpenConsoleWithSessionEdit = vm.OpenConsoleWithSessionEdit
                    })
                    .OrderBy(vm => vm.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                DefaultSwitchName = DefaultSwitchName,
                VmConnectComputerName = NormalizeVmConnectComputerName(VmConnectComputerName),
                Hns = new HnsSettings
                {
                    Enabled = HnsEnabled,
                    AutoRestartAfterDefaultSwitch = HnsAutoRestartAfterDefaultSwitch,
                    AutoRestartAfterAnyConnect = HnsAutoRestartAfterAnyConnect
                },
                Ui = new UiSettings
                {
                    WindowTitle = "HyperTool",
                    Theme = NormalizeUiTheme(UiTheme),
                    DebugLoggingEnabled = UiDebugLoggingEnabled,
                    StartMinimized = UiStartMinimized,
                    MinimizeToTray = true,
                    EnableTrayIcon = true,
                    EnableTrayMenu = UiEnableTrayMenu,
                    StartWithWindows = UiStartWithWindows,
                    OpenConsoleAfterVmStart = UiOpenConsoleAfterVmStart,
                    RestoreNumLockAfterVmStart = UiRestoreNumLockAfterVmStart,
                    NumLockWatcherIntervalSeconds = Math.Clamp(_uiNumLockWatcherIntervalSeconds, 5, 600),
                    OpenVmConnectWithSessionEdit = UiOpenVmConnectWithSessionEdit,
                    TrayVmNames = [.. _trayVmNames]
                },
                Update = new UpdateSettings
                {
                    CheckOnStartup = UpdateCheckOnStartup,
                    GitHubOwner = GithubOwner,
                    GitHubRepo = GithubRepo
                },
                Usb = new UsbSettings
                {
                    Enabled = HostUsbSharingEnabled,
                    AutoDetachOnClientDisconnect = UsbAutoDetachOnClientDisconnect,
                    AutoDetachRetryAttempts = Math.Clamp(_usbAutoDetachRetryAttempts, 1, 10),
                    AutoDetachGracePeriodSeconds = Math.Clamp((int)Math.Round(_usbAutoDetachGracePeriod.TotalSeconds), 5, 300),
                    AutoDetachRetryDelayMs = Math.Clamp((int)Math.Round(_usbAutoDetachRetryDelay.TotalMilliseconds), 100, 5000),
                    UnshareOnExit = UsbUnshareOnExit,
                    AutoShareDeviceKeys = _usbAutoShareDeviceKeys
                        .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
                    DeviceMetadata = _usbDeviceMetadataByKey.Values
                        .Select(entry => new UsbDeviceMetadataEntry
                        {
                            DeviceKey = (entry.DeviceKey ?? string.Empty).Trim(),
                            CustomName = (entry.CustomName ?? string.Empty).Trim(),
                            Comment = (entry.Comment ?? string.Empty).Trim(),
                            BlockInGuest = entry.BlockInGuest
                        })
                        .Where(entry => !string.IsNullOrWhiteSpace(entry.DeviceKey)
                                        && (!string.IsNullOrWhiteSpace(entry.CustomName)
                                            || !string.IsNullOrWhiteSpace(entry.Comment)
                                            || entry.BlockInGuest))
                        .OrderBy(entry => entry.DeviceKey, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
                    HardwareIdentityMigrationCompleted = _usbHardwareIdentityMigrationCompleted
                    ,UsbConfigResetMigrationApplied = _usbConfigResetMigrationApplied
                },
                SharedFolders = new SharedFolderSettings
                {
                    Enabled = HostSharedFoldersEnabled,
                    HostDefinitions = HostSharedFolders
                        .Select(CloneSharedFolderDefinition)
                        .OrderBy(folder => folder.Label, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(folder => folder.ShareName, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                },
                Monitoring = new MonitoringSettings
                {
                    Enabled = _monitorEnabled,
                    IntervalMs = _monitorIntervalMs,
                    GraphHistoryMinutes = _monitorHistoryMinutes,
                    GraphHistorySize = _monitorHistorySize
                },
                Checkpoints = new CheckpointSettings
                {
                    DescriptionOverrides = BuildCheckpointDescriptionOverrideEntries(_checkpointDescriptionOverridesByKey)
                },
                DefaultVmImportDestinationPath = DefaultVmImportDestinationPath.Trim()
            };

            if (_configService.TrySave(_configPath, config, out var errorMessage))
            {
                ApplyConfiguredVmDefinitions(config.Vms);

                var executablePath = Environment.ProcessPath ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(executablePath)
                    && !_startupService.SetStartWithWindows(UiStartWithWindows, "HyperTool", executablePath, out var startupError))
                {
                    AddNotification($"Autostart konnte nicht gesetzt werden: {startupError}", "Warning");
                }

                if (_lastAppliedDebugLoggingEnabled != UiDebugLoggingEnabled)
                {
                    try
                    {
                        var logPath = HostLoggingService.Initialize(UiDebugLoggingEnabled);
                        _lastAppliedDebugLoggingEnabled = UiDebugLoggingEnabled;
                        Log.Information("Host logging reconfigured. DebugLoggingEnabled={DebugLoggingEnabled}; LogPath={LogPath}", UiDebugLoggingEnabled, logPath);
                    }
                    catch (Exception logEx)
                    {
                        AddNotification($"Logging konnte nicht neu initialisiert werden: {logEx.Message}", "Warning");
                    }
                }

                AddNotification("Konfiguration gespeichert.", "Success");
                MarkConfigClean();
            }
            else
            {
                AddNotification($"Konfiguration nicht gespeichert: {errorMessage}", "Error");
            }

            return Task.CompletedTask;
        });
    }

    private async Task RestartHnsAsync()
    {
        await ExecuteBusyActionAsync("HNS wird mit UAC neu gestartet...", async token =>
        {
            var result = await _hnsService.RestartHnsElevatedAsync(token);
            if (result.Success)
            {
                AddNotification(result.Message, "Success");
                return;
            }

            AddNotification($"HNS Neustart fehlgeschlagen: {result.Message}", "Error");
        });
    }

    public IReadOnlyList<VmDefinition> GetTrayVms()
    {
        IEnumerable<VmDefinition> trayVms = AvailableVms;

        if (_trayVmNames.Count > 0)
        {
            var allowedVmNames = new HashSet<string>(_trayVmNames, StringComparer.OrdinalIgnoreCase);
            trayVms = trayVms.Where(vm => allowedVmNames.Contains(vm.Name));
        }

        return trayVms
            .OrderByDescending(vm => string.Equals(vm.Name, DefaultVmName, StringComparison.OrdinalIgnoreCase))
            .ThenBy(vm => vm.DisplayLabel, StringComparer.OrdinalIgnoreCase)
            .Select(vm => new VmDefinition
            {
                Name = vm.Name,
                VmId = vm.VmId,
                Label = vm.Label,
                TrayAdapterName = vm.TrayAdapterName,
                OpenConsoleWithSessionEdit = vm.OpenConsoleWithSessionEdit,
                RuntimeState = vm.RuntimeState,
                RuntimeSwitchName = vm.RuntimeSwitchName,
                HasMountedIso = vm.HasMountedIso,
                MountedIsoPath = vm.MountedIsoPath
            })
            .ToList();
    }

    public IReadOnlyList<HostSharedFolderDefinition> GetHostSharedFoldersSnapshot()
    {
        if (!HostSharedFoldersEnabled)
        {
            return [];
        }

        return HostSharedFolders
            .Select(CloneSharedFolderDefinition)
            .ToList();
    }

    public IReadOnlyList<UsbDeviceMetadataEntry> GetUsbDeviceMetadataSnapshot()
    {
        var metadataByKey = new Dictionary<string, UsbDeviceMetadataEntry>(StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.UtcNow;

        var expiredAliasKeys = _usbMetadataBusAliasExpiresUtc
            .Where(entry => entry.Value <= now)
            .Select(entry => entry.Key)
            .ToList();

        foreach (var expiredAliasKey in expiredAliasKeys)
        {
            _usbMetadataBusAliasExpiresUtc.Remove(expiredAliasKey);
            _usbMetadataBusAliasByKey.Remove(expiredAliasKey);
        }

        foreach (var entry in _usbDeviceMetadataByKey.Values)
        {
            var normalizedKey = (entry.DeviceKey ?? string.Empty).Trim();
            var normalizedName = (entry.CustomName ?? string.Empty).Trim();
            var normalizedComment = (entry.Comment ?? string.Empty).Trim();
            var blockInGuest = entry.BlockInGuest;

            if (string.IsNullOrWhiteSpace(normalizedKey)
                || (string.IsNullOrWhiteSpace(normalizedName) && string.IsNullOrWhiteSpace(normalizedComment) && !blockInGuest))
            {
                continue;
            }

            metadataByKey[normalizedKey] = new UsbDeviceMetadataEntry
            {
                DeviceKey = normalizedKey,
                CustomName = normalizedName,
                Comment = normalizedComment,
                BlockInGuest = blockInGuest
            };
        }

        // Expose runtime bus mapping for guest metadata lookup compatibility.
        foreach (var device in UsbDevices)
        {
            if (device is null || string.IsNullOrWhiteSpace(device.BusId))
            {
                continue;
            }

            UsbDeviceMetadataEntry? metadata = null;
            var identityKey = !string.IsNullOrWhiteSpace(device.DeviceIdentityKey)
                ? device.DeviceIdentityKey.Trim()
                : BuildUsbDeviceIdentityKey(device);

            if (!string.IsNullOrWhiteSpace(identityKey)
                && _usbDeviceMetadataByKey.TryGetValue(identityKey, out var byIdentity))
            {
                metadata = byIdentity;
            }
            else
            {
                foreach (var aliasKey in BuildUsbIdentityAliasKeys(device))
                {
                    if (_usbDeviceMetadataByKey.TryGetValue(aliasKey, out var byAlias))
                    {
                        metadata = byAlias;
                        break;
                    }
                }
            }

            if (metadata is null)
            {
                continue;
            }

            var normalizedName = (metadata.CustomName ?? string.Empty).Trim();
            var normalizedComment = (metadata.Comment ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(normalizedName) && string.IsNullOrWhiteSpace(normalizedComment) && !metadata.BlockInGuest)
            {
                continue;
            }

            var busKey = "busid:" + device.BusId.Trim();
            _usbMetadataBusAliasByKey[busKey] = new UsbDeviceMetadataEntry
            {
                DeviceKey = busKey,
                CustomName = normalizedName,
                Comment = normalizedComment,
                BlockInGuest = metadata.BlockInGuest
            };
            _usbMetadataBusAliasExpiresUtc[busKey] = now + UsbMetadataBusAliasTtl;
        }

        foreach (var alias in _usbMetadataBusAliasByKey.Values)
        {
            metadataByKey[alias.DeviceKey] = new UsbDeviceMetadataEntry
            {
                DeviceKey = alias.DeviceKey,
                CustomName = alias.CustomName,
                Comment = alias.Comment,
                BlockInGuest = alias.BlockInGuest
            };
        }

        return metadataByKey.Values
            .OrderBy(entry => entry.DeviceKey, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<UsbDeviceHostDescriptionEntry> GetUsbDeviceDescriptionSnapshot()
    {
        var descriptionsByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var device in UsbDevices)
        {
            var description = (device.Description ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(description))
            {
                continue;
            }

            var busId = (device.BusId ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(busId))
            {
                var busKey = "busid:" + busId;
                if (!descriptionsByKey.ContainsKey(busKey))
                {
                    descriptionsByKey[busKey] = description;
                }
            }

            foreach (var aliasKey in BuildUsbIdentityAliasKeys(device))
            {
                var key = (aliasKey ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(key) || descriptionsByKey.ContainsKey(key))
                {
                    continue;
                }

                descriptionsByKey[key] = description;
            }
        }

        return descriptionsByKey
            .Select(pair => new UsbDeviceHostDescriptionEntry
            {
                DeviceKey = pair.Key,
                Description = pair.Value
            })
            .OrderBy(entry => entry.DeviceKey, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<UsbDeviceAttachmentEntry> GetUsbDeviceAttachmentSnapshot()
    {
        return UsbDevices
            .Where(device => device is not null
                             && device.IsAttached
                             && !string.IsNullOrWhiteSpace(device.BusId))
            .Select(device =>
            {
                var sourceVmId = UsbGuestConnectionRegistry.TryGetFreshGuestVmId(device, GuestAckChannelHealthyWindow, out var vmId)
                    ? vmId
                    : string.Empty;
                var guestVmName = ResolveVmNameByVmId(sourceVmId);
                var guestVmDisplay = !string.IsNullOrWhiteSpace(guestVmName)
                    ? guestVmName
                    : sourceVmId;

                return new UsbDeviceAttachmentEntry
                {
                    BusId = (device.BusId ?? string.Empty).Trim(),
                    GuestComputerName = (device.AttachedGuestComputerName ?? string.Empty).Trim(),
                    SourceVmId = sourceVmId,
                    GuestVmName = guestVmDisplay,
                    ClientIpAddress = (device.ClientIpAddress ?? string.Empty).Trim()
                };
            })
            .Where(entry => !string.IsNullOrWhiteSpace(entry.BusId))
            .OrderBy(entry => entry.BusId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<UsbDeviceShareStateEntry> GetUsbDeviceShareStateSnapshot()
    {
        return UsbDevices
            .Where(device => device is not null
                             && !string.IsNullOrWhiteSpace(device.BusId)
                             && (device.IsShared
                                 || device.IsAttached
                                 || !string.IsNullOrWhiteSpace(device.PersistedGuid)))
            .Select(device => new UsbDeviceShareStateEntry
            {
                BusId = (device.BusId ?? string.Empty).Trim(),
                PersistedGuid = (device.PersistedGuid ?? string.Empty).Trim()
            })
            .Where(entry => !string.IsNullOrWhiteSpace(entry.BusId))
            .GroupBy(entry => entry.BusId, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(entry => entry.BusId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool TryUpdateSelectedUsbMetadata(string? customName, string? customComment, out string message)
    {
        if (SelectedUsbDevice is null)
        {
            message = "Kein USB-Gerät ausgewählt.";
            return false;
        }

        return TryUpdateUsbMetadata(SelectedUsbDevice, customName, customComment, out message);
    }

    public bool TryUpdateUsbMetadata(UsbIpDeviceInfo device, string? customName, string? customComment, out string message, bool? blockInGuest = null)
    {
        if (device is null)
        {
            message = "USB-Gerät ist ungültig.";
            return false;
        }

        var key = BuildUsbDeviceIdentityKey(device);
        if (string.IsNullOrWhiteSpace(key))
        {
            message = "Für dieses USB-Gerät konnte kein stabiler Identitätsschlüssel ermittelt werden.";
            return false;
        }

        var normalizedName = (customName ?? string.Empty).Trim();
        var normalizedComment = (customComment ?? string.Empty).Trim();
        var existingBlockInGuest = _usbDeviceMetadataByKey.TryGetValue(key, out var existingMetadata)
            ? existingMetadata.BlockInGuest
            : false;
        var normalizedBlockInGuest = blockInGuest ?? existingBlockInGuest;
        var hasMetadata = !string.IsNullOrWhiteSpace(normalizedName)
                          || !string.IsNullOrWhiteSpace(normalizedComment)
                          || normalizedBlockInGuest;
        var aliasKeys = BuildUsbIdentityAliasKeys(device)
            .Where(identityKey => !string.IsNullOrWhiteSpace(identityKey))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!aliasKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
        {
            aliasKeys.Add(key);
        }

        var changed = false;
        if (!hasMetadata)
        {
            foreach (var aliasKey in aliasKeys)
            {
                changed = _usbDeviceMetadataByKey.Remove(aliasKey) || changed;
            }
        }
        else
        {
            foreach (var aliasKey in aliasKeys)
            {
                if (string.Equals(aliasKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                changed = _usbDeviceMetadataByKey.Remove(aliasKey) || changed;
            }

            if (_usbDeviceMetadataByKey.TryGetValue(key, out var existing)
                && string.Equals(existing.CustomName, normalizedName, StringComparison.Ordinal)
                && string.Equals(existing.Comment, normalizedComment, StringComparison.Ordinal)
                && existing.BlockInGuest == normalizedBlockInGuest)
            {
                // no-op
            }
            else
            {
                _usbDeviceMetadataByKey[key] = new UsbDeviceMetadataEntry
                {
                    DeviceKey = key,
                    CustomName = normalizedName,
                    Comment = normalizedComment,
                    BlockInGuest = normalizedBlockInGuest
                };
                changed = true;
            }
        }

        if (!changed)
        {
            message = "Keine Änderungen an USB-Metadaten.";
            return false;
        }

        if (!hasMetadata)
        {
            var busAliasKeysToRemove = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrWhiteSpace(device.BusId))
            {
                busAliasKeysToRemove.Add("busid:" + device.BusId.Trim());
            }

            foreach (var runtimeDevice in UsbDevices)
            {
                if (runtimeDevice is null || string.IsNullOrWhiteSpace(runtimeDevice.BusId))
                {
                    continue;
                }

                var runtimeKey = BuildUsbDeviceIdentityKey(runtimeDevice);
                if (!string.IsNullOrWhiteSpace(runtimeKey)
                    && string.Equals(runtimeKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    busAliasKeysToRemove.Add("busid:" + runtimeDevice.BusId.Trim());
                }
            }

            foreach (var busAliasKey in busAliasKeysToRemove)
            {
                _usbMetadataBusAliasByKey.Remove(busAliasKey);
                _usbMetadataBusAliasExpiresUtc.Remove(busAliasKey);
            }
        }

        device.DeviceIdentityKey = key;
        device.CustomName = normalizedName;
        device.CustomComment = normalizedComment;
        device.IsGuestConnectionBlocked = normalizedBlockInGuest;

        foreach (var runtimeDevice in UsbDevices)
        {
            var runtimeKey = BuildUsbDeviceIdentityKey(runtimeDevice);
            if (!string.IsNullOrWhiteSpace(runtimeKey)
                && string.Equals(runtimeKey, key, StringComparison.OrdinalIgnoreCase))
            {
                runtimeDevice.DeviceIdentityKey = key;
                runtimeDevice.CustomName = normalizedName;
                runtimeDevice.CustomComment = normalizedComment;
                runtimeDevice.IsGuestConnectionBlocked = normalizedBlockInGuest;
            }
        }

        var selectedDevice = SelectedUsbDevice;
        var selectedIdentityKey = selectedDevice is null
            ? string.Empty
            : BuildUsbDeviceIdentityKey(selectedDevice);
        if (selectedDevice is not null
            && (ReferenceEquals(selectedDevice, device)
            || (!string.IsNullOrWhiteSpace(selectedIdentityKey)
                && string.Equals(selectedIdentityKey, key, StringComparison.OrdinalIgnoreCase))))
        {
            selectedDevice.DeviceIdentityKey = key;
            selectedDevice.CustomName = normalizedName;
            selectedDevice.CustomComment = normalizedComment;
            selectedDevice.IsGuestConnectionBlocked = normalizedBlockInGuest;
        }

        _suppressUsbGuestBlockToggleHandling = true;
        try
        {
            SelectedUsbDeviceGuestAccessBlocked = SelectedUsbDevice is not null
                && SelectedUsbDevice.IsGuestConnectionBlocked;
        }
        finally
        {
            _suppressUsbGuestBlockToggleHandling = false;
        }

        PersistUsbAutoShareConfig();
        MarkConfigDirty();
        NotifyTrayStateChanged();

        message = hasMetadata
            ? "USB-Metadaten gespeichert."
            : "USB-Metadaten entfernt.";
        return true;
    }

    public async Task<bool> MountIsoByVmNameAsync(string? vmName)
    {
        var resolvedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(resolvedVmName))
        {
            AddNotification("ISO einbinden abgebrochen: VM-Name fehlt.", "Warning");
            return false;
        }

        var isoPath = _uiInteropService.PickFilePath("ISO auswählen", [".iso"]);
        if (string.IsNullOrWhiteSpace(isoPath))
        {
            return false;
        }

        var mounted = false;
        await ExecuteBusyActionAsync($"ISO wird in '{resolvedVmName}' eingebunden...", async token =>
        {
            await _hyperVService.MountVmIsoAsync(resolvedVmName, isoPath, token);
            AddNotification($"ISO eingebunden: {Path.GetFileName(isoPath)} in '{resolvedVmName}'.", "Success");
            mounted = true;
        }, showNotificationOnErrorOnly: true);

        if (mounted)
        {
            await RefreshVmStatusByNameAsync(resolvedVmName);
        }

        return mounted;
    }

    public async Task<bool> UnmountIsoByVmNameAsync(string? vmName)
    {
        var resolvedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(resolvedVmName))
        {
            AddNotification("ISO auswerfen abgebrochen: VM-Name fehlt.", "Warning");
            return false;
        }

        var unmounted = false;
        await ExecuteBusyActionAsync($"ISO wird aus '{resolvedVmName}' ausgeworfen...", async token =>
        {
            await _hyperVService.UnmountVmIsoAsync(resolvedVmName, token);
            AddNotification($"ISO in '{resolvedVmName}' ausgeworfen (kein Medium).", "Success");
            unmounted = true;
        }, showNotificationOnErrorOnly: true);

        if (unmounted)
        {
            await RefreshVmStatusByNameAsync(resolvedVmName);
        }

        return unmounted;
    }

    public void UpsertHostSharedFolderDefinition(HostSharedFolderDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var normalized = NormalizeSharedFolderDefinition(definition);
        if (string.IsNullOrWhiteSpace(normalized.Id))
        {
            normalized.Id = Guid.NewGuid().ToString("N");
        }

        var existingIndex = -1;
        for (var index = 0; index < HostSharedFolders.Count; index++)
        {
            if (!string.Equals(HostSharedFolders[index].Id, normalized.Id, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            existingIndex = index;
            break;
        }

        if (existingIndex >= 0)
        {
            HostSharedFolders[existingIndex] = normalized;
        }
        else
        {
            HostSharedFolders.Add(normalized);
        }

        MarkConfigDirty();
    }

    public bool RemoveHostSharedFolderDefinition(string id)
    {
        var normalizedId = (id ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedId))
        {
            return false;
        }

        for (var index = 0; index < HostSharedFolders.Count; index++)
        {
            if (!string.Equals(HostSharedFolders[index].Id, normalizedId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            HostSharedFolders.RemoveAt(index);
            MarkConfigDirty();
            return true;
        }

        return false;
    }

    public IReadOnlyList<HyperVSwitchInfo> GetTraySwitches()
    {
        return AvailableSwitches
            .Select(vmSwitch => new HyperVSwitchInfo
            {
                Name = vmSwitch.Name,
                SwitchType = vmSwitch.SwitchType
            })
            .ToList();
    }

    public UsbIpDeviceInfo? GetSelectedUsbDeviceForTray()
    {
        if (SelectedUsbDevice is null)
        {
            return null;
        }

        return new UsbIpDeviceInfo
        {
            BusId = SelectedUsbDevice.BusId,
            Description = SelectedUsbDevice.Description,
            HardwareId = SelectedUsbDevice.HardwareId,
            HardwareIdentityKey = SelectedUsbDevice.HardwareIdentityKey,
            InstanceId = SelectedUsbDevice.InstanceId,
            PersistedGuid = SelectedUsbDevice.PersistedGuid,
            ClientIpAddress = SelectedUsbDevice.ClientIpAddress,
            AttachedGuestComputerName = SelectedUsbDevice.AttachedGuestComputerName,
            CustomName = SelectedUsbDevice.CustomName,
            CustomComment = SelectedUsbDevice.CustomComment
        };
    }

    public IReadOnlyList<UsbIpDeviceInfo> GetUsbDevicesForTray()
    {
        if (!HostUsbSharingEnabled)
        {
            return [];
        }

        return UsbDevices
            .Select(device => new UsbIpDeviceInfo
            {
                BusId = device.BusId,
                Description = device.Description,
                HardwareId = device.HardwareId,
                HardwareIdentityKey = device.HardwareIdentityKey,
                InstanceId = device.InstanceId,
                PersistedGuid = device.PersistedGuid,
                ClientIpAddress = device.ClientIpAddress,
                AttachedGuestComputerName = device.AttachedGuestComputerName,
                CustomName = device.CustomName,
                CustomComment = device.CustomComment
            })
            .ToList();
    }

    public IReadOnlyList<UsbIpDeviceInfo> GetUsbDevicesForGuestSnapshot()
    {
        if (!HostUsbSharingEnabled)
        {
            return [];
        }

        // Prefer the live runtime list so metadata toggles (guest block/unblock, custom labels)
        // and share/unshare state changes are pushed immediately without waiting for a later full inventory refresh.
        var runtimeSnapshot = UsbDevices
            .Where(device => device is not null)
            .Select(CloneUsbDeviceForSnapshot)
            .ToList();

        if (runtimeSnapshot.Count > 0)
        {
            return runtimeSnapshot;
        }

        return _lastFullUsbInventorySnapshot
            .Where(device => device is not null)
            .Select(CloneUsbDeviceForSnapshot)
            .ToList();
    }

    private static UsbIpDeviceInfo CloneUsbDeviceForSnapshot(UsbIpDeviceInfo device)
    {
        return new UsbIpDeviceInfo
        {
            BusId = device.BusId,
            Description = device.Description,
            HardwareId = device.HardwareId,
            HardwareIdentityKey = device.HardwareIdentityKey,
            InstanceId = device.InstanceId,
            PersistedGuid = device.PersistedGuid,
            ClientIpAddress = device.ClientIpAddress,
            AttachedGuestComputerName = device.AttachedGuestComputerName,
            DeviceIdentityKey = device.DeviceIdentityKey,
            CustomName = device.CustomName,
            CustomComment = device.CustomComment,
            IsAttachedByOtherGuest = device.IsAttachedByOtherGuest,
            IsGuestConnectionBlocked = device.IsGuestConnectionBlocked,
            IsAttachedInCurrentGuest = device.IsAttachedInCurrentGuest
        };
    }

    public Task SelectUsbDeviceForTrayAsync(string selectionKey)
    {
        if (string.IsNullOrWhiteSpace(selectionKey))
        {
            return Task.CompletedTask;
        }

        var key = selectionKey.Trim();

        var target = UsbDevices.FirstOrDefault(device =>
            string.Equals(BuildUsbRuntimeSelectionKey(device), key, StringComparison.OrdinalIgnoreCase)
            || string.Equals(BuildUsbSelectionKey(device), key, StringComparison.OrdinalIgnoreCase));

        if (target is not null)
        {
            SelectedUsbDevice = target;
        }

        return Task.CompletedTask;
    }

    private static string BuildUsbSelectionKey(UsbIpDeviceInfo device)
    {
        if (!string.IsNullOrWhiteSpace(device.PersistedGuid))
        {
            return "guid:" + device.PersistedGuid.Trim();
        }

        if (!string.IsNullOrWhiteSpace(device.InstanceId))
        {
            return "instance:" + device.InstanceId.Trim();
        }

        var hardwareId = GetUsbHardwareIdentityCandidate(device);
        if (!string.IsNullOrWhiteSpace(hardwareId))
        {
            var key = "hardware:" + hardwareId;
            if (!IsPreciseUsbHardwareIdentity(hardwareId)
                && !string.IsNullOrWhiteSpace(device.BusId))
            {
                key += "|busid:" + device.BusId.Trim();
            }

            return key;
        }

        if (!string.IsNullOrWhiteSpace(device.BusId))
        {
            return "busid:" + device.BusId.Trim();
        }

        return "description:" + (device.Description?.Trim() ?? string.Empty);
    }

    private static string BuildUsbRuntimeSelectionKey(UsbIpDeviceInfo device)
    {
        var busId = (device.BusId ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(busId))
        {
            return "busid:" + busId;
        }

        if (!string.IsNullOrWhiteSpace(device.PersistedGuid))
        {
            return "guid:" + device.PersistedGuid.Trim();
        }

        if (!string.IsNullOrWhiteSpace(device.InstanceId))
        {
            return "instance:" + device.InstanceId.Trim();
        }

        var hardwareId = GetUsbHardwareIdentityCandidate(device);
        if (!string.IsNullOrWhiteSpace(hardwareId))
        {
            return "hardware:" + hardwareId;
        }

        if (!string.IsNullOrWhiteSpace(device.Description))
        {
            return "description:" + device.Description.Trim();
        }

        return string.Empty;
    }

    private static string NormalizeUsbHardwareId(string? hardwareId)
    {
        if (string.IsNullOrWhiteSpace(hardwareId))
        {
            return string.Empty;
        }

        var normalized = hardwareId.Trim().ToUpperInvariant();
        if (normalized.StartsWith("USB\\", StringComparison.Ordinal))
        {
            normalized = normalized.Substring(4);
        }

        return normalized;
    }

    private static string GetUsbHardwareIdentityCandidate(UsbIpDeviceInfo device)
    {
        var precise = NormalizeUsbHardwareId(device.HardwareIdentityKey);
        if (!string.IsNullOrWhiteSpace(precise))
        {
            return precise;
        }

        return NormalizeUsbHardwareId(device.HardwareId);
    }

    private static bool IsPreciseUsbHardwareIdentity(string hardwareIdentity)
    {
        return !string.IsNullOrWhiteSpace(hardwareIdentity)
               && hardwareIdentity.Contains("&REV_", StringComparison.OrdinalIgnoreCase);
    }

    public async Task RefreshUsbDevicesFromTrayAsync()
    {
        if (!HostUsbSharingEnabled)
        {
            return;
        }

        var gateEntered = false;
        try
        {
            await _usbTrayRefreshGate.WaitAsync(_lifetimeCancellation.Token);
            gateEntered = true;

            var nowUtc = DateTimeOffset.UtcNow;
            var runMaintenanceRefresh = (nowUtc - _lastTrayUsbMaintenanceRefreshUtc) >= UsbTrayRefreshMaintenanceInterval;
            await LoadUsbDevicesAsync(
                showNotification: false,
                applyAutoShare: runMaintenanceRefresh,
                useBusyIndicator: false,
                runVmOffAutoDetachSweep: runMaintenanceRefresh);

            if (runMaintenanceRefresh)
            {
                _lastTrayUsbMaintenanceRefreshUtc = nowUtc;
            }
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (gateEntered)
            {
                _usbTrayRefreshGate.Release();
            }
        }
    }

    public async Task RefreshVmRuntimeStatesFromTrayAsync()
    {
        if (!await _vmStatusRefreshGate.WaitAsync(0))
        {
            return;
        }

        try
        {
            var runtimeVms = await _hyperVService.GetVmsAsync(_lifetimeCancellation.Token);
            UpdateVmRuntimeStates(runtimeVms);
            ReconcileVmMonitoringRuntimeStates();

            if (SelectedVm is not null)
            {
                var selectedRuntime = runtimeVms.FirstOrDefault(vm =>
                    string.Equals(vm.Name, SelectedVm.Name, StringComparison.OrdinalIgnoreCase));

                SelectedVmState = selectedRuntime?.State ?? SelectedVm.RuntimeState ?? "Unbekannt";
                SelectedVmCurrentSwitch = NormalizeSwitchDisplayName(selectedRuntime?.CurrentSwitchName ?? SelectedVm.RuntimeSwitchName);
            }
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Background VM runtime refresh failed.");
        }
        finally
        {
            _vmStatusRefreshGate.Release();
        }
    }

    private async Task<UsbIpDeviceInfo?> GetHostUsbStateAsync(string targetBusId, TimeSpan timeout)
    {
        using var stateCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
        stateCts.CancelAfter(timeout);

        var devices = await _usbIpService.GetDevicesAsync(stateCts.Token);
        return devices.FirstOrDefault(device =>
            string.Equals(device.BusId?.Trim(), targetBusId, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<bool> TryHardReleaseAndReshareAsync(string targetBusId)
    {
        // Last-resort recovery: remove share and re-share so stale attachment state is cleared.
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using var resetCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
                resetCts.CancelAfter(TimeSpan.FromSeconds(18));

                await _usbIpService.UnbindAsync(targetBusId, resetCts.Token);
                await Task.Delay(TimeSpan.FromMilliseconds(380), resetCts.Token);
                await _usbIpService.BindAsync(targetBusId, force: false, resetCts.Token);
                await Task.Delay(TimeSpan.FromMilliseconds(460), resetCts.Token);

                var state = await GetHostUsbStateAsync(targetBusId, TimeSpan.FromSeconds(8));
                if (state is null || !state.IsAttached)
                {
                    Log.Warning(
                        "USB hard release+reshare executed after disconnect detach fallback. BusId={BusId}; Attempt={Attempt}/2",
                        targetBusId,
                        attempt);
                    return true;
                }
            }
            catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "USB hard release+reshare attempt failed. BusId={BusId}; Attempt={Attempt}/2", targetBusId, attempt);
            }
        }

        return false;
    }

    public async Task HandleUsbClientDisconnectedAsync(
        string busId,
        string? hardwareId = null,
        string? sourceVmId = null,
        string? guestComputerName = null)
    {
        var normalizedBusId = (busId ?? string.Empty).Trim();
        var normalizedHardwareId = NormalizeUsbHardwareId(hardwareId);

        if (string.IsNullOrWhiteSpace(normalizedBusId)
            && string.IsNullOrWhiteSpace(normalizedHardwareId))
        {
            return;
        }

        // BusId from guest event is authoritative. Hardware-based resolution is
        // only used as fallback when BusId is missing.
        if (string.IsNullOrWhiteSpace(normalizedBusId)
            && !string.IsNullOrWhiteSpace(normalizedHardwareId))
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
                cts.CancelAfter(TimeSpan.FromSeconds(8));
                var devices = await _usbIpService.GetDevicesAsync(cts.Token);
                var currentMatch = devices.FirstOrDefault(device =>
                    device.IsAttached
                    && !string.IsNullOrWhiteSpace(device.BusId)
                    && (string.Equals(NormalizeUsbHardwareId(device.HardwareId), normalizedHardwareId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(NormalizeUsbHardwareId(device.HardwareIdentityKey), normalizedHardwareId, StringComparison.OrdinalIgnoreCase)));

                if (currentMatch is not null)
                {
                    normalizedBusId = currentMatch.BusId.Trim();
                }
            }
            catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "USB hardware-id based disconnect resolution failed. HardwareId={HardwareId}; BusId={BusId}", normalizedHardwareId, normalizedBusId);
            }
        }

        if (string.IsNullOrWhiteSpace(normalizedBusId)
            || !HostUsbSharingEnabled)
        {
            return;
        }

        var normalizedSourceVmId = NormalizeVmId(sourceVmId);
        var normalizedGuestComputerName = (guestComputerName ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(normalizedSourceVmId)
            && UsbGuestConnectionRegistry.TryGetGuestVmId(normalizedBusId, out var registryVmId)
            && !string.IsNullOrWhiteSpace(registryVmId))
        {
            normalizedSourceVmId = NormalizeVmId(registryVmId);
        }

        if (string.IsNullOrWhiteSpace(normalizedGuestComputerName))
        {
            try
            {
                var currentHostState = await GetHostUsbStateAsync(normalizedBusId, TimeSpan.FromSeconds(3));
                normalizedGuestComputerName = (currentHostState?.AttachedGuestComputerName ?? string.Empty).Trim();
            }
            catch
            {
            }
        }

        if (UsbGuestConnectionRegistry.TryGetGuestVmId(normalizedBusId, out var currentRegistryVmId)
            && !string.IsNullOrWhiteSpace(currentRegistryVmId)
            && !string.IsNullOrWhiteSpace(normalizedSourceVmId)
            && !string.Equals(NormalizeVmId(currentRegistryVmId), normalizedSourceVmId, StringComparison.OrdinalIgnoreCase))
        {
            Log.Debug(
                "USB detach after guest disconnect skipped due VM ownership mismatch. BusId={BusId}; EventSourceVmId={EventSourceVmId}; RegistrySourceVmId={RegistrySourceVmId}",
                normalizedBusId,
                normalizedSourceVmId,
                NormalizeVmId(currentRegistryVmId));
            return;
        }

        if (UsbGuestConnectionRegistry.TryGetGuestComputerName(normalizedBusId, out var currentRegistryGuest)
            && !string.IsNullOrWhiteSpace(currentRegistryGuest)
            && !string.IsNullOrWhiteSpace(normalizedGuestComputerName)
            && !string.Equals(currentRegistryGuest.Trim(), normalizedGuestComputerName, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(normalizedSourceVmId))
        {
            Log.Debug(
                "USB detach after guest disconnect skipped due guest ownership mismatch without SourceVmId. BusId={BusId}; EventGuest={EventGuest}; RegistryGuest={RegistryGuest}",
                normalizedBusId,
                normalizedGuestComputerName,
                currentRegistryGuest);
            return;
        }

        // Be conservative: brief diagnostics jitter/reconnect races must not trigger a hard host detach.
        // For explicit usb-disconnected events we do not gate on VM running state.
        try
        {
            var recovered = await WaitForUsbDisconnectRecoveryAsync(
                normalizedBusId,
                TimeSpan.FromSeconds(4),
                _lifetimeCancellation.Token);

            if (recovered)
            {
                Log.Debug("USB detach after guest disconnect skipped due quick recovery activity. BusId={BusId}", normalizedBusId);
                return;
            }
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            return;
        }

        if (IsGuestDisconnectUsbAutoDetachSuppressed(out var suppressionRemainingSeconds))
        {
            Log.Debug(
                "USB detach after guest disconnect skipped due transient suppression window. BusId={BusId}; RemainingSeconds={RemainingSeconds}",
                normalizedBusId,
                suppressionRemainingSeconds);
            return;
        }

        var gateEntered = false;
        try
        {
            await _usbTrayRefreshGate.WaitAsync(_lifetimeCancellation.Token);
            gateEntered = true;

            var detached = await TryDetachBusWithRetryAsync(
                normalizedBusId,
                initialDelay: TimeSpan.Zero,
                _lifetimeCancellation.Token,
                context: "guest-disconnected");

            if (!detached)
            {
                Log.Warning("Automatic USB detach after guest disconnect event failed after retries. Manual detach/unshare may be required. BusId={BusId}", normalizedBusId);
                return;
            }

            _usbVmNotRunningSinceUtc.Remove(normalizedBusId);
            _usbVmOffDetachManualRequiredBusIds.Remove(normalizedBusId);

            Log.Information("USB detach executed after guest disconnect event. BusId={BusId}", normalizedBusId);

            try
            {
                await LoadUsbDevicesAsync(showNotification: false, applyAutoShare: false, useBusyIndicator: false);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "USB refresh after guest disconnect detach failed. BusId={BusId}", normalizedBusId);
            }
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Automatic USB detach after guest disconnect event failed. Manual detach/unshare may be required. BusId={BusId}", normalizedBusId);
        }
        finally
        {
            if (gateEntered)
            {
                _usbTrayRefreshGate.Release();
            }
        }
    }

    public async Task HandleUsbStaleExportHintAsync(string busId, string? sourceVmId = null, string? guestComputerName = null)
    {
        await Task.CompletedTask;
    }

    private async Task<bool> WaitForUsbDisconnectRecoveryAsync(string busId, TimeSpan gracePeriod, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(busId))
        {
            return false;
        }

        var remaining = gracePeriod;
        while (remaining > TimeSpan.Zero)
        {
            var delay = remaining <= UsbDisconnectRecoveryProbeInterval
                ? remaining
                : UsbDisconnectRecoveryProbeInterval;

            await Task.Delay(delay, token);

            if (HasFreshUsbGuestActivity(busId))
            {
                return true;
            }

            remaining -= delay;
        }

        return HasFreshUsbGuestActivity(busId);
    }

    private static string NormalizeVmId(string? vmId)
    {
        var normalized = (vmId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return string.Empty;
        }

        normalized = normalized.Trim('{', '}').Trim();
        return Guid.TryParse(normalized, out var parsed)
            ? parsed.ToString("D")
            : normalized;
    }

    private async Task<bool> IsVmConfirmedNotRunningAsync(string sourceVmId, CancellationToken token)
    {
        var normalizedSourceVmId = NormalizeVmId(sourceVmId);
        if (string.IsNullOrWhiteSpace(normalizedSourceVmId))
        {
            return false;
        }

        try
        {
            var runtimeVm = await _hyperVService.GetVmByIdAsync(normalizedSourceVmId, token);
            return runtimeVm is null || !IsRunningState(runtimeVm.State);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "VM state confirmation before USB detach failed; detach skipped. SourceVmId={SourceVmId}", normalizedSourceVmId);
            return false;
        }
    }

    private async Task<bool> IsVmRunningForDetachContextAsync(string sourceVmId, string guestComputerName, CancellationToken token)
    {
        var normalizedSourceVmId = NormalizeVmId(sourceVmId);
        var normalizedGuestComputerName = (guestComputerName ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(normalizedSourceVmId) && string.IsNullOrWhiteSpace(normalizedGuestComputerName))
        {
            // Without ownership context we cannot safely prove VM inactivity.
            return true;
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(normalizedSourceVmId))
            {
                var runtimeVm = await _hyperVService.GetVmByIdAsync(normalizedSourceVmId, token);
                return runtimeVm is not null && IsRunningState(runtimeVm.State);
            }

            var runtimeVms = await _hyperVService.GetVmsAsync(token);

            return runtimeVms.Any(vm =>
                !string.IsNullOrWhiteSpace(vm.Name)
                && string.Equals(vm.Name.Trim(), normalizedGuestComputerName, StringComparison.OrdinalIgnoreCase)
                && IsRunningState(vm.State));
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "VM running check for USB detach context failed; detach skipped. SourceVmId={SourceVmId}; GuestComputerName={GuestComputerName}", normalizedSourceVmId, normalizedGuestComputerName);
            return true;
        }
    }

    private static bool HasFreshUsbGuestActivity(string busId)
    {
        if (string.IsNullOrWhiteSpace(busId))
        {
            return false;
        }

        return UsbGuestConnectionRegistry.TryGetFreshGuestVmId(busId, UsbDisconnectRecoveryFreshnessWindow, out _)
               || UsbGuestConnectionRegistry.TryGetFreshGuestComputerName(busId, UsbDisconnectRecoveryFreshnessWindow, out _);
    }

    private static bool IsUsbDetachNoOpError(Exception ex)
    {
        var text = ex.ToString();
        return text.Contains("Device not found by bus id", StringComparison.OrdinalIgnoreCase)
               || text.Contains("There is no device with busid", StringComparison.OrdinalIgnoreCase)
               || text.Contains("not found", StringComparison.OrdinalIgnoreCase)
               || text.Contains("already detached", StringComparison.OrdinalIgnoreCase)
               || text.Contains("is not attached", StringComparison.OrdinalIgnoreCase)
               || text.Contains("does not exist", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> TryDetachBusWithRetryAsync(string busId, TimeSpan initialDelay, CancellationToken token, string context)
    {
        var normalizedBusId = (busId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedBusId))
        {
            return false;
        }

        if (initialDelay > TimeSpan.Zero)
        {
            await Task.Delay(initialDelay, token);
        }

        var attempts = Math.Clamp(_usbAutoDetachRetryAttempts, 1, 10);
        var retryDelay = _usbAutoDetachRetryDelay <= TimeSpan.Zero
            ? TimeSpan.FromMilliseconds(450)
            : _usbAutoDetachRetryDelay;

        Exception? lastException = null;

        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            token.ThrowIfCancellationRequested();

            try
            {
                await _usbIpService.DetachAsync(normalizedBusId, token);

                if (attempt > 1)
                {
                    Log.Information(
                        "USB detach succeeded after retry. Context={Context}; BusId={BusId}; Attempt={Attempt}/{Attempts}",
                        context,
                        normalizedBusId,
                        attempt,
                        attempts);
                }

                return true;
            }
            catch (Exception ex) when (IsUsbDetachNoOpError(ex))
            {
                Log.Debug(
                    "USB detach treated as no-op. Context={Context}; BusId={BusId}; Attempt={Attempt}/{Attempts}",
                    context,
                    normalizedBusId,
                    attempt,
                    attempts);
                return true;
            }
            catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastException = ex;

                if (attempt >= attempts)
                {
                    break;
                }

                Log.Debug(
                    ex,
                    "USB detach attempt failed. Context={Context}; BusId={BusId}; Attempt={Attempt}/{Attempts}. Retrying in {RetryDelayMs}ms",
                    context,
                    normalizedBusId,
                    attempt,
                    attempts,
                    (int)Math.Round(retryDelay.TotalMilliseconds));

                await Task.Delay(retryDelay, token);
            }
        }

        Log.Warning(
            lastException,
            "USB detach failed after retries. Context={Context}; BusId={BusId}; Attempts={Attempts}",
            context,
            normalizedBusId,
            attempts);

        return false;
    }

    public async Task ShareSelectedUsbFromTrayAsync()
    {
        if (!HostUsbSharingEnabled)
        {
            AddNotification("USB Share ist global im Host deaktiviert.", "Info");
            return;
        }

        if (SelectedUsbDevice is null || string.IsNullOrWhiteSpace(SelectedUsbDevice.BusId))
        {
            AddNotification("Kein USB-Gerät für Share ausgewählt.", "Warning");
            return;
        }

        await BindSelectedUsbDeviceAsync();
    }

    public async Task UnshareSelectedUsbFromTrayAsync()
    {
        if (!HostUsbSharingEnabled)
        {
            AddNotification("USB Share ist global im Host deaktiviert.", "Info");
            return;
        }

        if (SelectedUsbDevice is null || string.IsNullOrWhiteSpace(SelectedUsbDevice.BusId))
        {
            AddNotification("Kein USB-Gerät für Unshare ausgewählt.", "Warning");
            return;
        }

        await UnbindSelectedUsbDeviceAsync();
    }

    public async Task<HostUsbShareCommandResult> EnsureUsbSharedByBusIdAsync(
        HostUsbShareCommandRequest request,
        CancellationToken cancellationToken)
    {
        var normalizedBusId = (request?.BusId ?? string.Empty).Trim();
        var guestComputerName = (request?.GuestComputerName ?? string.Empty).Trim();
        var sourceVmId = (request?.SourceVmId ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(normalizedBusId))
        {
            return new HostUsbShareCommandResult
            {
                Success = false,
                AlreadyShared = false,
                BusId = string.Empty,
                ErrorCode = "invalid_busid",
                Message = "BUSID fehlt."
            };
        }

        if (!HostUsbSharingEnabled)
        {
            return new HostUsbShareCommandResult
            {
                Success = false,
                AlreadyShared = false,
                BusId = normalizedBusId,
                ErrorCode = "host_feature_disabled",
                Message = "USB Share ist im Host deaktiviert."
            };
        }

        if (!UsbRuntimeAvailable)
        {
            await RefreshUsbRuntimeAvailabilityAsync();
            if (!UsbRuntimeAvailable)
            {
                return new HostUsbShareCommandResult
                {
                    Success = false,
                    AlreadyShared = false,
                    BusId = normalizedBusId,
                    ErrorCode = "runtime_unavailable",
                    Message = string.IsNullOrWhiteSpace(UsbRuntimeHintText)
                        ? "USB Runtime ist nicht verfügbar."
                        : UsbRuntimeHintText
                };
            }
        }

        var gateEntered = false;
        try
        {
            await _usbTrayRefreshGate.WaitAsync(cancellationToken);
            gateEntered = true;

            var devices = await _usbIpService.GetDevicesAsync(cancellationToken);
            var target = devices.FirstOrDefault(device =>
                string.Equals((device.BusId ?? string.Empty).Trim(), normalizedBusId, StringComparison.OrdinalIgnoreCase));

            if (target is null)
            {
                return new HostUsbShareCommandResult
                {
                    Success = false,
                    AlreadyShared = false,
                    BusId = normalizedBusId,
                    ErrorCode = "busid_not_found",
                    Message = "USB-Gerät am Host nicht gefunden."
                };
            }

            if (target.IsShared)
            {
                return new HostUsbShareCommandResult
                {
                    Success = true,
                    AlreadyShared = true,
                    BusId = normalizedBusId,
                    ErrorCode = string.Empty,
                    Message = "USB-Gerät ist bereits freigegeben."
                };
            }

            await _usbIpService.BindAsync(normalizedBusId, force: false, cancellationToken);

            var verifyDevices = await _usbIpService.GetDevicesAsync(cancellationToken);
            var verified = verifyDevices.FirstOrDefault(device =>
                string.Equals((device.BusId ?? string.Empty).Trim(), normalizedBusId, StringComparison.OrdinalIgnoreCase));

            if (verified is null || (!verified.IsShared && !verified.IsAttached))
            {
                return new HostUsbShareCommandResult
                {
                    Success = false,
                    AlreadyShared = false,
                    BusId = normalizedBusId,
                    ErrorCode = "verify_failed",
                    Message = "USB-Freigabe konnte nicht bestätigt werden."
                };
            }

            try
            {
                await LoadUsbDevicesAsync(showNotification: false, applyAutoShare: false, useBusyIndicator: false);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "USB tray refresh failed after guest-initiated host share. BusId={BusId}", normalizedBusId);
            }

            Log.Information(
                "USB device shared for guest connect request. BusId={BusId}; GuestComputerName={GuestComputerName}; SourceVmId={SourceVmId}",
                normalizedBusId,
                string.IsNullOrWhiteSpace(guestComputerName) ? "unknown" : guestComputerName,
                string.IsNullOrWhiteSpace(sourceVmId) ? "unknown" : sourceVmId);

            return new HostUsbShareCommandResult
            {
                Success = true,
                AlreadyShared = false,
                BusId = normalizedBusId,
                ErrorCode = string.Empty,
                Message = "USB-Gerät wurde am Host freigegeben."
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex,
                "Guest-initiated host USB share failed. BusId={BusId}; GuestComputerName={GuestComputerName}; SourceVmId={SourceVmId}",
                normalizedBusId,
                string.IsNullOrWhiteSpace(guestComputerName) ? "unknown" : guestComputerName,
                string.IsNullOrWhiteSpace(sourceVmId) ? "unknown" : sourceVmId);

            return new HostUsbShareCommandResult
            {
                Success = false,
                AlreadyShared = false,
                BusId = normalizedBusId,
                ErrorCode = "bind_failed",
                Message = string.IsNullOrWhiteSpace(ex.Message) ? "USB-Freigabe fehlgeschlagen." : ex.Message.Trim()
            };
        }
        finally
        {
            if (gateEntered)
            {
                _usbTrayRefreshGate.Release();
            }
        }
    }

    public async Task<GuestVmNetworkOverviewResult> GetGuestVmNetworkOverviewAsync(
        GuestVmNetworkOverviewRequest request,
        CancellationToken cancellationToken)
    {
        var sourceVmId = (request?.SourceVmId ?? string.Empty).Trim();
        var guestComputerName = (request?.GuestComputerName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(sourceVmId) && string.IsNullOrWhiteSpace(guestComputerName))
        {
            return new GuestVmNetworkOverviewResult
            {
                Success = false,
                ErrorCode = "identity_missing",
                Message = "Guest-Identität fehlt."
            };
        }

        await _guestVmNetworkCommandGate.WaitAsync(cancellationToken);
        try
        {
            var resolution = await ResolveVmForGuestNetworkCommandAsync(sourceVmId, guestComputerName, cancellationToken);
            if (!resolution.Success)
            {
                return new GuestVmNetworkOverviewResult
                {
                    Success = false,
                    VmName = resolution.VmName,
                    VmId = resolution.VmId,
                    ErrorCode = resolution.ErrorCode,
                    Message = resolution.Message
                };
            }

            var adaptersTask = _hyperVService.GetVmNetworkAdaptersAsync(resolution.VmName, cancellationToken);
            var switchesTask = GetGuestVmNetworkSwitchesCachedAsync(cancellationToken);
            await Task.WhenAll(adaptersTask, switchesTask);

            var adapters = adaptersTask.Result;
            var normalizedAdapters = adapters
                .Select(adapter => new HostVmNetworkAdapterInfo
                {
                    Name = adapter.Name,
                    SwitchName = NormalizeSwitchDisplayName(adapter.SwitchName),
                    MacAddress = adapter.MacAddress,
                    IpAddresses = [.. adapter.IpAddresses]
                })
                .Where(adapter => !string.IsNullOrWhiteSpace((adapter.Name ?? string.Empty).Trim()))
                .GroupBy(adapter => (adapter.Name ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();

            foreach (var adapter in normalizedAdapters)
            {
                var tempAdapter = new HyperVVmNetworkAdapterInfo
                {
                    Name = adapter.Name,
                    SwitchName = adapter.SwitchName,
                    MacAddress = adapter.MacAddress,
                    IpAddresses = [.. adapter.IpAddresses]
                };

                ApplyGuestNetworkDiagnosticsToAdapter(tempAdapter);
                adapter.Ipv4Address = tempAdapter.Ipv4Address;
                adapter.Ipv4SubnetMask = tempAdapter.Ipv4SubnetMask;
                adapter.Ipv4Gateway = tempAdapter.Ipv4Gateway;
                adapter.GuestComputerName = tempAdapter.GuestComputerName;
            }

            var normalizedSwitches = switchesTask.Result;

            return new GuestVmNetworkOverviewResult
            {
                Success = true,
                VmName = resolution.VmName,
                VmId = resolution.VmId,
                ErrorCode = string.Empty,
                Message = "OK",
                Adapters = normalizedAdapters
                    .OrderBy(adapter => string.IsNullOrWhiteSpace(adapter.Name) ? "Network Adapter" : adapter.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                Switches = normalizedSwitches.ToList()
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex,
                "Guest-initiated VM network overview failed. GuestComputerName={GuestComputerName}; SourceVmId={SourceVmId}",
                string.IsNullOrWhiteSpace(guestComputerName) ? "unknown" : guestComputerName,
                string.IsNullOrWhiteSpace(sourceVmId) ? "unknown" : sourceVmId);

            return new GuestVmNetworkOverviewResult
            {
                Success = false,
                ErrorCode = "overview_failed",
                Message = string.IsNullOrWhiteSpace(ex.Message) ? "Netzwerkdaten konnten nicht geladen werden." : ex.Message.Trim()
            };
        }
        finally
        {
            _guestVmNetworkCommandGate.Release();
        }
    }

    public async Task<GuestVmNetworkSwitchCommandResult> SwitchGuestVmNetworkAdapterAsync(
        GuestVmNetworkSwitchCommandRequest request,
        CancellationToken cancellationToken)
    {
        var sourceVmId = (request?.SourceVmId ?? string.Empty).Trim();
        var guestComputerName = (request?.GuestComputerName ?? string.Empty).Trim();
        var adapterName = (request?.AdapterName ?? string.Empty).Trim();
        var switchName = (request?.SwitchName ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(adapterName) || string.IsNullOrWhiteSpace(switchName))
        {
            return new GuestVmNetworkSwitchCommandResult
            {
                Success = false,
                AdapterName = adapterName,
                SwitchName = switchName,
                ErrorCode = "invalid_request",
                Message = "Adapter- und Switch-Name sind erforderlich."
            };
        }

        await _guestVmNetworkCommandGate.WaitAsync(cancellationToken);
        try
        {
            var resolution = await ResolveVmForGuestNetworkCommandAsync(sourceVmId, guestComputerName, cancellationToken);
            if (!resolution.Success)
            {
                return new GuestVmNetworkSwitchCommandResult
                {
                    Success = false,
                    VmName = resolution.VmName,
                    VmId = resolution.VmId,
                    AdapterName = adapterName,
                    SwitchName = switchName,
                    ErrorCode = resolution.ErrorCode,
                    Message = resolution.Message
                };
            }

            var adapters = await _hyperVService.GetVmNetworkAdaptersAsync(resolution.VmName, cancellationToken);
            var targetAdapter = adapters.FirstOrDefault(adapter =>
                string.Equals((adapter.Name ?? string.Empty).Trim(), adapterName, StringComparison.OrdinalIgnoreCase));
            if (targetAdapter is null)
            {
                return new GuestVmNetworkSwitchCommandResult
                {
                    Success = false,
                    VmName = resolution.VmName,
                    VmId = resolution.VmId,
                    AdapterName = adapterName,
                    SwitchName = switchName,
                    ErrorCode = "adapter_not_found",
                    Message = $"Adapter '{adapterName}' wurde auf VM '{resolution.VmName}' nicht gefunden."
                };
            }

            await _hyperVService.ConnectVmNetworkAdapterAsync(resolution.VmName, switchName, targetAdapter.Name, cancellationToken);

            if (ShouldAutoRestartHnsAfterConnect(switchName))
            {
                try
                {
                    await _hnsService.RestartHnsElevatedAsync(cancellationToken);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex,
                        "HNS restart after guest-initiated switch change failed. VmName={VmName}; AdapterName={AdapterName}; SwitchName={SwitchName}",
                        resolution.VmName,
                        adapterName,
                        switchName);
                }
            }

            Log.Information(
                "Guest-initiated VM switch change applied. VmName={VmName}; VmId={VmId}; AdapterName={AdapterName}; SwitchName={SwitchName}; GuestComputerName={GuestComputerName}; SourceVmId={SourceVmId}",
                resolution.VmName,
                resolution.VmId,
                adapterName,
                switchName,
                string.IsNullOrWhiteSpace(guestComputerName) ? "unknown" : guestComputerName,
                string.IsNullOrWhiteSpace(sourceVmId) ? "unknown" : sourceVmId);

            // Keep host UI state consistent after guest-triggered switch changes.
            // This refresh updates the selected VM network/adapters menu in addition to tray/status chips.
            try
            {
                await RefreshVmStatusByNameAsync(resolution.VmName);
                NotifyTrayStateChanged();
            }
            catch (Exception ex)
            {
                Log.Debug(ex,
                    "Guest-initiated VM switch post-refresh failed. VmName={VmName}; AdapterName={AdapterName}; SwitchName={SwitchName}",
                    resolution.VmName,
                    adapterName,
                    switchName);
            }

            return new GuestVmNetworkSwitchCommandResult
            {
                Success = true,
                VmName = resolution.VmName,
                VmId = resolution.VmId,
                AdapterName = adapterName,
                SwitchName = switchName,
                ErrorCode = string.Empty,
                Message = "Switch erfolgreich umgestellt."
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex,
                "Guest-initiated VM switch change failed. GuestComputerName={GuestComputerName}; SourceVmId={SourceVmId}; AdapterName={AdapterName}; SwitchName={SwitchName}",
                string.IsNullOrWhiteSpace(guestComputerName) ? "unknown" : guestComputerName,
                string.IsNullOrWhiteSpace(sourceVmId) ? "unknown" : sourceVmId,
                adapterName,
                switchName);

            return new GuestVmNetworkSwitchCommandResult
            {
                Success = false,
                AdapterName = adapterName,
                SwitchName = switchName,
                ErrorCode = "switch_failed",
                Message = string.IsNullOrWhiteSpace(ex.Message) ? "Switch konnte nicht umgestellt werden." : ex.Message.Trim()
            };
        }
        finally
        {
            _guestVmNetworkCommandGate.Release();
        }
    }

    private async Task<GuestVmNetworkCommandVmResolution> ResolveVmForGuestNetworkCommandAsync(
        string sourceVmId,
        string guestComputerName,
        CancellationToken cancellationToken)
    {
        var normalizedSourceVmId = NormalizeVmId(sourceVmId);
        var normalizedGuestComputerName = guestComputerName.Trim();

        if (TryGetCachedGuestVmNetworkResolution(normalizedSourceVmId, normalizedGuestComputerName, out var cachedResolution))
        {
            return cachedResolution;
        }

        IReadOnlyList<HyperVVmInfo>? runtimeVms = null;

        if (!string.IsNullOrWhiteSpace(normalizedSourceVmId))
        {
            var vmFromConfig = AvailableVms.FirstOrDefault(vm =>
                !string.IsNullOrWhiteSpace(vm.VmId)
                && string.Equals(NormalizeVmId(vm.VmId), normalizedSourceVmId, StringComparison.OrdinalIgnoreCase));
            if (vmFromConfig is not null)
            {
                var resolution = new GuestVmNetworkCommandVmResolution(
                    Success: true,
                    VmName: vmFromConfig.Name,
                    VmId: vmFromConfig.VmId,
                    ErrorCode: string.Empty,
                    Message: string.Empty);
                UpdateCachedGuestVmNetworkResolution(normalizedSourceVmId, normalizedGuestComputerName, resolution);
                return resolution;
            }

            var vmFromVmIdLookup = await _hyperVService.GetVmByIdAsync(normalizedSourceVmId, cancellationToken);
            if (vmFromVmIdLookup is not null)
            {
                var resolution = new GuestVmNetworkCommandVmResolution(
                    Success: true,
                    VmName: vmFromVmIdLookup.Name,
                    VmId: vmFromVmIdLookup.VmId,
                    ErrorCode: string.Empty,
                    Message: string.Empty);
                UpdateCachedGuestVmNetworkResolution(normalizedSourceVmId, normalizedGuestComputerName, resolution);
                return resolution;
            }

            runtimeVms = await _hyperVService.GetVmsAsync(cancellationToken);
            var vmFromRuntime = runtimeVms.FirstOrDefault(vm =>
                !string.IsNullOrWhiteSpace(vm.VmId)
                && string.Equals(NormalizeVmId(vm.VmId), normalizedSourceVmId, StringComparison.OrdinalIgnoreCase));
            if (vmFromRuntime is not null)
            {
                var resolution = new GuestVmNetworkCommandVmResolution(
                    Success: true,
                    VmName: vmFromRuntime.Name,
                    VmId: vmFromRuntime.VmId,
                    ErrorCode: string.Empty,
                    Message: string.Empty);
                UpdateCachedGuestVmNetworkResolution(normalizedSourceVmId, normalizedGuestComputerName, resolution);
                return resolution;
            }
        }

        if (!string.IsNullOrWhiteSpace(normalizedGuestComputerName))
        {
            runtimeVms ??= await _hyperVService.GetVmsAsync(cancellationToken);
            var adaptersByVmName = await _hyperVService.GetAllVmNetworkAdaptersAsync(cancellationToken);

            var candidateVmNames = AvailableVms
                .Select(vm => vm.Name)
                .Concat(runtimeVms.Select(vm => vm.Name))
                .Where(static vmName => !string.IsNullOrWhiteSpace(vmName))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static vmName => vmName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var matchingVmNames = new List<string>();
            foreach (var vmName in candidateVmNames)
            {
                if (!adaptersByVmName.TryGetValue(vmName, out var adapters) || adapters.Count == 0)
                {
                    continue;
                }

                var matched = adapters.Any(adapter =>
                {
                    var copiedAdapter = new HyperVVmNetworkAdapterInfo
                    {
                        Name = adapter.Name,
                        SwitchName = adapter.SwitchName,
                        MacAddress = adapter.MacAddress,
                        IpAddresses = [.. adapter.IpAddresses]
                    };

                    ApplyGuestNetworkDiagnosticsToAdapter(copiedAdapter);
                    return !string.IsNullOrWhiteSpace(copiedAdapter.GuestComputerName)
                           && string.Equals(copiedAdapter.GuestComputerName.Trim(), normalizedGuestComputerName, StringComparison.OrdinalIgnoreCase);
                });

                if (matched)
                {
                    matchingVmNames.Add(vmName);
                }
            }

            if (matchingVmNames.Count == 1)
            {
                var resolvedVmName = matchingVmNames[0];
                var resolvedVmId = ResolveVmIdForName(resolvedVmName, runtimeVms);
                var resolution = new GuestVmNetworkCommandVmResolution(
                    Success: true,
                    VmName: resolvedVmName,
                    VmId: resolvedVmId,
                    ErrorCode: string.Empty,
                    Message: string.Empty);
                UpdateCachedGuestVmNetworkResolution(normalizedSourceVmId, normalizedGuestComputerName, resolution);
                return resolution;
            }

            if (matchingVmNames.Count > 1)
            {
                return new GuestVmNetworkCommandVmResolution(
                    Success: false,
                    VmName: string.Empty,
                    VmId: string.Empty,
                    ErrorCode: "ambiguous_guest",
                    Message: $"Guest '{normalizedGuestComputerName}' passt zu mehreren VMs ({string.Join(", ", matchingVmNames)}). Bitte SourceVmId senden.");
            }
        }

        return new GuestVmNetworkCommandVmResolution(
            Success: false,
            VmName: string.Empty,
            VmId: string.Empty,
            ErrorCode: "vm_not_found",
            Message: string.IsNullOrWhiteSpace(normalizedGuestComputerName)
                ? "Zu SourceVmId wurde keine VM gefunden."
                : $"Keine passende VM für Guest '{normalizedGuestComputerName}' gefunden.");
    }

    private string ResolveVmIdForName(string vmName, IReadOnlyList<HyperVVmInfo>? runtimeVms)
    {
        var normalizedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedVmName))
        {
            return string.Empty;
        }

        var configuredVm = AvailableVms.FirstOrDefault(vm =>
            string.Equals((vm.Name ?? string.Empty).Trim(), normalizedVmName, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(configuredVm?.VmId))
        {
            return configuredVm!.VmId.Trim();
        }

        var runtimeVm = runtimeVms?.FirstOrDefault(vm =>
            string.Equals((vm.Name ?? string.Empty).Trim(), normalizedVmName, StringComparison.OrdinalIgnoreCase));
        return (runtimeVm?.VmId ?? string.Empty).Trim();
    }

    private bool TryGetCachedGuestVmNetworkResolution(
        string sourceVmId,
        string guestComputerName,
        out GuestVmNetworkCommandVmResolution resolution)
    {
        resolution = default!;

        if (_cachedGuestVmResolution is null)
        {
            return false;
        }

        if ((DateTimeOffset.UtcNow - _cachedGuestVmResolutionAtUtc) > GuestVmNetworkResolutionCacheTtl)
        {
            return false;
        }

        var sourceMatch = !string.IsNullOrWhiteSpace(sourceVmId)
                          && string.Equals(sourceVmId, _cachedGuestVmResolutionSourceVmId, StringComparison.OrdinalIgnoreCase);
        var guestMatch = !string.IsNullOrWhiteSpace(guestComputerName)
                         && string.Equals(guestComputerName, _cachedGuestVmResolutionGuestComputerName, StringComparison.OrdinalIgnoreCase);

        if (!sourceMatch && !guestMatch)
        {
            return false;
        }

        resolution = _cachedGuestVmResolution;
        return true;
    }

    private void UpdateCachedGuestVmNetworkResolution(
        string sourceVmId,
        string guestComputerName,
        GuestVmNetworkCommandVmResolution resolution)
    {
        if (!resolution.Success)
        {
            return;
        }

        _cachedGuestVmResolution = resolution;
        _cachedGuestVmResolutionSourceVmId = sourceVmId;
        _cachedGuestVmResolutionGuestComputerName = guestComputerName;
        _cachedGuestVmResolutionAtUtc = DateTimeOffset.UtcNow;
    }

    private async Task<IReadOnlyList<HostVmSwitchInfo>> GetGuestVmNetworkSwitchesCachedAsync(CancellationToken cancellationToken)
    {
        var age = DateTimeOffset.UtcNow - _cachedGuestVmNetworkSwitchesAtUtc;
        if (_cachedGuestVmNetworkSwitches.Count > 0 && age <= GuestVmNetworkSwitchCacheTtl)
        {
            return _cachedGuestVmNetworkSwitches;
        }

        var switches = await _hyperVService.GetVmSwitchesAsync(cancellationToken);
        var normalizedSwitches = switches
            .Select(vmSwitch => new HostVmSwitchInfo
            {
                Name = (vmSwitch.Name ?? string.Empty).Trim(),
                SwitchType = (vmSwitch.SwitchType ?? string.Empty).Trim(),
                NetAdapterInterfaceDescription = (vmSwitch.NetAdapterInterfaceDescription ?? string.Empty).Trim()
            })
            .Where(vmSwitch => !string.IsNullOrWhiteSpace(vmSwitch.Name))
            .OrderBy(vmSwitch => vmSwitch.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _cachedGuestVmNetworkSwitches = normalizedSwitches;
        _cachedGuestVmNetworkSwitchesAtUtc = DateTimeOffset.UtcNow;
        return _cachedGuestVmNetworkSwitches;
    }

    private sealed record GuestVmNetworkCommandVmResolution(
        bool Success,
        string VmName,
        string VmId,
        string ErrorCode,
        string Message);

    public async Task RefreshTrayDataAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            var token = _lifetimeCancellation.Token;
            await RefreshTrayVmRuntimeStatesAsync(token);

            var switches = await _hyperVService.GetVmSwitchesAsync(token);
            AvailableSwitches.Clear();
            foreach (var vmSwitch in switches.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
            {
                AvailableSwitches.Add(vmSwitch);
            }

            AreSwitchesLoaded = true;
            SyncSelectedSwitchWithCurrentVm(showNotificationOnMissingSwitch: false);
            NotifyTrayStateChanged();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Tray runtime refresh failed.");
        }
    }

    private async Task RefreshTrayVmRuntimeStatesAsync(CancellationToken token)
    {
        var targetVmNames = new List<string>();
        if (_trayVmNames.Count > 0)
        {
            targetVmNames.AddRange(_trayVmNames.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()));
        }

        if (SelectedVm is not null && !string.IsNullOrWhiteSpace(SelectedVm.Name))
        {
            targetVmNames.Add(SelectedVm.Name.Trim());
        }

        if (!string.IsNullOrWhiteSpace(DefaultVmName))
        {
            targetVmNames.Add(DefaultVmName.Trim());
        }

        var dedupedTargetVmNames = targetVmNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (dedupedTargetVmNames.Count == 0 || dedupedTargetVmNames.Count > TrayScopedVmRefreshMaxCount)
        {
            var runtimeVms = await _hyperVService.GetVmsAsync(token);
            UpdateVmRuntimeStates(runtimeVms);
            return;
        }

        foreach (var vmName in dedupedTargetVmNames)
        {
            HyperVVmInfo? runtimeVm = null;
            try
            {
                runtimeVm = await _hyperVService.GetVmAsync(vmName, token);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Tray VM runtime refresh for single VM failed. VmName={VmName}", vmName);
            }

            var existingVm = AvailableVms.FirstOrDefault(vm =>
                string.Equals(vm.Name, vmName, StringComparison.OrdinalIgnoreCase));

            if (runtimeVm is not null)
            {
                UpdateSingleVmRuntimeState(runtimeVm);
            }
            else if (existingVm is not null)
            {
                existingVm.RuntimeState = "Nicht gefunden";
                existingVm.RuntimeSwitchName = NotConnectedSwitchDisplay;
            }
        }

        if (SelectedVm is null)
        {
            SelectedVmState = "Unbekannt";
            SelectedVmCurrentSwitch = NotConnectedSwitchDisplay;
        }
        else
        {
            SelectedVmState = string.IsNullOrWhiteSpace(SelectedVm.RuntimeState) ? "Unbekannt" : SelectedVm.RuntimeState;
            SelectedVmCurrentSwitch = NormalizeSwitchDisplayName(SelectedVm.RuntimeSwitchName);
        }

        NotifyTrayStateChanged();
    }

    public Task ReloadTrayDataAsync()
    {
        return ReloadConfigAsync();
    }

    public async Task StartVmFromTrayAsync(string vmName)
    {
        await ExecuteBusyActionAsync($"VM '{vmName}' wird gestartet...", async token =>
        {
            await _hyperVService.StartVmAsync(vmName, token);
            AddNotification($"VM '{vmName}' gestartet.", "Success");

            if (UiOpenConsoleAfterVmStart)
            {
                await OpenVmConsoleAfterStartAsync(vmName, token);
                AddNotification($"Konsole für '{vmName}' geöffnet.", "Info");
            }
        });
        await RefreshVmStatusByNameAsync(vmName);
    }

    public async Task StopVmFromTrayAsync(string vmName)
    {
        await ExecuteBusyActionAsync($"VM '{vmName}' wird gestoppt...", async token =>
        {
            await _hyperVService.StopVmGracefulAsync(vmName, token);
            AddNotification($"VM '{vmName}' graceful gestoppt.", "Success");
        });
        await RefreshVmStatusByNameAsync(vmName);
    }

    public async Task OpenConsoleFromTrayAsync(string vmName)
    {
        await ExecuteBusyActionAsync($"Konsole für '{vmName}' wird geöffnet...", async token =>
        {
            await _hyperVService.OpenVmConnectAsync(vmName, VmConnectComputerName, ShouldOpenConsoleWithSessionEdit(vmName), token);
            AddNotification($"Konsole für '{vmName}' geöffnet.", "Info");
        });
    }

    public async Task CreateSnapshotFromTrayAsync(string vmName)
    {
        var checkpointName = $"checkpoint-{DateTime.Now:yyyyMMdd-HHmmss}";

        await ExecuteBusyActionAsync($"Checkpoint für '{vmName}' wird erstellt...", async token =>
        {
            await _hyperVService.CreateCheckpointAsync(vmName, checkpointName, null, token);
            AddNotification($"Checkpoint '{checkpointName}' für '{vmName}' erstellt.", "Success");
        });
    }

    public async Task<IReadOnlyList<HyperVVmNetworkAdapterInfo>> GetVmNetworkAdaptersForTrayAsync(string vmName)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            return [];
        }

        var normalizedVmName = vmName.Trim();

        if (SelectedVm is not null
            && string.Equals(SelectedVm.Name, normalizedVmName, StringComparison.OrdinalIgnoreCase)
            && AvailableVmNetworkAdapters.Count > 0)
        {
            return NormalizeVmNetworkAdapters(AvailableVmNetworkAdapters)
                .Select(adapter => new HyperVVmNetworkAdapterInfo
                {
                    Name = adapter.Name,
                    SwitchName = adapter.SwitchName,
                    MacAddress = adapter.MacAddress,
                    IpAddresses = [.. adapter.IpAddresses],
                    Ipv4Address = adapter.Ipv4Address,
                    Ipv4SubnetMask = adapter.Ipv4SubnetMask,
                    Ipv4Gateway = adapter.Ipv4Gateway,
                    GuestComputerName = adapter.GuestComputerName
                })
                .ToList();
        }

        if (TryGetFreshVmNetworkAdapterRuntimeCache(normalizedVmName, out var cachedRuntimeAdapters))
        {
            return cachedRuntimeAdapters
                .Select(adapter => new HyperVVmNetworkAdapterInfo
                {
                    Name = adapter.Name,
                    SwitchName = adapter.SwitchName,
                    MacAddress = adapter.MacAddress,
                    IpAddresses = [.. adapter.IpAddresses],
                    Ipv4Address = adapter.Ipv4Address,
                    Ipv4SubnetMask = adapter.Ipv4SubnetMask,
                    Ipv4Gateway = adapter.Ipv4Gateway,
                    GuestComputerName = adapter.GuestComputerName
                })
                .ToList();
        }

        if (TryGetStartupCachedVmNetworkAdapters(normalizedVmName, out var cachedStartupAdapters))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var live = await _hyperVService.GetVmNetworkAdaptersAsync(normalizedVmName, _lifetimeCancellation.Token);
                    var normalizedLive = NormalizeVmNetworkAdapters(live);
                    UpdateVmNetworkAdapterRuntimeCache(normalizedVmName, normalizedLive);
                    UpdateStartupReadCache(vmNetworkAdaptersVmName: normalizedVmName, vmNetworkAdapters: normalizedLive);
                }
                catch
                {
                }
            });

            return cachedStartupAdapters
                .Select(adapter => new HyperVVmNetworkAdapterInfo
                {
                    Name = adapter.Name,
                    SwitchName = adapter.SwitchName,
                    MacAddress = adapter.MacAddress,
                    IpAddresses = [.. adapter.IpAddresses],
                    Ipv4Address = adapter.Ipv4Address,
                    Ipv4SubnetMask = adapter.Ipv4SubnetMask,
                    Ipv4Gateway = adapter.Ipv4Gateway,
                    GuestComputerName = adapter.GuestComputerName
                })
                .ToList();
        }

        try
        {
            var adapters = await _hyperVService.GetVmNetworkAdaptersAsync(normalizedVmName, CancellationToken.None);
            var normalized = NormalizeVmNetworkAdapters(adapters);
            UpdateVmNetworkAdapterRuntimeCache(normalizedVmName, normalized);
            UpdateStartupReadCache(vmNetworkAdaptersVmName: normalizedVmName, vmNetworkAdapters: normalized);

            return normalized
                .Select(adapter => new HyperVVmNetworkAdapterInfo
                {
                    Name = adapter.Name,
                    SwitchName = adapter.SwitchName,
                    MacAddress = adapter.MacAddress,
                    IpAddresses = [.. adapter.IpAddresses],
                    Ipv4Address = adapter.Ipv4Address,
                    Ipv4SubnetMask = adapter.Ipv4SubnetMask,
                    Ipv4Gateway = adapter.Ipv4Gateway,
                    GuestComputerName = adapter.GuestComputerName
                })
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Konnte Netzwerkadapter für Tray-Control-Center nicht laden: {VmName}", normalizedVmName);
            return [];
        }
    }

    public Task ConnectVmSwitchFromTrayAsync(string vmName, string switchName)
    {
        return ConnectVmSwitchFromTrayAsync(vmName, switchName, null);
    }

    public async Task ConnectVmSwitchFromTrayAsync(string vmName, string switchName, string? adapterName)
    {
        await ExecuteBusyActionAsync($"'{vmName}' wird mit '{switchName}' verbunden...", async token =>
        {
            string? trayAdapterName = null;
            var vmConfig = AvailableVms.FirstOrDefault(vm => string.Equals(vm.Name, vmName, StringComparison.OrdinalIgnoreCase));
            var configuredAdapterName = vmConfig?.TrayAdapterName?.Trim();
            var requestedAdapterName = adapterName?.Trim();

            IReadOnlyList<HyperVVmNetworkAdapterInfo>? adapters = null;

            if (!string.IsNullOrWhiteSpace(requestedAdapterName)
                || !string.IsNullOrWhiteSpace(configuredAdapterName))
            {
                adapters = await _hyperVService.GetVmNetworkAdaptersAsync(vmName, token);
            }

            if (!string.IsNullOrWhiteSpace(requestedAdapterName))
            {
                var requestedExists = adapters?.Any(adapter =>
                    string.Equals(adapter.Name, requestedAdapterName, StringComparison.OrdinalIgnoreCase)) == true;

                if (requestedExists)
                {
                    trayAdapterName = requestedAdapterName;
                }
                else
                {
                    AddNotification($"Gewählter Adapter '{requestedAdapterName}' für '{vmName}' wurde nicht gefunden. Fallback auf Standard-Verhalten.", "Warning");
                }
            }

            if (string.IsNullOrWhiteSpace(trayAdapterName)
                && !string.IsNullOrWhiteSpace(configuredAdapterName))
            {
                var exists = adapters?.Any(adapter => string.Equals(adapter.Name, configuredAdapterName, StringComparison.OrdinalIgnoreCase)) == true;

                if (exists)
                {
                    trayAdapterName = configuredAdapterName;
                }
                else
                {
                    AddNotification($"Konfigurierter Tray-Adapter '{configuredAdapterName}' für '{vmName}' wurde nicht gefunden. Fallback auf Standard-Verhalten.", "Warning");
                }
            }

            await _hyperVService.ConnectVmNetworkAdapterAsync(vmName, switchName, trayAdapterName, token);
            ApplyTraySwitchSelectionLocally(vmName, switchName, trayAdapterName, adapters);

            if (string.IsNullOrWhiteSpace(trayAdapterName))
            {
                AddNotification($"'{vmName}' mit '{switchName}' verbunden.", "Success");
            }
            else
            {
                AddNotification($"'{vmName}' Adapter '{trayAdapterName}' mit '{switchName}' verbunden.", "Success");
            }

            if (ShouldAutoRestartHnsAfterConnect(switchName))
            {
                var hnsResult = await _hnsService.RestartHnsElevatedAsync(token);
                AddNotification(
                    hnsResult.Success ? hnsResult.Message : $"HNS Neustart fehlgeschlagen: {hnsResult.Message}",
                    hnsResult.Success ? "Success" : "Error");
            }
        });

        await RefreshVmStatusByNameAsync(vmName);
    }

    private void ApplyTraySwitchSelectionLocally(string vmName, string switchName, string? adapterName, IReadOnlyList<HyperVVmNetworkAdapterInfo>? knownAdapters = null)
    {
        if (string.IsNullOrWhiteSpace(vmName) || string.IsNullOrWhiteSpace(switchName))
        {
            return;
        }

        var normalizedVmName = vmName.Trim();
        var normalizedSwitchName = NormalizeSwitchDisplayName(switchName);
        var normalizedAdapterName = (adapterName ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(normalizedAdapterName) && knownAdapters?.Count == 1)
        {
            normalizedAdapterName = (knownAdapters[0].Name ?? string.Empty).Trim();
        }

        var vmEntry = AvailableVms.FirstOrDefault(vm =>
            string.Equals(vm.Name, normalizedVmName, StringComparison.OrdinalIgnoreCase));
        if (vmEntry is not null)
        {
            vmEntry.RuntimeSwitchName = normalizedSwitchName;
        }

        if (SelectedVm is null || !string.Equals(SelectedVm.Name, normalizedVmName, StringComparison.OrdinalIgnoreCase))
        {
            NotifyTrayStateChanged();
            return;
        }

        if (string.IsNullOrWhiteSpace(normalizedAdapterName) && AvailableVmNetworkAdapters.Count == 1)
        {
            normalizedAdapterName = (AvailableVmNetworkAdapters[0].Name ?? string.Empty).Trim();
        }

        if (!string.IsNullOrWhiteSpace(normalizedAdapterName))
        {
            var matchingAdapter = AvailableVmNetworkAdapters.FirstOrDefault(adapter =>
                string.Equals(adapter.Name, normalizedAdapterName, StringComparison.OrdinalIgnoreCase));
            if (matchingAdapter is not null)
            {
                matchingAdapter.SwitchName = normalizedSwitchName;
                if (SelectedVmNetworkAdapter is null
                    || string.Equals(SelectedVmNetworkAdapter.Name, matchingAdapter.Name, StringComparison.OrdinalIgnoreCase))
                {
                    SelectedVmNetworkAdapter = matchingAdapter;
                }
            }
        }

        SelectedVmCurrentSwitch = normalizedSwitchName;
        OnPropertyChanged(nameof(SelectedVmAdapterSwitchDisplay));
        SyncSelectedSwitchWithCurrentVm(showNotificationOnMissingSwitch: false);
        NotifyTrayStateChanged();
    }

    public async Task DisconnectVmSwitchFromTrayAsync(string vmName)
    {
        await ExecuteBusyActionAsync($"'{vmName}' wird vom Switch getrennt...", async token =>
        {
            string? trayAdapterName = null;
            var vmConfig = AvailableVms.FirstOrDefault(vm => string.Equals(vm.Name, vmName, StringComparison.OrdinalIgnoreCase));
            var configuredAdapterName = vmConfig?.TrayAdapterName?.Trim();

            if (!string.IsNullOrWhiteSpace(configuredAdapterName))
            {
                var adapters = await _hyperVService.GetVmNetworkAdaptersAsync(vmName, token);
                var exists = adapters.Any(adapter => string.Equals(adapter.Name, configuredAdapterName, StringComparison.OrdinalIgnoreCase));

                if (exists)
                {
                    trayAdapterName = configuredAdapterName;
                }
                else
                {
                    AddNotification($"Konfigurierter Tray-Adapter '{configuredAdapterName}' für '{vmName}' wurde nicht gefunden. Fallback auf Standard-Verhalten.", "Warning");
                }
            }

            await _hyperVService.DisconnectVmNetworkAdapterAsync(vmName, trayAdapterName, token);

            if (string.IsNullOrWhiteSpace(trayAdapterName))
            {
                AddNotification($"'{vmName}' vom Switch getrennt.", "Success");
            }
            else
            {
                AddNotification($"'{vmName}' Adapter '{trayAdapterName}' vom Switch getrennt.", "Success");
            }
        });

        await RefreshVmStatusByNameAsync(vmName);
    }

    public async Task<IReadOnlyList<HostNetworkAdapterInfo>> GetHostNetworkAdaptersWithUplinkAsync()
    {
        if (TryReadStartupReadCache(out var cachedSnapshot)
            && DateTimeOffset.UtcNow - cachedSnapshot.CapturedAtUtc <= StartupReadCacheMaxAge
            && cachedSnapshot.HostNetworkAdapters.Count > 0)
        {
            AddNotification($"{cachedSnapshot.HostNetworkAdapters.Count} Host-Netzwerkkarte(n) aus Cache geladen. Live-Refresh läuft im Hintergrund.", "Info");
            _ = WarmHostNetworkAdapterCacheAsync();
            return cachedSnapshot.HostNetworkAdapters;
        }

        if (IsBusy)
        {
            AddNotification("Bitte warten, ein anderer Vorgang läuft noch.", "Info");
            return [];
        }

        var adapters = Array.Empty<HostNetworkAdapterInfo>();

        await ExecuteBusyActionAsync("Host-Netzwerkdaten werden geladen...", async token =>
        {
            var result = await _hyperVService.GetHostNetworkAdaptersWithUplinkAsync(token);
            adapters = result
                .OrderByDescending(item => !string.IsNullOrWhiteSpace(item.Gateway))
                .ThenBy(item => item.AdapterName, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            UpdateStartupReadCache(hostNetworkAdapters: adapters);
        }, showNotificationOnErrorOnly: true);

        if (adapters.Length == 0)
        {
            AddNotification("Keine Host-Netzwerkkarten gefunden.", "Warning");
            return adapters;
        }

        AddNotification($"{adapters.Length} Host-Netzwerkkarte(n) geladen.", "Info");
        return adapters;
    }

    private async Task WarmHostNetworkAdapterCacheAsync()
    {
        try
        {
            var result = await _hyperVService.GetHostNetworkAdaptersWithUplinkAsync(_lifetimeCancellation.Token);
            var ordered = result
                .OrderByDescending(item => !string.IsNullOrWhiteSpace(item.Gateway))
                .ThenBy(item => item.AdapterName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            UpdateStartupReadCache(hostNetworkAdapters: ordered);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Host network adapter cache warm-up failed.");
        }
    }

    private bool TryReadStartupReadCache(out StartupReadCacheSnapshot snapshot)
    {
        snapshot = new StartupReadCacheSnapshot();

        try
        {
            lock (_startupReadCacheSync)
            {
                if (_startupReadCacheSnapshot is not null)
                {
                    snapshot = CloneStartupReadCacheSnapshot(_startupReadCacheSnapshot);
                    return true;
                }

                var path = GetStartupReadCachePath();
                if (!File.Exists(path))
                {
                    return false;
                }

                var json = File.ReadAllText(path);
                var parsed = JsonSerializer.Deserialize<StartupReadCacheSnapshot>(json);
                if (parsed is null || !string.Equals(parsed.SchemaVersion, StartupReadCacheSchemaVersion, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                _startupReadCacheSnapshot = CloneStartupReadCacheSnapshot(parsed);
                _startupReadCacheVmFingerprint = BuildVmSnapshotFingerprint(_startupReadCacheSnapshot.Vms);
                snapshot = CloneStartupReadCacheSnapshot(_startupReadCacheSnapshot);
                return true;
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Failed to read startup cache.");
            return false;
        }
    }

    private void UpdateStartupReadCache(
        IReadOnlyList<HyperVVmInfo>? vms = null,
        IReadOnlyList<HyperVSwitchInfo>? switches = null,
        IReadOnlyList<HostNetworkAdapterInfo>? hostNetworkAdapters = null,
        string? vmNetworkAdaptersVmName = null,
        IReadOnlyList<HyperVVmNetworkAdapterInfo>? vmNetworkAdapters = null,
        string? checkpointVmName = null,
        IReadOnlyList<HyperVCheckpointInfo>? vmCheckpoints = null)
    {
        try
        {
            var snapshot = TryReadStartupReadCache(out var current)
                ? current
                : new StartupReadCacheSnapshot();

            snapshot.SchemaVersion = StartupReadCacheSchemaVersion;
            snapshot.CapturedAtUtc = DateTimeOffset.UtcNow;
            snapshot.VmNetworkAdapters ??= [];
            snapshot.VmCheckpoints ??= [];

            if (vms is not null)
            {
                snapshot.Vms = vms
                    .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            if (switches is not null)
            {
                snapshot.Switches = switches
                    .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            if (hostNetworkAdapters is not null)
            {
                snapshot.HostNetworkAdapters = hostNetworkAdapters
                    .OrderByDescending(item => !string.IsNullOrWhiteSpace(item.Gateway))
                    .ThenBy(item => item.AdapterName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            if (!string.IsNullOrWhiteSpace(vmNetworkAdaptersVmName) && vmNetworkAdapters is not null)
            {
                snapshot.VmNetworkAdapters.RemoveAll(entry =>
                    string.Equals(entry.VmName, vmNetworkAdaptersVmName, StringComparison.OrdinalIgnoreCase));

                snapshot.VmNetworkAdapters.Add(new VmNetworkAdapterCacheEntry
                {
                    VmName = vmNetworkAdaptersVmName,
                    CachedAtUtc = DateTimeOffset.UtcNow,
                    Adapters = NormalizeVmNetworkAdapters(vmNetworkAdapters)
                        .Select(adapter => new HyperVVmNetworkAdapterInfo
                        {
                            Name = adapter.Name,
                            SwitchName = adapter.SwitchName,
                            MacAddress = adapter.MacAddress,
                            IpAddresses = [.. adapter.IpAddresses],
                            Ipv4Address = adapter.Ipv4Address,
                            Ipv4SubnetMask = adapter.Ipv4SubnetMask,
                            Ipv4Gateway = adapter.Ipv4Gateway,
                            GuestComputerName = adapter.GuestComputerName
                        })
                        .ToList()
                });

                snapshot.VmNetworkAdapters = snapshot.VmNetworkAdapters
                    .OrderByDescending(entry => entry.CachedAtUtc)
                    .Take(128)
                    .ToList();
            }

            if (!string.IsNullOrWhiteSpace(checkpointVmName) && vmCheckpoints is not null)
            {
                snapshot.VmCheckpoints.RemoveAll(entry =>
                    string.Equals(entry.VmName, checkpointVmName, StringComparison.OrdinalIgnoreCase));

                snapshot.VmCheckpoints.Add(new VmCheckpointCacheEntry
                {
                    VmName = checkpointVmName,
                    CachedAtUtc = DateTimeOffset.UtcNow,
                    Checkpoints = vmCheckpoints
                        .OrderByDescending(item => item.Created)
                        .ThenByDescending(item => item.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(CloneCheckpointInfo)
                        .ToList()
                });

                snapshot.VmCheckpoints = snapshot.VmCheckpoints
                    .OrderByDescending(entry => entry.CachedAtUtc)
                    .Take(96)
                    .ToList();
            }

            var path = GetStartupReadCachePath();
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(snapshot);
            lock (_startupReadCacheSync)
            {
                File.WriteAllText(path, json);
                _startupReadCacheSnapshot = CloneStartupReadCacheSnapshot(snapshot);
                _startupReadCacheVmFingerprint = BuildVmSnapshotFingerprint(_startupReadCacheSnapshot.Vms);
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Failed to update startup cache.");
        }
    }

    private bool TryGetFreshStartupVmCacheSnapshot(out IReadOnlyList<HyperVVmInfo> vms)
    {
        vms = [];

        if (!TryReadStartupReadCache(out var startupCache))
        {
            return false;
        }

        if (DateTimeOffset.UtcNow - startupCache.CapturedAtUtc > StartupReadCacheMaxAge)
        {
            return false;
        }

        if (startupCache.Vms.Count == 0)
        {
            return false;
        }

        vms = startupCache.Vms
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(CloneHyperVVmInfo)
            .ToList();
        return true;
    }

    private bool TryPersistStartupVmCacheIfChanged(IReadOnlyList<HyperVVmInfo> vms)
    {
        var currentFingerprint = BuildVmSnapshotFingerprint(vms);
        if (string.Equals(currentFingerprint, _startupReadCacheVmFingerprint, StringComparison.Ordinal))
        {
            return false;
        }

        UpdateStartupReadCache(vms: vms);
        return true;
    }

    private static string BuildVmSnapshotFingerprint(IReadOnlyList<HyperVVmInfo> vms)
    {
        if (vms.Count == 0)
        {
            return "empty";
        }

        var builder = new StringBuilder(vms.Count * 64);
        foreach (var vm in vms.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append((vm.Name ?? string.Empty).Trim()).Append('|')
                .Append((vm.VmId ?? string.Empty).Trim()).Append('|')
                .Append((vm.State ?? string.Empty).Trim()).Append('|')
                .Append((vm.CurrentSwitchName ?? string.Empty).Trim()).Append('|')
                .Append(vm.HasMountedIso ? '1' : '0').Append('|')
                .Append((vm.MountedIsoPath ?? string.Empty).Trim()).Append(';');
        }

        return builder.ToString();
    }

    public async Task<bool> SetHostNetworkProfileCategoryAsync(string? adapterName, string category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            AddNotification("Netzprofil konnte nicht gesetzt werden: Kategorie fehlt.", "Warning");
            return false;
        }

        var normalizedCategory = category.Trim() switch
        {
            "Private" => "Private",
            "Public" => "Public",
            _ => string.Empty
        };

        if (string.IsNullOrWhiteSpace(normalizedCategory))
        {
            AddNotification("Netzprofil konnte nicht gesetzt werden: nur Private oder Public sind erlaubt.", "Warning");
            return false;
        }

        var updated = false;
        await ExecuteBusyActionAsync("Host-Netzprofil wird geändert...", async token =>
        {
            await _hyperVService.SetHostNetworkProfileCategoryAsync(adapterName ?? string.Empty, normalizedCategory, token);
            await RefreshHostNetworkProfileAsync();

            var targetText = string.IsNullOrWhiteSpace(adapterName)
                ? "aktive Host-Netzprofile"
                : $"Netzprofil von '{adapterName}'";

            if (string.Equals(HostNetworkProfileCategory, normalizedCategory, StringComparison.OrdinalIgnoreCase))
            {
                var categoryText = normalizedCategory == "Private" ? "Privat" : "Öffentlich";
                AddNotification($"{targetText} auf '{categoryText}' gesetzt.", "Success");
                updated = true;
            }
            else
            {
                AddNotification(
                    "Host-Netzprofil wurde nicht umgestellt. Häufige Ursache: aktives Domänenprofil oder Gruppenrichtlinie.",
                    "Warning");
                updated = false;
            }
        }, showNotificationOnErrorOnly: true);

        return updated;
    }

    private async Task RefreshVmStatusByNameAsync(string vmName)
    {
        var normalizedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedVmName))
        {
            return;
        }

        InvalidateVmNetworkAdapterRuntimeCache(normalizedVmName);

        var currentSelectedVm = SelectedVm;

        SetSelectedVmInternal(AvailableVms.FirstOrDefault(vm =>
                                string.Equals(vm.Name, normalizedVmName, StringComparison.OrdinalIgnoreCase))
                            ?? currentSelectedVm);

        await RefreshVmStatusAsync();

        if (SelectedVm is not null
            && string.Equals(SelectedVm.Name, normalizedVmName, StringComparison.OrdinalIgnoreCase))
        {
            await RefreshSelectedVmNetworkSelectionFromLiveAsync(
                normalizedVmName,
                SelectedVmNetworkAdapter?.Name,
                showNotificationOnMissingSwitch: false);
        }
    }

    private void InvalidateVmNetworkAdapterRuntimeCache(string vmName)
    {
        var normalizedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedVmName))
        {
            return;
        }

        _vmNetworkAdaptersRuntimeCacheByVmName.Remove(normalizedVmName);

        lock (_vmNetworkLiveRefreshSync)
        {
            _vmNetworkLiveRefreshPendingByVmName.Remove(normalizedVmName);
            _vmNetworkLiveRefreshLastStartedByVmName.Remove(normalizedVmName);
        }
    }

    public void ConfigureResourceMonitoring(bool enabled, int intervalMs, int historyMinutes, int historySize)
    {
        lock (_resourceMonitorSync)
        {
            _monitorEnabled = enabled;
            _monitorIntervalMs = intervalMs switch
            {
                500 => 500,
                1000 => 1000,
                2000 => 2000,
                5000 => 5000,
                _ => 1000
            };
            _monitorHistoryMinutes = Math.Clamp(historyMinutes, 1, 30);
            _monitorHistorySize = Math.Clamp(historySize, 30, 3600);

            TrimHistoryQueue(_hostCpuHistory);
            TrimHistoryQueue(_hostRamPressureHistory);

            foreach (var state in _vmMonitorStates.Values)
            {
                TrimHistoryQueue(state.CpuHistory);
                TrimHistoryQueue(state.RamPressureHistory);
            }
        }

        ResourceMonitorVersion++;
    }

    public void UpdateHostResourceMonitoring(double cpuPercent, double ramUsedGb, double ramTotalGb)
    {
        lock (_resourceMonitorSync)
        {
            _hostCpuPercent = Math.Clamp(cpuPercent, 0d, 100d);
            _hostRamUsedGb = Math.Max(0d, ramUsedGb);
            _hostRamTotalGb = Math.Max(0d, ramTotalGb);
            _lastHostResourceSampleUtc = DateTimeOffset.UtcNow;

            EnqueueHistory(_hostCpuHistory, _hostCpuPercent);
            var pressure = _hostRamTotalGb <= 0 ? 0 : (_hostRamUsedGb / _hostRamTotalGb) * 100d;
            EnqueueHistory(_hostRamPressureHistory, Math.Clamp(pressure, 0d, 100d));
        }

        ResourceMonitorVersion++;
    }

    public void UpdateGuestResourceMonitoring(ResourceMonitorPacket packet)
    {
        if (packet is null || string.IsNullOrWhiteSpace(packet.Vm))
        {
            return;
        }

        lock (_resourceMonitorSync)
        {
            var now = DateTimeOffset.UtcNow;
            var vmName = ResolveVmNameForMonitorPacket(packet.Vm, packet.SourceVmId);
            if (!_vmMonitorStates.TryGetValue(vmName, out var state))
            {
                state = new VmResourceMonitorRuntimeState
                {
                    VmName = vmName
                };
                _vmMonitorStates[vmName] = state;
            }

            state.GuestCpuPercent = Math.Clamp(packet.Cpu, 0d, 100d);
            state.GuestRamUsedGb = Math.Max(0d, packet.RamUsed);
            state.GuestRamTotalGb = Math.Max(0d, packet.RamTotal);
            state.LastGuestSeenUtc = now;

            ApplyPreferredMonitorSource(state, isVmRunning: true, now, enqueueHistory: true);
        }

        ApplyVmMonitorStateToVmDefinitions();
        ResourceMonitorVersion++;
    }

    public async Task RefreshHostVmResourceMonitoringAsync(CancellationToken token)
    {
        IReadOnlyList<VmHostResourcePacket> packets;
        try
        {
            packets = await _hyperVService.GetVmHostResourceMetricsAsync(token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Host VM monitor sampling failed.");
            return;
        }

        UpdateHostVmResourceMonitoring(packets);
    }

    public void UpdateHostVmResourceMonitoring(IReadOnlyList<VmHostResourcePacket> packets)
    {
        lock (_resourceMonitorSync)
        {
            var now = DateTimeOffset.UtcNow;
            var packetByVmName = new Dictionary<string, VmHostResourcePacket>(StringComparer.OrdinalIgnoreCase);

            foreach (var packet in packets ?? [])
            {
                if (packet is null)
                {
                    continue;
                }

                var vmName = ResolveVmNameForHostPacket(packet);
                if (string.IsNullOrWhiteSpace(vmName))
                {
                    continue;
                }

                packetByVmName[vmName] = packet;

                if (!_vmMonitorStates.TryGetValue(vmName, out var state))
                {
                    state = new VmResourceMonitorRuntimeState
                    {
                        VmName = vmName
                    };
                    _vmMonitorStates[vmName] = state;
                }

                state.HostCpuPercent = Math.Clamp(packet.CpuPercent, 0d, 100d);
                state.HostRamUsedGb = Math.Max(0d, packet.RamUsedGb);
                state.HostRamTotalGb = Math.Max(state.HostRamUsedGb, Math.Max(0d, packet.RamTotalGb));
                state.LastHostSeenUtc = now;
            }

            foreach (var vm in AvailableVms)
            {
                if (!_vmMonitorStates.TryGetValue(vm.Name, out var state))
                {
                    state = new VmResourceMonitorRuntimeState
                    {
                        VmName = vm.Name
                    };
                    _vmMonitorStates[vm.Name] = state;
                }

                if (packetByVmName.ContainsKey(vm.Name))
                {
                    ApplyPreferredMonitorSource(state, IsRunningState(vm.RuntimeState), now, enqueueHistory: true);
                }
            }
        }

        ApplyVmMonitorStateToVmDefinitions();
        ResourceMonitorVersion++;
    }

    private string ResolveVmNameForHostPacket(VmHostResourcePacket packet)
    {
        var vmNameById = ResolveVmNameByVmId(packet.VmId);
        if (!string.IsNullOrWhiteSpace(vmNameById))
        {
            return vmNameById;
        }

        var vmName = (packet.VmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(vmName))
        {
            return string.Empty;
        }

        var vmByName = AvailableVms.FirstOrDefault(vm =>
            string.Equals(vm.Name, vmName, StringComparison.OrdinalIgnoreCase));
        if (vmByName is not null)
        {
            return vmByName.Name;
        }

        return vmName;
    }

    private string ResolveVmNameByVmId(string? vmId)
    {
        var normalizedVmId = (vmId ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedVmId))
        {
            return string.Empty;
        }

        var vmById = AvailableVms.FirstOrDefault(vm =>
            !string.IsNullOrWhiteSpace(vm.VmId)
            && string.Equals(vm.VmId, normalizedVmId, StringComparison.OrdinalIgnoreCase));

        return vmById?.Name ?? string.Empty;
    }

    private void ApplyPreferredMonitorSource(VmResourceMonitorRuntimeState state, bool isVmRunning, DateTimeOffset now, bool enqueueHistory)
    {
        if (!isVmRunning)
        {
            state.State = "Guest nicht erreichbar";
            state.ActiveSource = "none";
            return;
        }

        var guestFresh = (now - state.LastGuestSeenUtc) <= TimeSpan.FromMilliseconds(Math.Max(_monitorIntervalMs * 3, (int)MonitorAgentTimeout.TotalMilliseconds));
        var hostFresh = (now - state.LastHostSeenUtc) <= TimeSpan.FromMilliseconds(Math.Max(_monitorIntervalMs * 4, (int)HostMonitorTimeout.TotalMilliseconds));

        if (guestFresh)
        {
            state.State = "Connected";
            state.ActiveSource = "guest";
            state.CpuPercent = state.GuestCpuPercent;
            state.RamUsedGb = state.GuestRamUsedGb;
            state.RamTotalGb = state.GuestRamTotalGb;
        }
        else if (hostFresh)
        {
            state.State = "Connected";
            state.ActiveSource = "host";
            state.CpuPercent = state.HostCpuPercent;
            state.RamUsedGb = state.HostRamUsedGb;
            state.RamTotalGb = state.HostRamTotalGb;
        }
        else
        {
            state.State = "Guest nicht erreichbar";
            state.ActiveSource = "none";
            return;
        }

        if (!enqueueHistory)
        {
            return;
        }

        EnqueueHistory(state.CpuHistory, state.CpuPercent);
        var pressure = state.RamTotalGb <= 0 ? 0 : (state.RamUsedGb / state.RamTotalGb) * 100d;
        EnqueueHistory(state.RamPressureHistory, Math.Clamp(pressure, 0d, 100d));
    }

    private string ResolveVmNameForMonitorPacket(string rawPacketVmName, string? sourceVmId)
    {
        var normalizedVmId = (sourceVmId ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(normalizedVmId))
        {
            var byVmId = AvailableVms.FirstOrDefault(vm =>
                !string.IsNullOrWhiteSpace(vm.VmId)
                && string.Equals(vm.VmId, normalizedVmId, StringComparison.OrdinalIgnoreCase));
            if (byVmId is not null)
            {
                return byVmId.Name;
            }
        }

        var normalized = (rawPacketVmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return string.Empty;
        }

        var exactByName = AvailableVms.FirstOrDefault(vm =>
            string.Equals(vm.Name, normalized, StringComparison.OrdinalIgnoreCase));
        if (exactByName is not null)
        {
            return exactByName.Name;
        }

        var exactByLabel = AvailableVms.FirstOrDefault(vm =>
            !string.IsNullOrWhiteSpace(vm.Label)
            && string.Equals(vm.Label, normalized, StringComparison.OrdinalIgnoreCase));
        if (exactByLabel is not null)
        {
            return exactByLabel.Name;
        }

        var byDisplayLabel = AvailableVms.FirstOrDefault(vm =>
            !string.IsNullOrWhiteSpace(vm.DisplayLabel)
            && (string.Equals(vm.DisplayLabel, normalized, StringComparison.OrdinalIgnoreCase)
                || vm.DisplayLabel.EndsWith(" - " + normalized, StringComparison.OrdinalIgnoreCase)
                || vm.DisplayLabel.StartsWith(normalized + " - ", StringComparison.OrdinalIgnoreCase)));
        if (byDisplayLabel is not null)
        {
            return byDisplayLabel.Name;
        }

        // Guest monitor packets often carry the guest computer name, not the Hyper-V VM name.
        // If there is exactly one running VM, bind the packet to that VM.
        var runningVms = AvailableVms
            .Where(vm => IsRunningState(vm.RuntimeState))
            .ToList();

        if (runningVms.Count == 1)
        {
            return runningVms[0].Name;
        }

        // If multiple are running, prefer currently selected running VM as best-effort mapping.
        if (SelectedVm is not null
            && IsRunningState(SelectedVm.RuntimeState)
            && runningVms.Any(vm => string.Equals(vm.Name, SelectedVm.Name, StringComparison.OrdinalIgnoreCase)))
        {
            return SelectedVm.Name;
        }

        return normalized;
    }

    public ResourceMonitorSnapshot GetResourceMonitorSnapshot()
    {
        lock (_resourceMonitorSync)
        {
            EnsureFreshHostResourceSampleIfNeeded();

            List<VmResourceMonitorSnapshot> vmStates;
            try
            {
                vmStates = AvailableVms
                    .Select(vm =>
                    {
                        if (!_vmMonitorStates.TryGetValue(vm.Name, out var state))
                        {
                            state = new VmResourceMonitorRuntimeState
                            {
                                VmName = vm.Name,
                                State = "Guest nicht erreichbar"
                            };
                        }

                        var pressure = state.RamTotalGb <= 0 ? 0 : (state.RamUsedGb / state.RamTotalGb) * 100d;

                        return new VmResourceMonitorSnapshot
                        {
                            VmName = vm.DisplayLabel,
                            State = state.State,
                            ActiveSource = state.ActiveSource,
                            CpuPercent = state.CpuPercent,
                            RamUsedGb = state.RamUsedGb,
                            RamTotalGb = state.RamTotalGb,
                            GuestCpuPercent = state.LastGuestSeenUtc == DateTimeOffset.MinValue ? null : state.GuestCpuPercent,
                            GuestRamUsedGb = state.LastGuestSeenUtc == DateTimeOffset.MinValue ? null : state.GuestRamUsedGb,
                            GuestRamTotalGb = state.LastGuestSeenUtc == DateTimeOffset.MinValue ? null : state.GuestRamTotalGb,
                            HostCpuPercent = state.LastHostSeenUtc == DateTimeOffset.MinValue ? null : state.HostCpuPercent,
                            HostRamUsedGb = state.LastHostSeenUtc == DateTimeOffset.MinValue ? null : state.HostRamUsedGb,
                            HostRamTotalGb = state.LastHostSeenUtc == DateTimeOffset.MinValue ? null : state.HostRamTotalGb,
                            RamPressurePercent = Math.Clamp(pressure, 0d, 100d),
                            CpuHistory = state.CpuHistory.ToArray(),
                            RamPressureHistory = state.RamPressureHistory.ToArray()
                        };
                    })
                    .ToList();
            }
            catch (Exception ex)
            {
                // Keep host metrics live even if VM collection changes concurrently during a snapshot tick.
                Log.Debug(ex, "Resource monitor snapshot VM projection failed; using VM monitor-state fallback.");

                vmStates = _vmMonitorStates.Values
                    .Select(state =>
                    {
                        var pressure = state.RamTotalGb <= 0 ? 0 : (state.RamUsedGb / state.RamTotalGb) * 100d;
                        return new VmResourceMonitorSnapshot
                        {
                            VmName = state.VmName,
                            State = state.State,
                            ActiveSource = state.ActiveSource,
                            CpuPercent = state.CpuPercent,
                            RamUsedGb = state.RamUsedGb,
                            RamTotalGb = state.RamTotalGb,
                            GuestCpuPercent = state.LastGuestSeenUtc == DateTimeOffset.MinValue ? null : state.GuestCpuPercent,
                            GuestRamUsedGb = state.LastGuestSeenUtc == DateTimeOffset.MinValue ? null : state.GuestRamUsedGb,
                            GuestRamTotalGb = state.LastGuestSeenUtc == DateTimeOffset.MinValue ? null : state.GuestRamTotalGb,
                            HostCpuPercent = state.LastHostSeenUtc == DateTimeOffset.MinValue ? null : state.HostCpuPercent,
                            HostRamUsedGb = state.LastHostSeenUtc == DateTimeOffset.MinValue ? null : state.HostRamUsedGb,
                            HostRamTotalGb = state.LastHostSeenUtc == DateTimeOffset.MinValue ? null : state.HostRamTotalGb,
                            RamPressurePercent = Math.Clamp(pressure, 0d, 100d),
                            CpuHistory = state.CpuHistory.ToArray(),
                            RamPressureHistory = state.RamPressureHistory.ToArray()
                        };
                    })
                    .OrderBy(item => item.VmName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            var hostPressure = _hostRamTotalGb <= 0 ? 0 : (_hostRamUsedGb / _hostRamTotalGb) * 100d;

            return new ResourceMonitorSnapshot
            {
                Enabled = _monitorEnabled,
                IntervalMs = _monitorIntervalMs,
                HistorySize = _monitorHistorySize,
                HostCpuPercent = _hostCpuPercent,
                HostRamUsedGb = _hostRamUsedGb,
                HostRamTotalGb = _hostRamTotalGb,
                HostRamPressurePercent = Math.Clamp(hostPressure, 0d, 100d),
                HostCpuHistory = _hostCpuHistory.ToArray(),
                HostRamPressureHistory = _hostRamPressureHistory.ToArray(),
                VmSnapshots = vmStates
            };
        }
    }

    private void EnsureFreshHostResourceSampleIfNeeded()
    {
        var now = DateTimeOffset.UtcNow;
        var maxAge = TimeSpan.FromMilliseconds(Math.Clamp(_monitorIntervalMs, 500, 5000) * 2);
        if ((now - _lastHostResourceSampleUtc) <= maxAge)
        {
            return;
        }

        try
        {
            var (cpu, ramUsed, ramTotal) = _resourceMonitorHostSampler.Sample();
            _hostCpuPercent = Math.Clamp(cpu, 0d, 100d);
            _hostRamUsedGb = Math.Max(0d, ramUsed);
            _hostRamTotalGb = Math.Max(0d, ramTotal);

            EnqueueHistory(_hostCpuHistory, _hostCpuPercent);
            var pressure = _hostRamTotalGb <= 0 ? 0 : (_hostRamUsedGb / _hostRamTotalGb) * 100d;
            EnqueueHistory(_hostRamPressureHistory, Math.Clamp(pressure, 0d, 100d));
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Fallback host resource sampling failed during snapshot retrieval.");
        }
        finally
        {
            _lastHostResourceSampleUtc = now;
        }
    }

    public void ReconcileVmMonitoringRuntimeStates()
    {
        lock (_resourceMonitorSync)
        {
            var now = DateTimeOffset.UtcNow;

            foreach (var vm in AvailableVms)
            {
                if (!_vmMonitorStates.TryGetValue(vm.Name, out var state))
                {
                    state = new VmResourceMonitorRuntimeState
                    {
                        VmName = vm.Name
                    };
                    _vmMonitorStates[vm.Name] = state;
                }

                if (!IsRunningState(vm.RuntimeState))
                {
                    ApplyPreferredMonitorSource(state, isVmRunning: false, now, enqueueHistory: false);
                }
                else
                {
                    ApplyPreferredMonitorSource(state, isVmRunning: true, now, enqueueHistory: false);
                }
            }

            var validNames = AvailableVms.Select(vm => vm.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var staleKeys = _vmMonitorStates.Keys.Where(key => !validNames.Contains(key)).ToList();
            foreach (var staleKey in staleKeys)
            {
                _vmMonitorStates.Remove(staleKey);
            }
        }

        ApplyVmMonitorStateToVmDefinitions();
        ResourceMonitorVersion++;
    }

    private void ApplyVmMonitorStateToVmDefinitions()
    {
        lock (_resourceMonitorSync)
        {
            foreach (var vm in AvailableVms)
            {
                if (!_vmMonitorStates.TryGetValue(vm.Name, out var state))
                {
                    vm.MonitorStateText = "Guest nicht erreichbar";
                    vm.MonitorCpuText = "CPU -";
                    vm.MonitorRamText = "RAM -";
                    continue;
                }

                if (!string.Equals(state.State, "Connected", StringComparison.OrdinalIgnoreCase))
                {
                    vm.MonitorStateText = "Guest nicht erreichbar";
                    vm.MonitorCpuText = "CPU -";
                    vm.MonitorRamText = "RAM -";
                    continue;
                }

                vm.MonitorStateText = "Connected";
                vm.MonitorCpuText = $"CPU {state.CpuPercent:0.#}%";
                vm.MonitorRamText = $"RAM {state.RamUsedGb:0.0}GB";
            }
        }
    }

    private void EnqueueHistory(Queue<double> queue, double value)
    {
        queue.Enqueue(value);
        TrimHistoryQueue(queue);
    }

    private void TrimHistoryQueue(Queue<double> queue)
    {
        while (queue.Count > _monitorHistorySize)
        {
            queue.Dequeue();
        }
    }

    public async Task<bool> RenameVmByNameAsync(string? vmName, string? newVmName)
    {
        var currentName = (vmName ?? string.Empty).Trim();
        var targetName = (newVmName ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(currentName) || string.IsNullOrWhiteSpace(targetName))
        {
            AddNotification("VM umbenennen abgebrochen: Name fehlt.", "Warning");
            return false;
        }

        if (string.Equals(currentName, targetName, StringComparison.OrdinalIgnoreCase))
        {
            AddNotification("VM umbenennen abgebrochen: Neuer Name ist identisch.", "Info");
            return false;
        }

        if (AvailableVms.Any(vm => !string.Equals(vm.Name, currentName, StringComparison.OrdinalIgnoreCase)
                                   && string.Equals(vm.Name, targetName, StringComparison.OrdinalIgnoreCase)))
        {
            AddNotification($"VM umbenennen abgebrochen: '{targetName}' existiert bereits.", "Warning");
            return false;
        }

        var renamed = false;
        await ExecuteBusyActionAsync($"VM '{currentName}' wird umbenannt...", async token =>
        {
            await _hyperVService.RenameVmAsync(currentName, targetName, token);
            RenameVmReferencesInState(currentName, targetName);
            AddNotification($"VM '{currentName}' wurde zu '{targetName}' umbenannt.", "Success");
            renamed = true;
        }, showNotificationOnErrorOnly: true);

        if (!renamed)
        {
            return false;
        }

        await LoadVmsFromHyperVAsync();
        await RefreshVmStatusByNameAsync(targetName);
        NotifyTrayStateChanged();
        MarkConfigDirty();
        return true;
    }

    public async Task<VmComputeSettingsInfo?> GetVmComputeSettingsAsync(string? vmName)
    {
        var resolvedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(resolvedVmName))
        {
            return null;
        }

        try
        {
            return await _hyperVService.GetVmComputeSettingsAsync(resolvedVmName, _lifetimeCancellation.Token);
        }
        catch (Exception ex)
        {
            AddNotification($"CPU/RAM-Konfiguration konnte nicht geladen werden: {ex.Message}", "Error");
            return null;
        }
    }

    public async Task<bool> UpdateVmComputeResourcesAsync(string? vmName, int cpuCount, int startupMemoryGb)
    {
        var resolvedVmName = (vmName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(resolvedVmName))
        {
            AddNotification("CPU/RAM-Konfiguration abgebrochen: VM-Name fehlt.", "Warning");
            return false;
        }

        var vm = AvailableVms.FirstOrDefault(item => string.Equals(item.Name, resolvedVmName, StringComparison.OrdinalIgnoreCase));
        var runtimeState = vm?.RuntimeState ?? string.Empty;
        if (!IsVmStoppedForComputeSettings(runtimeState))
        {
            AddNotification(
                $"CPU/RAM-Änderung nur bei gestoppter VM möglich. Aktueller Status von '{resolvedVmName}': {runtimeState}.",
                "Warning");
            return false;
        }

        var limits = await GetVmComputeSettingsAsync(resolvedVmName);
        if (limits is null)
        {
            return false;
        }

        var normalizedCpu = Math.Clamp(cpuCount, limits.MinCpuCount, limits.MaxCpuCount);
        var normalizedMemoryGb = Math.Clamp(startupMemoryGb, limits.MinStartupMemoryGb, limits.MaxStartupMemoryGb);
        var updated = false;

        await ExecuteBusyActionAsync($"CPU/RAM für '{resolvedVmName}' wird aktualisiert...", async token =>
        {
            await _hyperVService.SetVmComputeSettingsAsync(resolvedVmName, normalizedCpu, normalizedMemoryGb, token);
            AddNotification($"'{resolvedVmName}' aktualisiert: {normalizedCpu} vCPU, {normalizedMemoryGb} GB RAM.", "Success");
            updated = true;
        }, showNotificationOnErrorOnly: true);

        if (updated)
        {
            await RefreshVmStatusByNameAsync(resolvedVmName);
        }

        return updated;
    }

    private static bool IsVmStoppedForComputeSettings(string? state)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return false;
        }

        return state.Contains("Off", StringComparison.OrdinalIgnoreCase)
               || state.Contains("Aus", StringComparison.OrdinalIgnoreCase)
               || state.Contains("Stopped", StringComparison.OrdinalIgnoreCase)
               || state.Contains("Heruntergefahren", StringComparison.OrdinalIgnoreCase)
               || state.Contains("Ausgeschaltet", StringComparison.OrdinalIgnoreCase);
    }

    private void RenameVmReferencesInState(string oldName, string newName)
    {
        if (string.Equals(DefaultVmName, oldName, StringComparison.OrdinalIgnoreCase))
        {
            DefaultVmName = newName;
        }

        if (string.Equals(LastSelectedVmName, oldName, StringComparison.OrdinalIgnoreCase))
        {
            LastSelectedVmName = newName;
        }

        for (var i = 0; i < _trayVmNames.Count; i++)
        {
            if (string.Equals(_trayVmNames[i], oldName, StringComparison.OrdinalIgnoreCase))
            {
                _trayVmNames[i] = newName;
            }
        }

        _trayVmNames = NormalizeTrayVmNames(_trayVmNames);

        if (_configuredVmDefinitions.TryGetValue(oldName, out var configured))
        {
            _configuredVmDefinitions.Remove(oldName);
            configured.Name = newName;
            if (string.Equals(configured.Label, oldName, StringComparison.OrdinalIgnoreCase))
            {
                configured.Label = newName;
            }

            _configuredVmDefinitions[newName] = configured;
        }

        foreach (var vm in AvailableVms)
        {
            if (!string.Equals(vm.Name, oldName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            vm.Name = newName;
            if (string.Equals(vm.Label, oldName, StringComparison.OrdinalIgnoreCase))
            {
                vm.Label = newName;
            }
        }

        if (SelectedVm is not null && string.Equals(SelectedVm.Name, oldName, StringComparison.OrdinalIgnoreCase))
        {
            SelectedVm.Name = newName;
        }

        if (SelectedVmForConfig is not null && string.Equals(SelectedVmForConfig.Name, oldName, StringComparison.OrdinalIgnoreCase))
        {
            SelectedVmForConfig.Name = newName;
        }

        if (SelectedDefaultVmForConfig is not null && string.Equals(SelectedDefaultVmForConfig.Name, oldName, StringComparison.OrdinalIgnoreCase))
        {
            SelectedDefaultVmForConfig.Name = newName;
        }
    }

    private void SetSelectedVmInternal(VmDefinition? vm)
    {
        _selectedVmChangeSuppressionDepth++;
        try
        {
            SelectedVm = vm;
        }
        finally
        {
            _selectedVmChangeSuppressionDepth--;
        }
    }

    private async Task ReloadConfigAsync()
    {
        SuppressVmOffUsbAutoDetach(VmOffDetachTransientSuppressionAfterReload, "reload-config");
        SuppressGuestDisconnectUsbAutoDetach(GuestDisconnectDetachTransientSuppressionAfterReload, "reload-config");

        await ExecuteBusyActionAsync("Konfiguration wird neu geladen...", _ =>
        {
            var configResult = _configService.LoadOrCreate(_configPath);
            var config = configResult.Config;
            var previousSelectionName = SelectedVm?.Name;

            _configChangeSuppressionDepth++;
            try
            {
                WindowTitle = "HyperTool";
                ConfigurationNotice = configResult.Notice;
                HnsEnabled = config.Hns.Enabled;
                HnsAutoRestartAfterDefaultSwitch = config.Hns.AutoRestartAfterDefaultSwitch;
                HnsAutoRestartAfterAnyConnect = config.Hns.AutoRestartAfterAnyConnect;
                DefaultVmName = config.DefaultVmName;
                LastSelectedVmName = config.LastSelectedVmName;
                VmConnectComputerName = NormalizeVmConnectComputerName(config.VmConnectComputerName);
                UiEnableTrayIcon = true;
                UiEnableTrayMenu = config.Ui.EnableTrayMenu;
                UiStartMinimized = config.Ui.StartMinimized;
                UiStartWithWindows = config.Ui.StartWithWindows;
                UiOpenConsoleAfterVmStart = config.Ui.OpenConsoleAfterVmStart;
                UiRestoreNumLockAfterVmStart = config.Ui.RestoreNumLockAfterVmStart;
                UiDebugLoggingEnabled = config.Ui.DebugLoggingEnabled;
                _lastAppliedDebugLoggingEnabled = UiDebugLoggingEnabled;
                _uiNumLockWatcherIntervalSeconds = Math.Clamp(config.Ui.NumLockWatcherIntervalSeconds, 5, 600);
                UiOpenVmConnectWithSessionEdit = config.Ui.OpenVmConnectWithSessionEdit;
                UiTheme = NormalizeUiTheme(config.Ui.Theme);
                ApplyConfiguredVmDefinitions(config.Vms);
                _trayVmNames = NormalizeTrayVmNames(config.Ui.TrayVmNames);
                UpdateCheckOnStartup = config.Update.CheckOnStartup;
                GithubOwner = config.Update.GitHubOwner;
                GithubRepo = config.Update.GitHubRepo;
                DefaultVmImportDestinationPath = config.DefaultVmImportDestinationPath?.Trim() ?? string.Empty;
                _monitorEnabled = config.Monitoring.Enabled;
                _monitorIntervalMs = config.Monitoring.IntervalMs;
                _monitorHistoryMinutes = config.Monitoring.GraphHistoryMinutes;
                _monitorHistorySize = config.Monitoring.GraphHistorySize;
                LoadCheckpointDescriptionOverrides(config);
                _usbAutoShareDeviceKeys.Clear();
                foreach (var key in config.Usb.AutoShareDeviceKeys)
                {
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        _usbAutoShareDeviceKeys.Add(key.Trim());
                    }
                }
                _usbHardwareIdentityMigrationCompleted = config.Usb.HardwareIdentityMigrationCompleted;
                _usbConfigResetMigrationApplied = config.Usb.UsbConfigResetMigrationApplied;
                ApplyConfiguredSharedFolders(config.SharedFolders.HostDefinitions);

                if (!_usbConfigResetMigrationApplied)
                {
                    _usbAutoShareDeviceKeys.Clear();
                    _usbDeviceMetadataByKey.Clear();
                    _usbMetadataBusAliasByKey.Clear();
                    _usbMetadataBusAliasExpiresUtc.Clear();
                    _usbHardwareIdentityMigrationCompleted = true;
                    _usbConfigResetMigrationApplied = true;
                    PersistUsbAutoShareConfig();
                    AddNotification("USB-Konfiguration wurde für das neue Mapping einmalig zurückgesetzt. Bitte Auto-Share und Kommentare neu setzen.", "Info");
                    ShowUsbResetMigrationInfoOnce();
                }

                var removedLegacyUsbKeysOnReload = PurgeLegacyUsbBusIdKeysInMemory();
                if (removedLegacyUsbKeysOnReload)
                {
                    PersistUsbAutoShareConfig();
                }

                _suppressUsbAutoShareToggleHandling = true;
                _suppressUsbGuestBlockToggleHandling = true;
                try
                {
                    SelectedUsbDeviceAutoShareEnabled = SelectedUsbDevice is not null
                        && IsUsbAutoShareEnabledForDevice(SelectedUsbDevice);
                    SelectedUsbDeviceGuestAccessBlocked = SelectedUsbDevice is not null
                        && SelectedUsbDevice.IsGuestConnectionBlocked;
                }
                finally
                {
                    _suppressUsbAutoShareToggleHandling = false;
                    _suppressUsbGuestBlockToggleHandling = false;
                }
            }
            finally
            {
                _configChangeSuppressionDepth--;
            }

            if (string.IsNullOrWhiteSpace(LastSelectedVmName) && !string.IsNullOrWhiteSpace(previousSelectionName))
            {
                LastSelectedVmName = previousSelectionName;
            }

            AddNotification("Konfiguration neu geladen.", "Info");
            return Task.CompletedTask;
        });

        await LoadVmsFromHyperVAsync();
        await RefreshSwitchesAsync();
        await RefreshUsbDevicesFromTrayAsync();
        NotifyTrayStateChanged();
        MarkConfigClean();
    }

    public void SuppressVmOffUsbAutoDetach(TimeSpan duration, string reason = "manual")
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        var untilUtc = DateTimeOffset.UtcNow.Add(duration);
        if (untilUtc > _suppressVmOffUsbAutoDetachUntilUtc)
        {
            _suppressVmOffUsbAutoDetachUntilUtc = untilUtc;
        }

        Log.Debug(
            "VM-off USB auto-detach suppression extended. Reason={Reason}; UntilUtc={UntilUtc}; DurationSeconds={DurationSeconds}",
            reason,
            _suppressVmOffUsbAutoDetachUntilUtc,
            (int)Math.Max(1, Math.Round(duration.TotalSeconds)));
    }

    private bool IsVmOffUsbAutoDetachSuppressed(out int remainingSeconds)
    {
        var remaining = _suppressVmOffUsbAutoDetachUntilUtc - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            remainingSeconds = 0;
            return false;
        }

        remainingSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
        return true;
    }

    private void LogVmOffDetachSuppressionHeartbeat(int activeLoopbackCount, int remainingSeconds)
    {
        var now = DateTimeOffset.UtcNow;
        _suppressedVmOffDetachLogCount++;

        if ((now - _lastVmOffDetachSuppressionLogUtc) < VmOffDetachSuppressionLogInterval)
        {
            return;
        }

        Log.Debug(
            "VM-off USB auto-detach temporarily suppressed. ActiveLoopbackCount={Count}; RemainingSeconds={RemainingSeconds}; SuppressedLogCount={SuppressedLogCount}",
            activeLoopbackCount,
            remainingSeconds,
            Math.Max(0, _suppressedVmOffDetachLogCount - 1));

        _lastVmOffDetachSuppressionLogUtc = now;
        _suppressedVmOffDetachLogCount = 0;
    }

    public void SuppressGuestDisconnectUsbAutoDetach(TimeSpan duration, string reason = "manual")
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        var untilUtc = DateTimeOffset.UtcNow.Add(duration);
        if (untilUtc > _suppressGuestDisconnectUsbAutoDetachUntilUtc)
        {
            _suppressGuestDisconnectUsbAutoDetachUntilUtc = untilUtc;
        }

        Log.Debug(
            "Guest-disconnect USB auto-detach suppression extended. Reason={Reason}; UntilUtc={UntilUtc}; DurationSeconds={DurationSeconds}",
            reason,
            _suppressGuestDisconnectUsbAutoDetachUntilUtc,
            (int)Math.Max(1, Math.Round(duration.TotalSeconds)));
    }

    private bool IsGuestDisconnectUsbAutoDetachSuppressed(out int remainingSeconds)
    {
        var remaining = _suppressGuestDisconnectUsbAutoDetachUntilUtc - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            remainingSeconds = 0;
            return false;
        }

        remainingSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
        return true;
    }

    private void ApplyConfiguredVmDefinitions(IEnumerable<VmDefinition>? configuredVms)
    {
        _configuredVmDefinitions.Clear();

        if (configuredVms is null)
        {
            return;
        }

        foreach (var vm in configuredVms)
        {
            if (vm is null || string.IsNullOrWhiteSpace(vm.Name))
            {
                continue;
            }

            var vmName = vm.Name.Trim();
            _configuredVmDefinitions[vmName] = new VmDefinition
            {
                Name = vmName,
                Label = string.IsNullOrWhiteSpace(vm.Label) ? vmName : vm.Label.Trim(),
                TrayAdapterName = vm.TrayAdapterName?.Trim() ?? string.Empty,
                OpenConsoleWithSessionEdit = vm.OpenConsoleWithSessionEdit
            };
        }
    }

    private void ApplyConfiguredSharedFolders(IEnumerable<HostSharedFolderDefinition>? sharedFolders)
    {
        HostSharedFolders.Clear();

        if (sharedFolders is null)
        {
            return;
        }

        foreach (var folder in sharedFolders)
        {
            if (folder is null)
            {
                continue;
            }

            var normalized = NormalizeSharedFolderDefinition(folder);
            if (string.IsNullOrWhiteSpace(normalized.LocalPath)
                || string.IsNullOrWhiteSpace(normalized.ShareName))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(normalized.Id))
            {
                normalized.Id = Guid.NewGuid().ToString("N");
            }

            HostSharedFolders.Add(normalized);
        }

        LogHostDebug("host.sharedfolders.config.applied Count={Count}", HostSharedFolders.Count);
    }

    private static HostSharedFolderDefinition NormalizeSharedFolderDefinition(HostSharedFolderDefinition definition)
    {
        return new HostSharedFolderDefinition
        {
            Id = (definition.Id ?? string.Empty).Trim(),
            Label = (definition.Label ?? string.Empty).Trim(),
            LocalPath = (definition.LocalPath ?? string.Empty).Trim(),
            ShareName = (definition.ShareName ?? string.Empty).Trim(),
            Enabled = definition.Enabled,
            ReadOnly = definition.ReadOnly
        };
    }

    private static HostSharedFolderDefinition CloneSharedFolderDefinition(HostSharedFolderDefinition definition)
    {
        return new HostSharedFolderDefinition
        {
            Id = definition.Id,
            Label = definition.Label,
            LocalPath = definition.LocalPath,
            ShareName = definition.ShareName,
            Enabled = definition.Enabled,
            ReadOnly = definition.ReadOnly
        };
    }

    private static List<string> NormalizeTrayVmNames(IEnumerable<string>? vmNames)
    {
        if (vmNames is null)
        {
            return [];
        }

        return vmNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task UnshareAllSharedUsbOnShutdownAsync(bool detachOnlyDuringSessionEnding = false)
    {
        _usbIpService.SetShutdownCleanupMode(true);
        try
        {
            if (IsBusy)
            {
                try
                {
                    await _usbIpService.ShutdownElevatedSessionAsync(CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Log.Debug(ex, "Elevated USB session could not be closed during shutdown while busy.");
                }

                return;
            }

            await UnshareAllSharedUsbAsync(
                timeout: TimeSpan.FromSeconds(20),
                successMessage: "Beim Beenden wurden {0} USB-Freigabe(n) entfernt.",
                failedMessage: "Beim Beenden konnten {0} USB-Freigabe(n) nicht entfernt werden.",
                logContext: "shutdown",
                detachOnly: detachOnlyDuringSessionEnding);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "USB-Freigaben konnten beim Beenden nicht vollständig entfernt werden.");
        }
        finally
        {
            try
            {
                await _usbIpService.ShutdownElevatedSessionAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Elevated USB session could not be closed during shutdown cleanup.");
            }

            _usbIpService.SetShutdownCleanupMode(false);
        }
    }

    public void SetUsbShutdownCleanupMode(bool enabled)
    {
        _usbIpService.SetShutdownCleanupMode(enabled);
    }

    private async Task UnshareAllSharedUsbAsync(TimeSpan timeout, string successMessage, string failedMessage, string logContext, bool detachOnly = false)
    {
        using var cts = new CancellationTokenSource(timeout);
        IReadOnlyList<UsbIpDeviceInfo> devices;
        try
        {
            devices = await _usbIpService.GetDevicesAsync(cts.Token);
        }
        catch (Exception ex) when (IsUsbRuntimeMissing(ex.Message))
        {
            Log.Information("USB-Unshare übersprungen ({Context}): usbipd-win nicht verfügbar.", logContext);
            UsbRuntimeAvailable = false;
            UsbRuntimeHintText = "USB-Funktion deaktiviert: usbipd-win ist nicht installiert. Quelle: https://github.com/dorssel/usbipd-win";
            return;
        }

        var sharedDevices = devices.Where(device => device.IsShared).ToList();

        if (sharedDevices.Count == 0)
        {
            return;
        }

        var attachedBusIds = sharedDevices
            .Where(device => device.IsAttached && !string.IsNullOrWhiteSpace(device.BusId))
            .Select(device => device.BusId.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var released = 0;
        var failed = 0;
        var expectedShutdownDisconnects = 0;
        var failureSummaryByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        static string buildFailureKey(Exception ex, string stage)
        {
            var message = (ex.Message ?? string.Empty).Trim();
            if (message.Length > 180)
            {
                message = message[..180];
            }

            return $"{stage}|{ex.GetType().Name}|{message}";
        }

        void addFailureSummary(Exception ex, string stage)
        {
            var key = buildFailureKey(ex, stage);
            if (!failureSummaryByKey.TryAdd(key, 1))
            {
                failureSummaryByKey[key]++;
            }
        }

        foreach (var busId in attachedBusIds)
        {
            try
            {
                await _usbIpService.DetachAsync(busId, cts.Token);
            }
            catch (Exception ex)
            {
                if (string.Equals(logContext, "shutdown", StringComparison.OrdinalIgnoreCase)
                    && IsExpectedUsbDisconnectDuringShutdown(ex))
                {
                    expectedShutdownDisconnects++;
                    continue;
                }

                failed++;
                addFailureSummary(ex, "detach");
            }
        }

        if (attachedBusIds.Count > 0)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(350), cts.Token);
            }
            catch
            {
            }
        }

        if (!detachOnly)
        {
            foreach (var device in sharedDevices)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(device.BusId))
                    {
                        await _usbIpService.UnbindAsync(device.BusId, cts.Token);
                    }
                    else if (!string.IsNullOrWhiteSpace(device.PersistedGuid))
                    {
                        await _usbIpService.UnbindByPersistedGuidAsync(device.PersistedGuid, cts.Token);
                    }
                    else
                    {
                        failed++;
                        continue;
                    }

                    released++;
                }
                catch (Exception ex)
                {
                    if (string.Equals(logContext, "shutdown", StringComparison.OrdinalIgnoreCase)
                        && IsExpectedUsbDisconnectDuringShutdown(ex))
                    {
                        expectedShutdownDisconnects++;
                        continue;
                    }

                    failed++;
                    addFailureSummary(ex, "unbind");
                }
            }
        }
        else
        {
            released = Math.Max(released, attachedBusIds.Count - failed);
            Log.Information("USB shutdown cleanup running in detach-only mode (SessionEnding). Unbind phase skipped.");
        }

        if (failureSummaryByKey.Count > 0)
        {
            foreach (var entry in failureSummaryByKey)
            {
                Log.Warning(
                    "USB shutdown cleanup failure summary ({Context}): {FailureKey} occurred {Count} times.",
                    logContext,
                    entry.Key,
                    entry.Value);
            }
        }

        var isShutdownCleanup = string.Equals(logContext, "shutdown", StringComparison.OrdinalIgnoreCase);

        if (released > 0 && !isShutdownCleanup)
        {
            AddNotification(string.Format(successMessage, released), "Info");
        }

        if (failed > 0 && !isShutdownCleanup)
        {
            AddNotification(string.Format(failedMessage, failed), "Warning");
        }

        if (expectedShutdownDisconnects > 0)
        {
            Log.Information(
                "USB/IP remote client closed the connection during shutdown. Treated as expected disconnect. Count={Count}",
                expectedShutdownDisconnects);
        }
    }

    private static bool IsExpectedUsbDisconnectDuringShutdown(Exception ex)
    {
        static bool containsExpectedText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            return text.Contains("10054", StringComparison.OrdinalIgnoreCase)
                   || text.Contains("transport connection", StringComparison.OrdinalIgnoreCase)
                   || text.Contains("remotehost geschlossen", StringComparison.OrdinalIgnoreCase)
                   || text.Contains("remote host closed", StringComparison.OrdinalIgnoreCase)
                   || text.Contains("forcibly closed", StringComparison.OrdinalIgnoreCase)
                   || text.Contains("connection reset", StringComparison.OrdinalIgnoreCase)
                   || text.Contains("connection was reset", StringComparison.OrdinalIgnoreCase);
        }

        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current is SocketException socketException
                && (socketException.SocketErrorCode == SocketError.ConnectionReset
                    || socketException.NativeErrorCode == 10054))
            {
                return true;
            }

            if (current is IOException && containsExpectedText(current.Message))
            {
                return true;
            }

            if (containsExpectedText(current.Message))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeVmConnectComputerName(string? computerName)
    {
        var normalized = computerName?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(normalized)
            || string.Equals(normalized, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return ResolvePreferredVmConnectComputerName();
        }

        return normalized;
    }

    private static string ResolvePreferredVmConnectComputerName()
    {
        var machine = Environment.MachineName.Trim();

        try
        {
            var domainName = IPGlobalProperties.GetIPGlobalProperties().DomainName?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(domainName))
            {
                return $"{machine}.{domainName}";
            }
        }
        catch
        {
        }

        return machine;
    }

    private bool ShouldOpenConsoleWithSessionEdit(string vmName)
    {
        _ = vmName;
        return UiOpenVmConnectWithSessionEdit;
    }

    public bool TryPromptSaveConfigOnClose()
    {
        return TryPromptSaveConfigChanges();
    }

    private bool ShouldPromptSaveWhenLeavingConfig(int newMenuIndex)
    {
        return _lastSelectedMenuIndex == ConfigMenuIndex
               && newMenuIndex != ConfigMenuIndex
               && HasPendingConfigChanges
               && !IsBusy;
    }

    private bool TryPromptSaveConfigChanges()
    {
        if (!CanPromptSaveOnClose)
        {
            return true;
        }

        var result = _uiInteropService.ShowUnsavedConfigPrompt();

        if (result == UnsavedConfigPromptResult.Cancel)
        {
            return false;
        }

        if (result == UnsavedConfigPromptResult.No)
        {
            ReloadConfigSnapshotWithoutRuntimeRefresh();
            return true;
        }

        SaveConfigCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        return !HasPendingConfigChanges;
    }

    private void MarkConfigDirty()
    {
        if (_configChangeSuppressionDepth > 0)
        {
            return;
        }

        HasPendingConfigChanges = true;
    }

    private void ReloadConfigSnapshotWithoutRuntimeRefresh()
    {
        var configResult = _configService.LoadOrCreate(_configPath);
        var config = configResult.Config;
        var previousSelectionName = SelectedVm?.Name;

        _configChangeSuppressionDepth++;
        try
        {
            WindowTitle = "HyperTool";
            ConfigurationNotice = configResult.Notice;
            HnsEnabled = config.Hns.Enabled;
            HnsAutoRestartAfterDefaultSwitch = config.Hns.AutoRestartAfterDefaultSwitch;
            HnsAutoRestartAfterAnyConnect = config.Hns.AutoRestartAfterAnyConnect;
            DefaultVmName = config.DefaultVmName;
            LastSelectedVmName = config.LastSelectedVmName;
            VmConnectComputerName = NormalizeVmConnectComputerName(config.VmConnectComputerName);
            UiEnableTrayIcon = true;
            UiEnableTrayMenu = config.Ui.EnableTrayMenu;
            UiStartMinimized = config.Ui.StartMinimized;
            UiStartWithWindows = config.Ui.StartWithWindows;
            UiOpenConsoleAfterVmStart = config.Ui.OpenConsoleAfterVmStart;
            UiRestoreNumLockAfterVmStart = config.Ui.RestoreNumLockAfterVmStart;
            UiDebugLoggingEnabled = config.Ui.DebugLoggingEnabled;
            _lastAppliedDebugLoggingEnabled = UiDebugLoggingEnabled;
            UiOpenVmConnectWithSessionEdit = config.Ui.OpenVmConnectWithSessionEdit;
            UiTheme = NormalizeUiTheme(config.Ui.Theme);
            ApplyConfiguredVmDefinitions(config.Vms);
            _trayVmNames = NormalizeTrayVmNames(config.Ui.TrayVmNames);
            UpdateCheckOnStartup = config.Update.CheckOnStartup;
            GithubOwner = config.Update.GitHubOwner;
            GithubRepo = config.Update.GitHubRepo;
            HostUsbSharingEnabled = config.Usb.Enabled;
            UsbAutoDetachOnClientDisconnect = config.Usb.AutoDetachOnClientDisconnect;
            _usbAutoDetachRetryAttempts = Math.Clamp(config.Usb.AutoDetachRetryAttempts, 1, 10);
            _usbAutoDetachGracePeriod = TimeSpan.FromSeconds(Math.Clamp(config.Usb.AutoDetachGracePeriodSeconds, 5, 300));
            _usbAutoDetachRetryDelay = TimeSpan.FromMilliseconds(Math.Clamp(config.Usb.AutoDetachRetryDelayMs, 100, 5000));
            UsbUnshareOnExit = config.Usb.UnshareOnExit;
            _monitorEnabled = config.Monitoring.Enabled;
            _monitorIntervalMs = config.Monitoring.IntervalMs;
            _monitorHistoryMinutes = config.Monitoring.GraphHistoryMinutes;
            _monitorHistorySize = config.Monitoring.GraphHistorySize;
            HostSharedFoldersEnabled = config.SharedFolders.Enabled;

            _usbAutoShareDeviceKeys.Clear();
            foreach (var key in config.Usb.AutoShareDeviceKeys)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    _usbAutoShareDeviceKeys.Add(key.Trim());
                }
            }
            _usbHardwareIdentityMigrationCompleted = config.Usb.HardwareIdentityMigrationCompleted;
            _usbConfigResetMigrationApplied = config.Usb.UsbConfigResetMigrationApplied;

            _usbDeviceMetadataByKey.Clear();
            _usbMetadataBusAliasByKey.Clear();
            _usbMetadataBusAliasExpiresUtc.Clear();
            LoadCheckpointDescriptionOverrides(config);
            foreach (var metadata in config.Usb.DeviceMetadata)
            {
                if (metadata is null)
                {
                    continue;
                }

                var deviceKey = (metadata.DeviceKey ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(deviceKey))
                {
                    continue;
                }

                var customName = (metadata.CustomName ?? string.Empty).Trim();
                var comment = (metadata.Comment ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(customName) && string.IsNullOrWhiteSpace(comment) && !metadata.BlockInGuest)
                {
                    continue;
                }

                _usbDeviceMetadataByKey[deviceKey] = new UsbDeviceMetadataEntry
                {
                    DeviceKey = deviceKey,
                    CustomName = customName,
                    Comment = comment,
                    BlockInGuest = metadata.BlockInGuest
                };
            }

            var removedLegacyUsbKeysOnReload = PurgeLegacyUsbBusIdKeysInMemory();
            if (removedLegacyUsbKeysOnReload)
            {
                PersistUsbAutoShareConfig();
            }

            if (!_usbConfigResetMigrationApplied)
            {
                _usbAutoShareDeviceKeys.Clear();
                _usbDeviceMetadataByKey.Clear();
                _usbMetadataBusAliasByKey.Clear();
                _usbMetadataBusAliasExpiresUtc.Clear();
                _usbHardwareIdentityMigrationCompleted = true;
                _usbConfigResetMigrationApplied = true;
                PersistUsbAutoShareConfig();
                AddNotification("USB-Konfiguration wurde für das neue Mapping einmalig zurückgesetzt. Bitte Auto-Share und Kommentare neu setzen.", "Info");
                ShowUsbResetMigrationInfoOnce();
            }

            ApplyConfiguredSharedFolders(config.SharedFolders.HostDefinitions);

            _suppressUsbAutoShareToggleHandling = true;
            _suppressUsbGuestBlockToggleHandling = true;
            try
            {
                SelectedUsbDeviceAutoShareEnabled = SelectedUsbDevice is not null
                    && IsUsbAutoShareEnabledForDevice(SelectedUsbDevice);
                SelectedUsbDeviceGuestAccessBlocked = SelectedUsbDevice is not null
                    && SelectedUsbDevice.IsGuestConnectionBlocked;
            }
            finally
            {
                _suppressUsbAutoShareToggleHandling = false;
                _suppressUsbGuestBlockToggleHandling = false;
            }
        }
        finally
        {
            _configChangeSuppressionDepth--;
        }

        if (string.IsNullOrWhiteSpace(LastSelectedVmName) && !string.IsNullOrWhiteSpace(previousSelectionName))
        {
            LastSelectedVmName = previousSelectionName;
        }

        MarkConfigClean();
        NotifyTrayStateChanged();
        AddNotification("Konfiguration neu geladen.", "Info");
    }

    private void MarkConfigClean()
    {
        HasPendingConfigChanges = false;
    }

    private void ShowUsbResetMigrationInfoOnce()
    {
        if (_usbResetMigrationInfoShown)
        {
            return;
        }

        _usbResetMigrationInfoShown = true;
        try
        {
            _uiInteropService.ShowInfoMessage(
                "USB-Konfiguration zurückgesetzt",
                "Die alte USB-Zuordnung wurde einmalig bereinigt. Bitte Auto-Share und Kommentare neu setzen.");
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "USB reset migration info popup could not be shown.");
        }
    }

    private static string NormalizeUiTheme(string? theme)
    {
        if (string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase)
            || string.Equals(theme, "Bright", StringComparison.OrdinalIgnoreCase))
        {
            return "Light";
        }

        return "Dark";
    }

    private async Task PersistSelectedVmAsync(string vmName)
    {
        try
        {
            var configResult = _configService.LoadOrCreate(_configPath);
            var config = configResult.Config;
            config.LastSelectedVmName = vmName;

            _ = _configService.TrySave(_configPath, config, out _);
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Selected VM could not be persisted.");
        }
    }

    private async Task StartVmByNameAsync(string? vmName)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            return;
        }

        await ExecuteBusyActionAsync($"VM '{vmName}' wird gestartet...", async token =>
        {
            await _hyperVService.StartVmAsync(vmName, token);
            AddNotification($"VM '{vmName}' gestartet.", "Success");

            if (UiOpenConsoleAfterVmStart)
            {
                await OpenVmConsoleAfterStartAsync(vmName, token);
                AddNotification($"Konsole für '{vmName}' geöffnet.", "Info");
            }
        });

        await RefreshVmStatusByNameAsync(vmName);
    }

    private async Task OpenVmConsoleAfterStartAsync(string vmName, CancellationToken cancellationToken)
    {
        await WaitForVmRunningBeforeConsoleOpenAsync(vmName, cancellationToken);
        await Task.Delay(VmConnectLaunchSettleDelay, cancellationToken);
        await _hyperVService.OpenVmConnectAsync(vmName, VmConnectComputerName, ShouldOpenConsoleWithSessionEdit(vmName), cancellationToken);
    }

    private async Task WaitForVmRunningBeforeConsoleOpenAsync(string vmName, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < VmConnectOpenRetryPollAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var runtimeVms = await _hyperVService.GetVmsAsync(cancellationToken);
                var runtimeState = runtimeVms
                    .FirstOrDefault(vm => string.Equals(vm.Name, vmName, StringComparison.OrdinalIgnoreCase))?
                    .State;

                if (IsRunningState(runtimeState))
                {
                    return;
                }
            }
            catch
            {
                // Best effort: vmconnect open should not fail solely because runtime polling was transiently unavailable.
            }

            await Task.Delay(VmConnectOpenRetryPollInterval, cancellationToken);
        }
    }

    private async Task RunNumLockWatcherAsync()
    {
        var token = _lifetimeCancellation.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (UiRestoreNumLockAfterVmStart && !IsNumLockEnabled())
                {
                    ToggleNumLockKey();
                }

                var intervalSeconds = Math.Clamp(_uiNumLockWatcherIntervalSeconds, 5, 600);
                await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "NumLock watcher iteration failed.");

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private static bool IsNumLockEnabled()
    {
        return (GetKeyState(VkNumLock) & 0x1) != 0;
    }

    private static void ToggleNumLockKey()
    {
        keybd_event((byte)VkNumLock, 0x45, KeyeventfExtendedKey, UIntPtr.Zero);
        keybd_event((byte)VkNumLock, 0x45, KeyeventfExtendedKey | KeyeventfKeyUp, UIntPtr.Zero);
    }

    private async Task StopVmByNameAsync(string? vmName)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            return;
        }

        await ExecuteBusyActionAsync($"VM '{vmName}' wird gestoppt...", async token =>
        {
            await _hyperVService.StopVmGracefulAsync(vmName, token);
            AddNotification($"VM '{vmName}' gestoppt.", "Success");
        });

        await RefreshVmStatusByNameAsync(vmName);
    }

    private async Task TurnOffVmByNameAsync(string? vmName)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            return;
        }

        await ExecuteBusyActionAsync($"VM '{vmName}' wird hart ausgeschaltet...", async token =>
        {
            await _hyperVService.TurnOffVmAsync(vmName, token);
            AddNotification($"VM '{vmName}' hart ausgeschaltet.", "Warning");
        });

        await RefreshVmStatusByNameAsync(vmName);
    }

    private async Task RestartVmByNameAsync(string? vmName)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            return;
        }

        await ExecuteBusyActionAsync($"VM '{vmName}' wird neu gestartet...", async token =>
        {
            await _hyperVService.RestartVmAsync(vmName, token);
            AddNotification($"VM '{vmName}' neu gestartet.", "Success");
        });

        await RefreshVmStatusByNameAsync(vmName);
    }

    private async Task OpenConsoleByNameAsync(string? vmName)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            return;
        }

        await ExecuteBusyActionAsync($"Konsole für '{vmName}' wird geöffnet...", async token =>
        {
            await _hyperVService.OpenVmConnectAsync(vmName, VmConnectComputerName, ShouldOpenConsoleWithSessionEdit(vmName), token);
            AddNotification($"Konsole für '{vmName}' geöffnet.", "Info");
        });
    }

    private async Task CreateSnapshotByNameAsync(string? vmName)
    {
        if (string.IsNullOrWhiteSpace(vmName))
        {
            return;
        }

        var checkpointName = $"checkpoint-{DateTime.Now:yyyyMMdd-HHmmss}";
        await ExecuteBusyActionAsync($"Snapshot für '{vmName}' wird erstellt...", async token =>
        {
            await _hyperVService.CreateCheckpointAsync(vmName, checkpointName, null, token);
            AddNotification($"Checkpoint '{checkpointName}' für '{vmName}' erstellt.", "Success");
        });
    }

    private void ClearNotifications()
    {
        Notifications.Clear();
    }

    private void CopyNotificationsToClipboard()
    {
        var lines = Notifications
            .Select(entry => $"[{entry.Timestamp:yyyy-MM-dd HH:mm:ss}] [{entry.Level}] {entry.Message}")
            .ToArray();

        var text = lines.Length == 0 ? "Keine Notifications vorhanden." : string.Join(Environment.NewLine, lines);
        _uiInteropService.SetClipboardText(text);
        AddNotification("Notifications in Zwischenablage kopiert.", "Info");
    }

    private async Task CheckForUpdatesAsync(bool isStartupCheck = false)
    {
        await ExecuteBusyActionAsync("Prüfe GitHub-Version...", async token =>
        {
            var updateOwner = NormalizeGitHubOwnerForUpdate(GithubOwner);
            var result = await _updateService.CheckForUpdateAsync(
                updateOwner,
                GithubRepo,
                AppVersion,
                token,
                "HyperTool-Setup");

            if (!string.Equals(GithubOwner, updateOwner, StringComparison.Ordinal))
            {
                GithubOwner = updateOwner;
            }

            UpdateStatus = result.Message;
            ReleaseUrl = result.ReleaseUrl ?? string.Empty;
            InstallerDownloadUrl = result.InstallerDownloadUrl ?? string.Empty;
            InstallerFileName = result.InstallerFileName ?? string.Empty;
            UpdateInstallAvailable = result.HasUpdate && !string.IsNullOrWhiteSpace(InstallerDownloadUrl);

            if (!result.Success)
            {
                AddNotification(result.Message, "Warning");
                return;
            }

            if (result.HasUpdate && !UpdateInstallAvailable)
            {
                AddNotification("Update gefunden, aber kein Installer-Asset im Release erkannt. Bitte Release-Seite öffnen.", "Warning");
            }

            if (isStartupCheck && UpdateInstallAvailable)
            {
                StartupUpdateAvailable?.Invoke(this, EventArgs.Empty);
            }

            AddNotification(result.Message, result.HasUpdate ? "Success" : "Info");
        });
    }

    private async Task InstallUpdateAsync()
    {
        if (string.IsNullOrWhiteSpace(InstallerDownloadUrl))
        {
            AddNotification("Kein Installer-Download verfügbar.", "Warning");
            return;
        }

        if (HasPendingConfigChanges)
        {
            AddNotification("Ungespeicherte Einstellungen werden vor dem Update gespeichert...", "Info");
            await SaveConfigAsync();

            if (HasPendingConfigChanges)
            {
                AddNotification("Update abgebrochen: Konfiguration konnte nicht sicher gespeichert werden.", "Error");
                return;
            }
        }

        await ExecuteBusyActionAsync("Update wird heruntergeladen...", async token =>
        {
            var targetDirectory = Path.Combine(Path.GetTempPath(), "HyperTool", "updates");
            Directory.CreateDirectory(targetDirectory);

            var fileName = ResolveInstallerFileName(InstallerDownloadUrl, InstallerFileName);
            var installerPath = Path.Combine(targetDirectory, fileName);

            using var response = await UpdateDownloadClient.GetAsync(InstallerDownloadUrl, token);
            response.EnsureSuccessStatusCode();

            await using (var fileStream = new FileStream(installerPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await response.Content.CopyToAsync(fileStream, token);
            }

            AddNotification($"Installer heruntergeladen: {installerPath}", "Success");

            Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                UseShellExecute = true
            });

            AddNotification("Installer gestartet. HyperTool wird beendet.", "Info");
            _uiInteropService.ShutdownApplication();
        });
    }

    private static string ResolveInstallerFileName(string downloadUrl, string? fileName)
    {
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            return fileName.Trim();
        }

        if (Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri))
        {
            var name = Path.GetFileName(uri.LocalPath);
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }

        return "HyperTool-Setup.exe";
    }

    private static string NormalizeGitHubOwnerForUpdate(string? owner)
    {
        var normalized = (owner ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalized)
            || string.Equals(normalized, "koerby", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "kaktools", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "KaKTools", StringComparison.OrdinalIgnoreCase))
        {
            return "KaKTools";
        }

        return normalized;
    }

    private void OpenReleasePage()
    {
        if (string.IsNullOrWhiteSpace(ReleaseUrl))
        {
            AddNotification("Keine Release-URL verfügbar.", "Warning");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = ReleaseUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AddNotification($"Release-Seite konnte nicht geöffnet werden: {ex.Message}", "Error");
        }
    }

    private void ToggleLog()
    {
        IsLogExpanded = !IsLogExpanded;
    }

    private void OpenLogFile()
    {
        var logDirectoryPath = ResolveLogDirectoryPath();

        try
        {
            Directory.CreateDirectory(logDirectoryPath);

            Process.Start(new ProcessStartInfo
            {
                FileName = logDirectoryPath,
                UseShellExecute = true
            });

            AddNotification($"Log-Ordner geöffnet: {logDirectoryPath}", "Info");
        }
        catch (Exception ex)
        {
            AddNotification($"Log-Ordner konnte nicht geöffnet werden: {ex.Message}", "Error");
        }
    }

    private void SelectVmFromChip(VmDefinition? vm)
    {
        if (vm is null)
        {
            return;
        }

        var selected = AvailableVms.FirstOrDefault(item => string.Equals(item.Name, vm.Name, StringComparison.OrdinalIgnoreCase));
        if (selected is not null)
        {
            SelectedVm = selected;
        }
    }

    private void OnNotificationsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(LatestNotification));
        OnPropertyChanged(nameof(LastNotificationText));
    }

    private void NotifyTrayStateChanged()
    {
        TrayStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void PublishNotification(string message, string level = "Info")
    {
        AddNotification(message, level);
    }

    private static string ResolveAppVersion()
    {
        var informationalVersion = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            return FormatVersionForDisplay(informationalVersion);
        }

        var assemblyVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0";
        return FormatVersionForDisplay(assemblyVersion);
    }

    private static string FormatVersionForDisplay(string version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return "0.0.0";
        }

        var raw = version.Trim();
        var plusIndex = raw.IndexOf('+');
        if (plusIndex >= 0)
        {
            raw = raw[..plusIndex];
        }

        raw = raw.TrimStart('v', 'V');

        if (Version.TryParse(raw, out var parsed))
        {
            if (parsed.Build > 0)
            {
                if (parsed.Revision > 0)
                {
                    return $"{parsed.Major}.{parsed.Minor}.{parsed.Build}.{parsed.Revision}";
                }

                return $"{parsed.Major}.{parsed.Minor}.{parsed.Build}";
            }

            return $"{parsed.Major}.{parsed.Minor}";
        }

        return raw;
    }

    private static string FormatByteSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return $"{value:0.##} {units[unitIndex]}";
    }

    private static bool IsProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private async Task ExecuteBusyActionAsync(string busyText, Func<CancellationToken, Task> action, bool showNotificationOnErrorOnly = false)
    {
        if (IsBusy)
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        LogHostDebug("host.busy.begin Text={Text}", busyText);

        IsBusy = true;
        BusyText = busyText;
        BusyProgressPercent = -1;

        try
        {
            await action(_lifetimeCancellation.Token);
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Warning(ex, "Aktion fehlgeschlagen (Berechtigung): {BusyText}", busyText);
            AddNotification(ex.Message, "Warning");
            StatusText = "Keine Berechtigung";
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Aktion fehlgeschlagen: {BusyText}", busyText);
            AddNotification($"Fehler: {ex.Message}", "Error");
            StatusText = "Fehler";
        }
        finally
        {
            stopwatch.Stop();
            LogHostDebug("host.busy.end Text={Text}; ElapsedMs={ElapsedMs}; StatusText={StatusText}", busyText, stopwatch.ElapsedMilliseconds, StatusText);

            IsBusy = false;
            BusyText = "Bitte warten...";
            BusyProgressPercent = -1;

            if (!showNotificationOnErrorOnly && !StatusText.Equals("Fehler", StringComparison.OrdinalIgnoreCase))
            {
                StatusText = "Bereit";
            }
        }
    }

    private void LogHostDebug(string messageTemplate, params object?[] args)
    {
        if (!UiDebugLoggingEnabled)
        {
            return;
        }

        try
        {
            Log.Debug(messageTemplate, args);
        }
        catch
        {
        }
    }

    private void AddNotification(string message, string level)
    {
        var entry = new UiNotification
        {
            Message = message,
            Level = level,
            Timestamp = DateTime.Now
        };

        Notifications.Insert(0, entry);
        while (Notifications.Count > 200)
        {
            Notifications.RemoveAt(Notifications.Count - 1);
        }

        Log.Information("UI Notification ({Level}): {Message}", level, message);
    }

    private string? PickFolderPath(string description)
    {
        return _uiInteropService.PickFolderPath(description);
    }

    private static string ResolveLogDirectoryPath()
    {
        var logDirectoryCandidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HyperTool", "logs"),
            Path.Combine(AppContext.BaseDirectory, "logs"),
            Path.Combine(Path.GetTempPath(), "HyperTool", "logs")
        };

        foreach (var directory in logDirectoryCandidates)
        {
            if (Directory.Exists(directory))
            {
                return directory;
            }
        }

        return logDirectoryCandidates[0];
    }

    private sealed class StartupReadCacheSnapshot
    {
        public string SchemaVersion { get; set; } = StartupReadCacheSchemaVersion;

        public DateTimeOffset CapturedAtUtc { get; set; } = DateTimeOffset.MinValue;

        public List<HyperVVmInfo> Vms { get; set; } = [];

        public List<HyperVSwitchInfo> Switches { get; set; } = [];

        public List<HostNetworkAdapterInfo> HostNetworkAdapters { get; set; } = [];

        public List<VmNetworkAdapterCacheEntry> VmNetworkAdapters { get; set; } = [];

        public List<VmCheckpointCacheEntry> VmCheckpoints { get; set; } = [];
    }

    private sealed class VmNetworkAdapterCacheEntry
    {
        public string VmName { get; set; } = string.Empty;

        public DateTimeOffset CachedAtUtc { get; set; } = DateTimeOffset.MinValue;

        public List<HyperVVmNetworkAdapterInfo> Adapters { get; set; } = [];
    }

    private sealed class VmCheckpointCacheEntry
    {
        public string VmName { get; set; } = string.Empty;

        public DateTimeOffset CachedAtUtc { get; set; } = DateTimeOffset.MinValue;

        public List<HyperVCheckpointInfo> Checkpoints { get; set; } = [];
    }

    private static HyperVCheckpointInfo CloneCheckpointInfo(HyperVCheckpointInfo source)
    {
        return new HyperVCheckpointInfo
        {
            Id = source.Id,
            ParentId = source.ParentId,
            IsCurrent = source.IsCurrent,
            Name = source.Name,
            Description = source.Description,
            Created = source.Created,
            Type = source.Type
        };
    }

    private static HyperVVmInfo CloneHyperVVmInfo(HyperVVmInfo source)
    {
        return new HyperVVmInfo
        {
            Name = source.Name,
            VmId = source.VmId,
            State = source.State,
            Status = source.Status,
            CurrentSwitchName = source.CurrentSwitchName,
            HasMountedIso = source.HasMountedIso,
            MountedIsoPath = source.MountedIsoPath
        };
    }

    private static HyperVSwitchInfo CloneHyperVSwitchInfo(HyperVSwitchInfo source)
    {
        return new HyperVSwitchInfo
        {
            Name = source.Name,
            SwitchType = source.SwitchType,
            NetAdapterInterfaceDescription = source.NetAdapterInterfaceDescription,
            AllowManagementOs = source.AllowManagementOs
        };
    }

    private static HostNetworkAdapterInfo CloneHostNetworkAdapterInfo(HostNetworkAdapterInfo source)
    {
        return new HostNetworkAdapterInfo
        {
            AdapterName = source.AdapterName,
            InterfaceDescription = source.InterfaceDescription,
            IpAddresses = source.IpAddresses,
            Subnets = source.Subnets,
            Gateway = source.Gateway,
            DnsServers = source.DnsServers,
            NetworkProfileCategory = source.NetworkProfileCategory,
            IsDefaultSwitch = source.IsDefaultSwitch
        };
    }

    private static HyperVVmNetworkAdapterInfo CloneVmNetworkAdapterInfo(HyperVVmNetworkAdapterInfo source)
    {
        return new HyperVVmNetworkAdapterInfo
        {
            Name = source.Name,
            SwitchName = source.SwitchName,
            MacAddress = source.MacAddress,
            IpAddresses = [.. source.IpAddresses],
            Ipv4Address = source.Ipv4Address,
            Ipv4SubnetMask = source.Ipv4SubnetMask,
            Ipv4Gateway = source.Ipv4Gateway,
            GuestComputerName = source.GuestComputerName
        };
    }

    private static StartupReadCacheSnapshot CloneStartupReadCacheSnapshot(StartupReadCacheSnapshot source)
    {
        return new StartupReadCacheSnapshot
        {
            SchemaVersion = source.SchemaVersion,
            CapturedAtUtc = source.CapturedAtUtc,
            Vms = source.Vms.Select(CloneHyperVVmInfo).ToList(),
            Switches = source.Switches.Select(CloneHyperVSwitchInfo).ToList(),
            HostNetworkAdapters = source.HostNetworkAdapters.Select(CloneHostNetworkAdapterInfo).ToList(),
            VmNetworkAdapters = source.VmNetworkAdapters
                .Select(entry => new VmNetworkAdapterCacheEntry
                {
                    VmName = entry.VmName,
                    CachedAtUtc = entry.CachedAtUtc,
                    Adapters = entry.Adapters.Select(CloneVmNetworkAdapterInfo).ToList()
                })
                .ToList(),
            VmCheckpoints = source.VmCheckpoints
                .Select(entry => new VmCheckpointCacheEntry
                {
                    VmName = entry.VmName,
                    CachedAtUtc = entry.CachedAtUtc,
                    Checkpoints = entry.Checkpoints.Select(CloneCheckpointInfo).ToList()
                })
                .ToList()
        };
    }
}