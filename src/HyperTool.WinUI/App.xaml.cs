using HyperTool.Services;
using HyperTool.Models;
using HyperTool.ViewModels;
using HyperTool.WinUI.Helpers;
using HyperTool.WinUI.Services;
using HyperTool.WinUI.Views;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using Serilog;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Graphics;

namespace HyperTool.WinUI;

public sealed partial class App : Application
{
    private const string CurrentHostWhatsNewNoticeVersion = "2026-12-v272-release-clone";
    private const int HostSessionEndingCleanupTimeoutSeconds = 22;
    private const int HostUsbAutoRefreshFastSeconds = 2;
    private const int HostUsbAutoRefreshSlowSeconds = 3;
    private static readonly TimeSpan HostHyperVMonitorHeartbeatInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan HostUsbTunnelSelfHealBackoff = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan UsbDiagnosticsRefreshDebounceInterval = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan UsbPushBroadcastMinInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan UsbTrayStateRefreshDebounceInterval = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan HostUsbRefreshEventDebounceInterval = TimeSpan.FromMilliseconds(320);
    private static readonly TimeSpan HostUsbRefreshThrottleInterval = TimeSpan.FromMilliseconds(320);
    private const int UsbDisconnectDebounceMilliseconds = 3500;
    private const string SingleInstanceMutexName = @"Local\HyperTool.WinUI.SingleInstance";
    private const string SingleInstancePipeName = "HyperTool.WinUI.SingleInstance.Activate";
    private static readonly (string ServiceId, string ElementName)[] RequiredHyperVSocketServices =
    [
        (HyperVSocketUsbTunnelDefaults.ServiceIdString, "HyperTool Hyper-V Socket USB Tunnel"),
        (HyperVSocketUsbTunnelDefaults.DiagnosticsServiceIdString, "HyperTool Hyper-V Socket Diagnostics"),
        (HyperVSocketUsbTunnelDefaults.SharedFolderCatalogServiceIdString, "HyperTool Hyper-V Socket Shared Folder Catalog"),
        (HyperVSocketUsbTunnelDefaults.HostIdentityServiceIdString, "HyperTool Hyper-V Socket Host Identity"),
        (HyperVSocketUsbTunnelDefaults.FileServiceIdString, "HyperTool Hyper-V Socket File Service"),
        (HyperVSocketUsbTunnelDefaults.ResourceMonitorServiceIdString, "HyperTool Hyper-V Socket Resource Monitor"),
        (HyperVSocketUsbTunnelDefaults.UsbChangeNotificationServiceIdString, "HyperTool Hyper-V Socket USB Change Notification")
    ];

    private ITrayService? _trayService;
    private ITrayControlCenterService? _trayControlCenterService;
    private bool _isExitRequested;
    private bool _isExitSequenceRunning;
    private bool _isRestartInProgress;
    private bool _isFatalErrorShown;
    private bool _isTrayFunctional;
    private bool _singleInstanceOwned;
    private bool _pendingSingleInstanceShow;
    private bool _isThemeWindowReopenInProgress;
    private int _usbShutdownCleanupStarted;
    private readonly object _sessionEndingHookSync = new();
    private bool _sessionEndingHookRegistered;
    private int _sessionEndingExitStarted;
    private int _sessionEndingCleanupStarted;
    private int _sessionEndingShutdownBlockActive;
    private HyperVSocketUsbHostTunnel? _usbHostTunnel;
    private HyperVSocketDiagnosticsHostListener? _usbDiagnosticsHostListener;
    private HyperVSocketSharedFolderCatalogHostListener? _sharedFolderCatalogHostListener;
    private HyperVSocketHostIdentityHostListener? _hostIdentityHostListener;
    private HyperVSocketFileHostListener? _fileHostListener;
    private HyperVSocketResourceMonitorHostListener? _resourceMonitorHostListener;
    private HyperVSocketUsbChangeNotificationHostListener? _usbChangeNotificationHostListener;
    private string _lastUsbShareStateFingerprint = string.Empty;
    private CancellationTokenSource? _usbDiagnosticsCts;
    private Task? _usbDiagnosticsTask;
    private CancellationTokenSource? _usbHostDiscoveryCts;
    private Task? _usbHostDiscoveryTask;
    private CancellationTokenSource? _usbAutoRefreshCts;
    private Task? _usbAutoRefreshTask;
    private CancellationTokenSource? _resourceMonitorCts;
    private Task? _resourceMonitorTask;
    private readonly SystemResourceSampler _hostResourceSampler = new();
    private readonly object _usbEventRefreshSync = new();
    private readonly Dictionary<string, CancellationTokenSource> _usbEventRefreshCtsByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _hostUsbRefreshGate = new(1, 1);
    private DateTimeOffset _lastHostUsbRefreshUtc = DateTimeOffset.MinValue;
    private int _hostUsbRefreshReplayRequested;
    private static readonly TimeSpan ResourceMonitorFailureLogInterval = TimeSpan.FromMinutes(1);
    private DateTimeOffset _resourceMonitorLoopLastFailureLogUtc = DateTimeOffset.MinValue;
    private int _resourceMonitorLoopSuppressedFailures;
    private string _lastMissingHyperVSocketServicesLogKey = string.Empty;
    private bool _hyperVSocketRegistrationPromptIssued;
    private bool _sharedFolderFileServiceSocketActive;
    private DateTimeOffset? _sharedFolderFileServiceLastActivityUtc;
    private readonly object _usbDisconnectDebounceSync = new();
    private readonly Dictionary<string, CancellationTokenSource> _pendingUsbDisconnectDebounceByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _lastUsbDiagnosticsRefreshTriggerByKey = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _lastHostUsbTunnelSelfHealAttemptUtc = DateTimeOffset.MinValue;
    private int _hostUsbTunnelSelfHealFailureCount;
    private DateTimeOffset _suppressHostUsbTunnelSelfHealUntilUtc = DateTimeOffset.MinValue;
    private bool _hostHyperVMonitorEnabled;
    private CancellationTokenSource? _hostHyperVMonitorCts;
    private Task? _hostHyperVMonitorTask;
    private readonly object _hostHyperVMetricsSync = new();
    private long _metricDiagnosticsAckReceived;
    private long _metricFileServiceRequestsServed;
    private long _metricResourceMonitorPacketsReceived;
    private long _metricResourceMonitorLoopFailures;
    private long _metricUsbPushBroadcastAttempts;
    private long _metricUsbPushBroadcastFailures;
    private DateTimeOffset _lastUsbPushBroadcastUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastUsbTrayStateTriggeredRefreshUtc = DateTimeOffset.MinValue;
    private DateTimeOffset? _lastDiagnosticsAckUtc;
    private string? _lastDiagnosticsAckEventType;
    private DateTimeOffset? _lastFileServiceRequestUtc;
    private DateTimeOffset? _lastResourceMonitorPacketUtc;
    private object? _lastHostHyperVFailure;
    private object? _lastResourceMonitorLoopFailure;
    private object? _lastUsbPushBroadcastFailure;
    private readonly object _usbPushBroadcastSync = new();
    private string _pendingUsbShareStateFingerprint = string.Empty;
    private int _usbPushBroadcastPending;
    private int _suppressTrayStateTriggeredUsbRefresh;
    private EventHandler? _mainViewModelTrayStateChangedHandler;

    private MainWindow? _mainWindow;
    private MainViewModel? _mainViewModel;
    private IThemeService? _themeService;
    private bool _minimizeToTray = true;
    private static bool _firstChanceTracingRegistered;
    private Mutex? _singleInstanceMutex;
    private CancellationTokenSource? _singleInstanceServerCts;
    private Task? _singleInstanceServerTask;
    private CancellationTokenSource? _rainbowPrincessModeCts;
    private CancellationTokenSource? _trollModeCts;
    private readonly Random _trollRandom = new();
    private Grid? _trollOverlayHost;
    private Border? _trollOverlayDimmer;
    private Border? _trollOverlayCrater;
    private Canvas? _trollOverlayCanvas;
    private TextBlock? _trollOverlayBoss;
    private TextBlock? _trollOverlayStatus;
    private UIElement? _trollSceneTarget;
    private TranslateTransform? _trollSceneTranslate;
    private RotateTransform? _trollSceneRotate;
    private readonly List<TrollActorState> _trollOverlayActors = [];

    private static readonly bool UseLegacyTrollGlyphs = !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
    private static readonly string[] TrollSprites = UseLegacyTrollGlyphs
        ? ["TROLL", "AXE", "BOOM", "FIRE", "CRASH", "VOID"]
        : ["🧌", "🪓", "💥", "🔥", "⚒", "🕳"];

    private sealed class TrollActorState
    {
        public required TextBlock Sprite { get; init; }
        public required string Glyph { get; init; }
        public double X { get; set; }
        public double Y { get; set; }
        public double VX { get; set; }
        public double VY { get; set; }
        public double Angle { get; set; }
        public double Spin { get; set; }
    }

    private static readonly string[] RainbowPaletteKeys =
    [
        "PageBackgroundBrush",
        "PanelBackgroundBrush",
        "PanelBorderBrush",
        "TextPrimaryBrush",
        "TextMutedBrush",
        "AccentBrush",
        "AccentTextBrush",
        "SurfaceTopBrush",
        "SurfaceBottomBrush",
        "SurfaceSoftBrush",
        "AccentSoftBrush",
        "AccentStrongBrush"
    ];

    public App()
    {
        RegisterFirstChanceTracing();
        UnhandledException += OnUnhandledException;
    }

    private static void RegisterFirstChanceTracing()
    {
        if (_firstChanceTracingRegistered)
        {
            return;
        }

        _firstChanceTracingRegistered = true;
        AppDomain.CurrentDomain.FirstChanceException += OnFirstChanceException;
    }

    private static void OnFirstChanceException(object? sender, FirstChanceExceptionEventArgs e)
    {
        if (e.Exception is not (InvalidCastException or System.Runtime.InteropServices.COMException))
        {
            return;
        }

        try
        {
            var traceDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HyperTool", "diagnostics");
            Directory.CreateDirectory(traceDir);
            var traceFile = Path.Combine(traceDir, "firstchance.log");
            File.AppendAllText(traceFile, $"[{DateTime.Now:O}] {e.Exception}\n\n");
        }
        catch
        {
        }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        EnsureControlResources();

        var rawLaunchArgs = args.Arguments;
        if (string.IsNullOrWhiteSpace(rawLaunchArgs))
        {
            try
            {
                var commandLineArgs = Environment.GetCommandLineArgs();
                if (commandLineArgs.Length > 1)
                {
                    rawLaunchArgs = string.Join(' ', commandLineArgs.Skip(1));
                }
            }
            catch
            {
            }
        }

        if (rawLaunchArgs?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(arg => string.Equals(arg, "--restart-hns", StringComparison.OrdinalIgnoreCase)) == true)
        {
            RunRestartHnsHelperMode();
            return;
        }

        if (rawLaunchArgs?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(arg => string.Equals(arg, "--register-sharedfolder-socket", StringComparison.OrdinalIgnoreCase)) == true)
        {
            RunRegisterSharedFolderSocketHelperMode();
            return;
        }

        if (rawLaunchArgs?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(arg => string.Equals(arg, "--usbipd-elevated-worker", StringComparison.OrdinalIgnoreCase)) == true)
        {
            if (TryGetLaunchArgumentValue(rawLaunchArgs, "--pipe", out var pipeName)
                && TryGetLaunchArgumentValue(rawLaunchArgs, "--token", out var token))
            {
                RunUsbipdElevatedWorkerMode(pipeName, token);
            }
            else
            {
                Environment.ExitCode = 2;
                Microsoft.UI.Xaml.Application.Current.Exit();
            }

            return;
        }

        if (!TryInitializeSingleInstance())
        {
            Current.Exit();
            return;
        }

        RegisterGlobalExceptionHandlers();
        RegisterSessionEndingHook();

        try
        {
            IConfigService configService = new ConfigService();
            var configPath = ResolveConfigPath();
            TryMigrateLegacyConfig(configPath);
            var configResult = configService.LoadOrCreate(configPath);

            var logPath = InitializeLogging(configResult.Config.Ui.DebugLoggingEnabled);
            Log.Information("Logging initialized at {LogPath}", logPath);
            Log.Information(
                "Startup marker: BuildProfile=FullNetworkCrudEnabled; UsbDetachGuardRev=NoVmOffStaleDetachV2; ExePath={ExePath}; ProcessPath={ProcessPath}",
                Process.GetCurrentProcess().MainModule?.FileName ?? "<unknown>",
                Environment.ProcessPath ?? "<unknown>");
            Log.Debug("Host configuration loaded. ConfigPath={ConfigPath}; DebugLoggingEnabled={DebugLoggingEnabled}", configResult.ConfigPath, configResult.Config.Ui.DebugLoggingEnabled);
            _hostHyperVMonitorEnabled = configResult.Config.Ui.DebugLoggingEnabled;
            TryRemoveLegacyUsbFirewallRules();

            EnsureHyperVSocketServiceRegistrationsAtStartup();
            Log.Debug("Starting host communication listeners.");

            try
            {
                _usbHostTunnel = new HyperVSocketUsbHostTunnel();
                _usbHostTunnel.Start();
                Log.Information("Hyper-V socket USB host tunnel started.");

                _usbDiagnosticsHostListener = new HyperVSocketDiagnosticsHostListener(ack => ProcessDiagnosticsAck(ack, isThemeRestart: false));
                _usbDiagnosticsHostListener.Start();
                Log.Information("Hyper-V socket diagnostics listener started.");
            }
            catch (Exception ex)
            {
                _usbDiagnosticsHostListener?.Dispose();
                _usbDiagnosticsHostListener = null;
                _usbHostTunnel?.Dispose();
                _usbHostTunnel = null;
                Log.Warning(ex, "Hyper-V socket USB host tunnel could not be started. Falling back to network-only USB transport.");
            }

            IHyperVService hyperVService = new HyperVPowerShellService();
            IHnsService hnsService = new HnsService();
            IStartupService startupService = new StartupService();
            IUpdateService updateService = new GitHubUpdateService();
            IUsbIpService usbIpService = new UsbIpdCliService();
            _themeService = new ThemeService();
            IUiInteropService uiInteropService = new UiInteropService();

            var uiConfig = configResult.Config.Ui;
            _minimizeToTray = uiConfig.MinimizeToTray;
            _themeService.ApplyTheme(uiConfig.Theme);

            if (!startupService.SetStartWithWindows(uiConfig.StartWithWindows, "HyperTool", Environment.ProcessPath ?? string.Empty, out var startupError)
                && !string.IsNullOrWhiteSpace(startupError))
            {
                Log.Warning("Could not apply startup setting: {StartupError}", startupError);
            }

            _mainViewModel = new MainViewModel(
                configResult,
                hyperVService,
                hnsService,
                configService,
                startupService,
                updateService,
                usbIpService,
                uiInteropService);
            AttachMainViewModelTrayStateRefreshHook(_mainViewModel);

            StartSharedFolderCatalogListenerWithRecovery();
            StartHostIdentityListenerWithRecovery();
            StartFileHostListenerWithRecovery();
            StartResourceMonitorListenerWithRecovery();
            StartUsbChangeNotificationListenerWithRecovery();
            StartResourceMonitorLoop();

            _mainWindow = new MainWindow(_themeService, _mainViewModel, showStartupSplash: true);
            AttachMainWindowHandlers(_mainWindow);
            UpdateSharedFolderFileServiceStatusPanel();
            StartUsbDiagnosticsLoop();
            StartUsbHostDiscoveryResponder();
            StartUsbAutoRefreshLoop();
            StartHostHyperVMonitorLoop();
            Log.Debug("Main window, tray services, and background loops initialized.");

            var shouldForceShowFromSecondLaunch = _pendingSingleInstanceShow;

            if (shouldForceShowFromSecondLaunch)
            {
                BringMainWindowToFront();
            }

            _trayService?.Dispose();
            _trayService = null;
            _trayControlCenterService?.Dispose();
            _trayControlCenterService = null;
            TryInitializeTray(_mainWindow, _mainViewModel);

            var startHiddenInTray = configResult.Config.Ui.StartMinimized && _isTrayFunctional && !shouldForceShowFromSecondLaunch;

            if (startHiddenInTray)
            {
                _mainWindow.ForceDismissStartupSplash();
                _mainWindow.AppWindow.Hide();
            }
            else
            {
                _mainWindow.Activate();
            }

            await TryShowHostVersionInfoOnFirstStartAsync(
                configResult.Config,
                configService,
                configResult.ConfigPath);

            _ = RefreshHostUsbDevicesSafeAsync();

            Log.Information("Config loaded from {ConfigPath}", configResult.ConfigPath);
            Log.Information("HyperTool started (WinUI 3).");
        }
        catch (Exception ex)
        {
            ShowFatalErrorAndExit(ex, "HyperTool konnte beim Start nicht initialisiert werden.");
        }
    }

    private async Task TryShowHostVersionInfoOnFirstStartAsync(
        HyperToolConfig config,
        IConfigService configService,
        string configPath)
    {
        if (config is null)
        {
            return;
        }

        var currentVersion = ResolveCurrentApplicationVersion();
        if (string.IsNullOrWhiteSpace(currentVersion))
        {
            return;
        }

        var previousVersion = (config.LastSeenHostToolVersion ?? string.Empty).Trim();
        var lastSeenNoticeVersion = (config.LastSeenHostWhatsNewNoticeVersion ?? string.Empty).Trim();
        var shouldShowWhatsNewNotice = !string.Equals(
            lastSeenNoticeVersion,
            CurrentHostWhatsNewNoticeVersion,
            StringComparison.OrdinalIgnoreCase);

        var previousVersionNormalized = NormalizeVersionForComparison(previousVersion);
        var currentVersionNormalized = NormalizeVersionForComparison(currentVersion);
        var versionChanged = !string.Equals(previousVersionNormalized, currentVersionNormalized, StringComparison.OrdinalIgnoreCase);
        if (!versionChanged && !shouldShowWhatsNewNotice)
        {
            return;
        }

        var previousVersionForDisplay = string.IsNullOrWhiteSpace(previousVersion)
            ? "(keine gespeicherte Vorversion)"
            : previousVersion;

        var restoreHiddenAfterDialog = false;
        try
        {
            try
            {
                if (_mainWindow?.AppWindow is { } appWindow && !appWindow.IsVisible)
                {
                    appWindow.Show();
                    _mainWindow.Activate();
                    restoreHiddenAfterDialog = _isTrayFunctional && _minimizeToTray;
                }
            }
            catch
            {
            }

            var hostContent = await WaitForMainWindowXamlRootAsync();
            if (hostContent?.XamlRoot is null)
            {
                Log.Information(
                    "Host update info dialog deferred because XamlRoot is not ready yet. PreviousVersion={PreviousVersion}; CurrentVersion={CurrentVersion}",
                    previousVersionForDisplay,
                    currentVersion);
                return;
            }

            var releaseUrl = BuildReleaseNotesUrl(config);
            var infoLines = string.Join("\n", new[]
            {
                $"Neue Version erkannt: {currentVersion}",
                $"Vorherige Version: {previousVersionForDisplay}",
                string.Empty,
                "Wichtige Hinweise:",
                "- VM-Klonen ist jetzt als dedizierte Host-Aktion verfügbar (geführter Clone-Flow über Export+Import).",
                "- Windows-Shutdown wurde für Host+Guest gehärtet: USB-Cleanup startet früher und läuft mit erweitertem Zeitbudget.",
                "- USB-Detach/Unshare beim Herunterfahren bleibt im Safe-Mode (ohne späte Elevation-/Service-Starts), um PowerShell-/sc.exe-Fehler zu vermeiden.",
                "- SessionEnding blockt Windows jetzt kurz länger, damit aktive USB-Verbindungen sauber gelöst und für andere VMs wieder frei werden."
            });

            var dialog = new ContentDialog
            {
                XamlRoot = hostContent.XamlRoot,
                Title = "HyperTool wurde aktualisiert",
                Content = infoLines,
                PrimaryButtonText = "Release Notes öffnen",
                CloseButtonText = "Schließen",
                DefaultButton = ContentDialogButton.Primary
            };

            try
            {
                var result = await dialog.ShowAsync();
                if (result == ContentDialogResult.Primary)
                {
                    TryOpenUrl(releaseUrl);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not show host update info dialog.");
                return;
            }

            config.LastSeenHostToolVersion = currentVersionNormalized;
            config.LastSeenHostWhatsNewNoticeVersion = CurrentHostWhatsNewNoticeVersion;
            if (!configService.TrySave(configPath, config, out var errorMessage) && !string.IsNullOrWhiteSpace(errorMessage))
            {
                Log.Warning("Could not persist host tool version marker after update info dialog. Error={Error}", errorMessage);
            }
        }
        finally
        {
            if (restoreHiddenAfterDialog)
            {
                try
                {
                    _mainWindow?.AppWindow.Hide();
                }
                catch
                {
                }
            }
        }
    }

    private async Task<FrameworkElement?> WaitForMainWindowXamlRootAsync()
    {
        for (var attempt = 0; attempt < 12; attempt++)
        {
            if (_mainWindow?.Content is FrameworkElement hostContent && hostContent.XamlRoot is not null)
            {
                return hostContent;
            }

            await Task.Delay(120);
        }

        return null;
    }

    private static string ResolveCurrentApplicationVersion()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(informational))
            {
                return informational.Split('+')[0].Trim();
            }

            var executablePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(executablePath))
            {
                var fileVersion = FileVersionInfo.GetVersionInfo(executablePath).FileVersion;
                if (!string.IsNullOrWhiteSpace(fileVersion))
                {
                    return fileVersion.Trim();
                }
            }

            var assemblyVersion = assembly.GetName().Version?.ToString();
            return string.IsNullOrWhiteSpace(assemblyVersion) ? string.Empty : assemblyVersion.Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string NormalizeVersionForComparison(string? versionText)
    {
        var normalized = (versionText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return string.Empty;
        }

        normalized = normalized.Split('+')[0].Trim();
        if (normalized.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[1..].Trim();
        }

        var parts = normalized
            .Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => int.TryParse(part, out var value) ? value : -1)
            .ToList();

        if (parts.Count < 2 || parts.Count > 4 || parts.Any(value => value < 0))
        {
            return normalized;
        }

        while (parts.Count > 3 && parts[^1] == 0)
        {
            parts.RemoveAt(parts.Count - 1);
        }

        return string.Join('.', parts);
    }

    private static string BuildReleaseNotesUrl(HyperToolConfig config)
    {
        var owner = config.Update?.GitHubOwner?.Trim();
        var repo = config.Update?.GitHubRepo?.Trim();

        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo))
        {
            return "https://github.com/KaKTools/HyperTool/releases";
        }

        return $"https://github.com/{owner}/{repo}/releases";
    }

    private static void TryOpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
        }
    }

    private void AttachMainWindowHandlers(MainWindow window)
    {
        window.AppWindow.Closing += (_, eventArgs) =>
        {
            if (_isThemeWindowReopenInProgress || _isExitRequested)
            {
                return;
            }

            if (_mainViewModel is null)
            {
                return;
            }

            if (!_mainViewModel.TryPromptSaveConfigOnClose())
            {
                eventArgs.Cancel = true;
                return;
            }

            if (!_isTrayFunctional || !_minimizeToTray)
            {
                _isExitRequested = true;
                StopBackgroundOperationsForExit();
                return;
            }

            eventArgs.Cancel = true;
            window.AppWindow.Hide();
        };

        window.Closed += async (_, _) =>
        {
            // During window reopen the previous window can close after the new one
            // is already active. Ignore stale close events so global services stay alive.
            if (!ReferenceEquals(window, _mainWindow))
            {
                return;
            }

            if (_isThemeWindowReopenInProgress)
            {
                return;
            }

            _isExitRequested = true;
            StopBackgroundOperationsForExit();
            UnregisterSessionEndingHook();

            await ExecuteUsbShutdownCleanupAsync();

            _trayControlCenterService?.Dispose();
            _trayControlCenterService = null;
            _trayService?.Dispose();
            _trayService = null;
            ShutdownSingleInstanceInfrastructure();
            Log.Information("HyperTool exited.");
            Log.CloseAndFlush();
        };
    }

    public async Task ReopenMainWindowForThemeChangeAsync()
    {
        if (_isThemeWindowReopenInProgress)
        {
            return;
        }

        if (_mainWindow is null || _mainViewModel is null || _themeService is null)
        {
            return;
        }

        _mainViewModel.SuppressVmOffUsbAutoDetach(TimeSpan.FromMinutes(4), "window-reopen-theme");
        _mainViewModel.SuppressGuestDisconnectUsbAutoDetach(TimeSpan.FromMinutes(4), "window-reopen-theme");
        ExtendHostUsbTunnelSelfHealSuppression(TimeSpan.FromMinutes(4), "window-reopen-theme");

        _isThemeWindowReopenInProgress = true;
        var previousWindow = _mainWindow;

        try
        {
            PointInt32 previousPosition;
            SizeInt32 previousSize;
            bool previousVisible;

            try
            {
                previousPosition = previousWindow.AppWindow.Position;
                previousSize = previousWindow.AppWindow.Size;
                previousVisible = previousWindow.AppWindow.IsVisible;
            }
            catch
            {
                previousPosition = new PointInt32(120, 120);
                previousSize = new SizeInt32(MainWindow.DefaultWindowWidth, MainWindow.DefaultWindowHeight);
                previousVisible = true;
            }

            _trayControlCenterService?.Dispose();
            _trayControlCenterService = null;
            _trayService?.Dispose();
            _trayService = null;

            _themeService.ApplyTheme(_mainViewModel.UiTheme);

            var nextWindow = new MainWindow(_themeService, _mainViewModel, showStartupSplash: false);
            await nextWindow.ShowLifecycleGuardAsync("Design wird neu geladen …");
            AttachMainWindowHandlers(nextWindow);
            _mainWindow = nextWindow;

            TryInitializeTray(nextWindow, _mainViewModel);
            // Keep host communication services running during window reopen.
            // Restarting tunnel/listeners causes guest-attached devices to fall back to shared.
            _hostHyperVMonitorEnabled = _mainViewModel.UiDebugLoggingEnabled;

            try
            {
                nextWindow.AppWindow.Move(previousPosition);
                nextWindow.AppWindow.Resize(previousSize);
            }
            catch
            {
            }

            if (previousVisible)
            {
                try
                {
                    previousWindow.AppWindow.Hide();
                }
                catch
                {
                }

                await Task.Delay(70);

                try
                {
                    previousWindow.Close();
                }
                catch
                {
                }

                await Task.Delay(50);

                try
                {
                    nextWindow.AppWindow.Show();
                }
                catch
                {
                }

                nextWindow.Activate();
                await nextWindow.HideLifecycleGuardAsync();
            }
            else if (_isTrayFunctional && _minimizeToTray)
            {
                try
                {
                    nextWindow.AppWindow.Hide();
                }
                catch
                {
                }

                try
                {
                    previousWindow.Close();
                }
                catch
                {
                }

                await nextWindow.HideLifecycleGuardAsync();
            }

            _ = RefreshHostRuntimeStateAfterWindowReopenAsync();

            _mainViewModel.SuppressVmOffUsbAutoDetach(TimeSpan.FromMinutes(3), "window-reopen-post-refresh");
            _mainViewModel.SuppressGuestDisconnectUsbAutoDetach(TimeSpan.FromMinutes(3), "window-reopen-post-refresh");
            ExtendHostUsbTunnelSelfHealSuppression(TimeSpan.FromMinutes(3), "window-reopen-post-refresh");
        }
        finally
        {
            _isThemeWindowReopenInProgress = false;
        }
    }

    private void ExtendHostUsbTunnelSelfHealSuppression(TimeSpan duration, string reason)
    {
        var now = DateTimeOffset.UtcNow;
        var untilUtc = now.Add(duration);
        if (untilUtc <= _suppressHostUsbTunnelSelfHealUntilUtc)
        {
            return;
        }

        _suppressHostUsbTunnelSelfHealUntilUtc = untilUtc;
        Log.Debug("Host USB Hyper-V tunnel self-heal suppression extended. Reason={Reason}; UntilUtc={UntilUtc}; DurationSeconds={DurationSeconds}",
            reason,
            untilUtc,
            (int)Math.Max(0, duration.TotalSeconds));
    }

    private async Task RefreshHostRuntimeStateAfterWindowReopenAsync()
    {
        try
        {
            await Task.Delay(220);

            if (_mainViewModel is null || _isExitRequested)
            {
                return;
            }

            await _mainViewModel.RefreshUsbRuntimeAvailabilityAsync();
            await _mainViewModel.RefreshUsbDevicesFromTrayAsync();
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Post-reopen host runtime refresh failed.");
        }
    }

    private static void EnsureControlResources()
    {
        if (Current is not Application app)
        {
            return;
        }

        var resources = app.Resources;

        EnsureBrushResource(resources, "TabViewScrollButtonBackground", Windows.UI.Color.FromArgb(0x00, 0x00, 0x00, 0x00));
        EnsureBrushResource(resources, "TabViewScrollButtonBackgroundPointerOver", Windows.UI.Color.FromArgb(0x1F, 0x80, 0x80, 0x80));
        EnsureBrushResource(resources, "TabViewScrollButtonBackgroundPressed", Windows.UI.Color.FromArgb(0x33, 0x80, 0x80, 0x80));
        EnsureBrushResource(resources, "TabViewScrollButtonForeground", Colors.WhiteSmoke);
        EnsureBrushResource(resources, "TabViewScrollButtonForegroundPointerOver", Colors.White);
        EnsureBrushResource(resources, "TabViewScrollButtonForegroundPressed", Colors.White);
        EnsureBrushResource(resources, "TabViewScrollButtonForegroundDisabled", Windows.UI.Color.FromArgb(0x8F, 0xB0, 0xB0, 0xB0));

        EnsureBrushResource(resources, "TabViewButtonBackground", Windows.UI.Color.FromArgb(0x00, 0x00, 0x00, 0x00));
        EnsureBrushResource(resources, "TabViewButtonBackgroundPointerOver", Windows.UI.Color.FromArgb(0x1F, 0x90, 0x90, 0x90));
        EnsureBrushResource(resources, "TabViewButtonBackgroundPressed", Windows.UI.Color.FromArgb(0x33, 0x90, 0x90, 0x90));
        EnsureBrushResource(resources, "TabViewButtonForeground", Colors.WhiteSmoke);
        EnsureBrushResource(resources, "TabViewButtonForegroundPointerOver", Colors.White);
        EnsureBrushResource(resources, "TabViewButtonForegroundPressed", Colors.White);
        EnsureBrushResource(resources, "TabViewButtonForegroundDisabled", Windows.UI.Color.FromArgb(0x7F, 0xA5, 0xA5, 0xA5));
        EnsureBrushResource(resources, "TabViewButtonBorderBrush", Windows.UI.Color.FromArgb(0x00, 0x00, 0x00, 0x00));
        EnsureBrushResource(resources, "TabViewButtonBorderBrushPointerOver", Windows.UI.Color.FromArgb(0x3F, 0x90, 0x90, 0x90));
        EnsureBrushResource(resources, "TabViewButtonBorderBrushPressed", Windows.UI.Color.FromArgb(0x55, 0x90, 0x90, 0x90));

        try
        {
            var hasXamlControlsResources = resources.MergedDictionaries.OfType<XamlControlsResources>().Any();
            if (!hasXamlControlsResources)
            {
                resources.MergedDictionaries.Add(new XamlControlsResources());
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "XamlControlsResources registration failed; continuing with fallback resources only.");
        }
    }

    private static void EnsureBrushResource(ResourceDictionary resources, string key, Windows.UI.Color color)
    {
        if (resources.ContainsKey(key))
        {
            return;
        }

        resources[key] = new SolidColorBrush(color);
    }

    public async Task TriggerRainbowPrincessModeAsync()
    {
        _rainbowPrincessModeCts?.Cancel();

        var cts = new CancellationTokenSource();
        _rainbowPrincessModeCts = cts;
        var startedAtUtc = DateTimeOffset.UtcNow;

        try
        {
            while (DateTimeOffset.UtcNow - startedAtUtc < TimeSpan.FromSeconds(30))
            {
                cts.Token.ThrowIfCancellationRequested();

                var seconds = (DateTimeOffset.UtcNow - startedAtUtc).TotalSeconds;
                ApplyRainbowPrincessPalette(seconds);

                await Task.Delay(95, cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_rainbowPrincessModeCts, cts))
            {
                _rainbowPrincessModeCts = null;
                RestoreConfiguredThemeAfterRainbowMode();
            }
        }
    }

    private void ApplyRainbowPrincessPalette(double timeSeconds)
    {
        if (Current?.Resources is not ResourceDictionary resources)
        {
            return;
        }

        var baseHue = (timeSeconds * 160d) % 360d;

        foreach (var key in RainbowPaletteKeys)
        {
            var offset = (Math.Abs(key.GetHashCode()) % 360 + baseHue) % 360;
            var saturation = key.Contains("Text", StringComparison.Ordinal) ? 0.24 : 0.76;
            var value = key.Contains("Background", StringComparison.Ordinal) ? 0.33 : 0.92;
            var alpha = key == "AccentSoftBrush" ? (byte)0x8A : (byte)0xFF;
            var color = HsvToColor(offset, saturation, value, alpha);
            SetBrushColorValue(resources, key, color);
        }

        if (_mainWindow?.AppWindow?.TitleBar is AppWindowTitleBar titleBar)
        {
            var titleColor = HsvToColor((baseHue + 35d) % 360d, 0.82, 0.66, 0xFF);
            var textColor = HsvToColor((baseHue + 195d) % 360d, 0.16, 0.99, 0xFF);

            titleBar.BackgroundColor = titleColor;
            titleBar.InactiveBackgroundColor = titleColor;
            titleBar.ButtonBackgroundColor = titleColor;
            titleBar.ButtonHoverBackgroundColor = HsvToColor((baseHue + 58d) % 360d, 0.90, 0.74, 0xFF);
            titleBar.ButtonPressedBackgroundColor = HsvToColor((baseHue + 72d) % 360d, 0.95, 0.58, 0xFF);
            titleBar.ForegroundColor = textColor;
            titleBar.InactiveForegroundColor = textColor;
            titleBar.ButtonForegroundColor = textColor;
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonPressedForegroundColor = Colors.White;
        }
    }

    private void RestoreConfiguredThemeAfterRainbowMode()
    {
        var configuredTheme = _mainViewModel?.UiTheme ?? _themeService?.CurrentTheme ?? "Dark";
        _themeService?.ApplyTheme(configuredTheme);
    }

    public async Task TriggerTrollModeAsync()
    {
        _rainbowPrincessModeCts?.Cancel();
        _trollModeCts?.Cancel();

        var cts = new CancellationTokenSource();
        var trollSoundTask = TryPlayTrollExplosionSoundAsync(cts.Token);
        _trollModeCts = cts;
        var startedAtUtc = DateTimeOffset.UtcNow;
        PointInt32? basePosition = null;

        try
        {
            if (_mainWindow?.AppWindow is AppWindow appWindow)
            {
                basePosition = appWindow.Position;
            }

            EnsureTrollOverlayLayer();
            ResetTrollOverlayScene();
        }
        catch
        {
        }

        try
        {
            while (DateTimeOffset.UtcNow - startedAtUtc < TimeSpan.FromSeconds(30))
            {
                cts.Token.ThrowIfCancellationRequested();

                var seconds = (DateTimeOffset.UtcNow - startedAtUtc).TotalSeconds;
                ApplyTrollPalette(seconds);
                UpdateTrollOverlayScene(seconds);
                ApplyTrollSceneWarp(seconds);

                await Task.Delay(80, cts.Token);
            }

            await PlayTrollRecoveryMomentAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            cts.Cancel();

            try
            {
                await trollSoundTask;
            }
            catch
            {
            }

            if (ReferenceEquals(_trollModeCts, cts))
            {
                _trollModeCts = null;

                try
                {
                    await FadeOutTrollOverlayForRestartAsync();
                }
                catch
                {
                }

                HideTrollOverlay();
                RestoreMainWindowPosition(basePosition);

                try
                {
                    RestoreConfiguredThemeAfterRainbowMode();
                    _mainWindow?.RebuildLayoutForCurrentTheme();
                }
                catch
                {
                    RestoreConfiguredThemeAfterRainbowMode();
                }
            }
        }
    }

    private static async Task TryPlayTrollExplosionSoundAsync(CancellationToken cancellationToken)
    {
        var soundPath = Path.Combine(AppContext.BaseDirectory, "Assets", "troll.mp3");
        if (!File.Exists(soundPath))
        {
            return;
        }

        MediaPlayer? player = null;
        try
        {
            player = new MediaPlayer
            {
                AudioCategory = MediaPlayerAudioCategory.SoundEffects,
                AutoPlay = false,
                IsMuted = false,
                Volume = 0.82
            };

            player.Source = MediaSource.CreateFromUri(new Uri(soundPath));
            player.Play();

            var playbackEnded = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnMediaEnded(MediaPlayer sender, object args) => playbackEnded.TrySetResult(null);
            void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) => playbackEnded.TrySetResult(null);

            player.MediaEnded += OnMediaEnded;
            player.MediaFailed += OnMediaFailed;

            try
            {
                var cancellationTask = Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                await Task.WhenAny(playbackEnded.Task, cancellationTask);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                player.MediaEnded -= OnMediaEnded;
                player.MediaFailed -= OnMediaFailed;
            }
        }
        catch
        {
        }
        finally
        {
            try
            {
                player?.Pause();
            }
            catch
            {
            }

            player?.Dispose();
        }
    }

    private void ApplyTrollPalette(double seconds)
    {
        if (Current?.Resources is not ResourceDictionary resources)
        {
            return;
        }

        Windows.UI.Color pageColor;
        Windows.UI.Color panelColor;
        Windows.UI.Color borderColor;
        Windows.UI.Color accentColor;
        Windows.UI.Color accentStrongColor;
        Windows.UI.Color textPrimaryColor;
        Windows.UI.Color textMutedColor;

        if (seconds < 8d)
        {
            var dim = Math.Clamp(seconds / 8d, 0d, 1d);
            pageColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x16, 0x20, 0x34), Windows.UI.Color.FromArgb(0xFF, 0x10, 0x10, 0x12), dim);
            panelColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x24, 0x2E, 0x45), Windows.UI.Color.FromArgb(0xFF, 0x1D, 0x1D, 0x21), dim);
            borderColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x38, 0x46, 0x5E), Windows.UI.Color.FromArgb(0xFF, 0x44, 0x44, 0x49), dim);
            accentColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x72, 0xC6, 0xFF), Windows.UI.Color.FromArgb(0xFF, 0x7C, 0x89, 0x72), dim);
            accentStrongColor = MixColor(accentColor, Windows.UI.Color.FromArgb(0xFF, 0x96, 0x9F, 0x89), 0.4d);
            textPrimaryColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0xE8, 0xF0, 0xFF), Windows.UI.Color.FromArgb(0xFF, 0xD2, 0xD2, 0xD4), dim);
            textMutedColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0xA4, 0xB2, 0xC8), Windows.UI.Color.FromArgb(0xFF, 0x9A, 0x9A, 0x9F), dim);
        }
        else if (seconds < 20d)
        {
            var pulse = (Math.Sin(seconds * 6d) + 1d) / 2d;
            var impactFlash = ((int)(seconds * 5d) % 9 == 0) ? 1d : 0d;
            pageColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x0F, 0x0F, 0x11), Windows.UI.Color.FromArgb(0xFF, 0x1B, 0x14, 0x14), impactFlash * 0.55d);
            panelColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x1A, 0x1A, 0x1C), Windows.UI.Color.FromArgb(0xFF, 0x26, 0x1B, 0x1A), impactFlash * 0.55d);
            borderColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x45, 0x45, 0x49), Windows.UI.Color.FromArgb(0xFF, 0x8A, 0x53, 0x3B), impactFlash * 0.70d);
            accentColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x7B, 0xB1, 0x56), Windows.UI.Color.FromArgb(0xFF, 0xC7, 0x6A, 0x28), pulse * 0.5d + impactFlash * 0.35d);
            accentStrongColor = MixColor(accentColor, Windows.UI.Color.FromArgb(0xFF, 0xE5, 0x9A, 0x44), pulse * 0.35d + impactFlash * 0.5d);
            textPrimaryColor = Windows.UI.Color.FromArgb(0xFF, 0xD7, 0xD7, 0xD9);
            textMutedColor = Windows.UI.Color.FromArgb(0xFF, 0xAA, 0xAA, 0xAF);
        }
        else if (seconds < 25d)
        {
            var blast = (Math.Sin(seconds * 18d) + 1d) / 2d;
            pageColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x0E, 0x0E, 0x10), Windows.UI.Color.FromArgb(0xFF, 0x2C, 0x12, 0x0F), blast * 0.72d);
            panelColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x17, 0x17, 0x1A), Windows.UI.Color.FromArgb(0xFF, 0x3A, 0x1A, 0x14), blast * 0.72d);
            borderColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x4A, 0x4A, 0x4F), Windows.UI.Color.FromArgb(0xFF, 0xD5, 0x6C, 0x2E), blast * 0.90d);
            accentColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x8A, 0x8A, 0x8A), Windows.UI.Color.FromArgb(0xFF, 0xF0, 0x7D, 0x2D), blast * 0.92d);
            accentStrongColor = MixColor(accentColor, Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xC8, 0x72), blast * 0.58d);
            textPrimaryColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0xD0, 0xD0, 0xD2), Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xD5, 0xBA), blast * 0.36d);
            textMutedColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0xA4, 0xA4, 0xA8), Windows.UI.Color.FromArgb(0xFF, 0xD8, 0x9C, 0x79), blast * 0.4d);
        }
        else
        {
            var craterPulse = (Math.Sin(seconds * 4d) + 1d) / 2d;
            pageColor = Windows.UI.Color.FromArgb(0xFF, 0x06, 0x06, 0x07);
            panelColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x11, 0x11, 0x13), Windows.UI.Color.FromArgb(0xFF, 0x17, 0x13, 0x18), craterPulse * 0.35d);
            borderColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x34, 0x34, 0x39), Windows.UI.Color.FromArgb(0xFF, 0x52, 0x3D, 0x57), craterPulse * 0.45d);
            accentColor = MixColor(Windows.UI.Color.FromArgb(0xFF, 0x6A, 0x5A, 0x73), Windows.UI.Color.FromArgb(0xFF, 0x8D, 0x6B, 0x47), craterPulse * 0.45d);
            accentStrongColor = MixColor(accentColor, Windows.UI.Color.FromArgb(0xFF, 0xB7, 0x8A, 0x55), craterPulse * 0.35d);
            textPrimaryColor = Windows.UI.Color.FromArgb(0xFF, 0xCA, 0xCA, 0xCD);
            textMutedColor = Windows.UI.Color.FromArgb(0xFF, 0x95, 0x95, 0x9A);
        }

        SetBrushColorValue(resources, "PageBackgroundBrush", pageColor);
        SetBrushColorValue(resources, "PanelBackgroundBrush", panelColor);
        SetBrushColorValue(resources, "PanelBorderBrush", borderColor);
        SetBrushColorValue(resources, "TextPrimaryBrush", textPrimaryColor);
        SetBrushColorValue(resources, "TextMutedBrush", textMutedColor);
        SetBrushColorValue(resources, "AccentBrush", accentColor);
        SetBrushColorValue(resources, "AccentStrongBrush", accentStrongColor);
        SetBrushColorValue(resources, "AccentTextBrush", Windows.UI.Color.FromArgb(0xFF, 0x18, 0x18, 0x1A));
        SetBrushColorValue(resources, "SurfaceTopBrush", MixColor(panelColor, pageColor, 0.38d));
        SetBrushColorValue(resources, "SurfaceBottomBrush", MixColor(pageColor, Windows.UI.Color.FromArgb(0xFF, 0x05, 0x05, 0x06), 0.35d));
        SetBrushColorValue(resources, "SurfaceSoftBrush", MixColor(panelColor, pageColor, 0.24d));
        SetBrushColorValue(resources, "AccentSoftBrush", MixColor(Windows.UI.Color.FromArgb(0x74, accentColor.R, accentColor.G, accentColor.B), Windows.UI.Color.FromArgb(0x74, 0xA5, 0x55, 0x2D), seconds >= 20d ? 0.45d : 0.2d));

        if (_mainWindow?.AppWindow?.TitleBar is AppWindowTitleBar titleBar)
        {
            var titleBg = MixColor(panelColor, pageColor, 0.42d);
            var titleFg = textPrimaryColor;
            titleBar.BackgroundColor = titleBg;
            titleBar.InactiveBackgroundColor = titleBg;
            titleBar.ButtonBackgroundColor = titleBg;
            titleBar.ButtonHoverBackgroundColor = MixColor(titleBg, accentColor, 0.35d);
            titleBar.ButtonPressedBackgroundColor = MixColor(titleBg, accentStrongColor, 0.45d);
            titleBar.ForegroundColor = titleFg;
            titleBar.InactiveForegroundColor = titleFg;
            titleBar.ButtonForegroundColor = titleFg;
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonPressedForegroundColor = Colors.White;
        }
    }

    private void EnsureTrollOverlayLayer()
    {
        if (_mainWindow is null || _mainWindow.Content is not UIElement currentContent)
        {
            return;
        }

        if (_trollOverlayCanvas is not null && _trollOverlayHost is not null)
        {
            return;
        }

        Grid hostGrid;
        var sceneContainer = new Grid();
        if (currentContent is Grid existingGrid)
        {
            hostGrid = existingGrid;

            var existingChildren = existingGrid.Children.ToList();
            existingGrid.Children.Clear();
            foreach (var child in existingChildren)
            {
                sceneContainer.Children.Add(child);
            }

            existingGrid.Children.Add(sceneContainer);
            _trollSceneTarget = sceneContainer;
        }
        else
        {
            hostGrid = new Grid();
            _mainWindow.Content = hostGrid;
            sceneContainer.Children.Add(currentContent);
            hostGrid.Children.Add(sceneContainer);
            _trollSceneTarget = sceneContainer;
        }

        _trollOverlayHost = hostGrid;
        _trollOverlayDimmer = new Border
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x05, 0x05, 0x06)),
            Opacity = 0,
            IsHitTestVisible = false
        };

        _trollOverlayCrater = new Border
        {
            Width = 300,
            Height = 210,
            CornerRadius = new CornerRadius(160),
            BorderThickness = new Thickness(3),
            BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(0xAA, 0x8F, 0x5C, 0x37)),
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xD8, 0x03, 0x03, 0x04)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = new RotateTransform()
        };

        _trollOverlayCanvas = new Canvas
        {
            Opacity = 0,
            IsHitTestVisible = false
        };

        _trollOverlayBoss = new TextBlock
        {
            Text = UseLegacyTrollGlyphs ? "TROLL" : "🧌",
            FontSize = 230,
            Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = new ScaleTransform()
        };

        _trollOverlayStatus = new TextBlock
        {
            Text = string.Empty,
            FontSize = 28,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 26, 0, 0),
            IsHitTestVisible = false,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xC1, 0x88))
        };

        if (_trollSceneTarget is not null)
        {
            _trollSceneTranslate = new TranslateTransform();
            _trollSceneRotate = new RotateTransform();

            var group = new TransformGroup();
            group.Children.Add(_trollSceneRotate);
            group.Children.Add(_trollSceneTranslate);

            _trollSceneTarget.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
            _trollSceneTarget.RenderTransform = group;
        }

        Canvas.SetZIndex(_trollOverlayDimmer, 7000);
        Canvas.SetZIndex(_trollOverlayCrater, 7001);
        Canvas.SetZIndex(_trollOverlayCanvas, 7002);
        Canvas.SetZIndex(_trollOverlayBoss, 7003);
        Canvas.SetZIndex(_trollOverlayStatus, 7004);

        hostGrid.Children.Add(_trollOverlayDimmer);
        hostGrid.Children.Add(_trollOverlayCrater);
        hostGrid.Children.Add(_trollOverlayCanvas);
        hostGrid.Children.Add(_trollOverlayBoss);
        hostGrid.Children.Add(_trollOverlayStatus);
    }

    private void ResetTrollOverlayScene()
    {
        if (_trollOverlayCanvas is null)
        {
            return;
        }

        _trollOverlayCanvas.Children.Clear();
        _trollOverlayActors.Clear();

        if (_trollOverlayDimmer is not null)
        {
            _trollOverlayDimmer.Opacity = 0;
        }

        if (_trollOverlayCrater is not null)
        {
            _trollOverlayCrater.Opacity = 0;
        }

        if (_trollOverlayBoss is not null)
        {
            _trollOverlayBoss.Opacity = 0;
        }

        if (_trollOverlayStatus is not null)
        {
            _trollOverlayStatus.Opacity = 0;
            _trollOverlayStatus.Text = string.Empty;
        }

        _trollOverlayCanvas.Opacity = 0;
    }

    private void UpdateTrollOverlayScene(double seconds)
    {
        if (_trollOverlayHost is null || _trollOverlayCanvas is null)
        {
            return;
        }

        var width = _trollOverlayHost.ActualWidth;
        var height = _trollOverlayHost.ActualHeight;
        if (width < 64 || height < 64)
        {
            return;
        }

        var dimOpacity = seconds switch
        {
            < 8d => 0.16 + (seconds / 8d) * 0.32,
            < 20d => 0.46,
            < 25d => 0.62,
            _ => 0.66
        };

        var blastFlash = seconds >= 18d && ((int)(seconds * 15d) % 11 == 0);

        if (_trollOverlayDimmer is not null)
        {
            _trollOverlayDimmer.Opacity = dimOpacity;
            if (_trollOverlayDimmer.Background is SolidColorBrush dimBrush)
            {
                dimBrush.Color = blastFlash
                    ? Windows.UI.Color.FromArgb(0xEE, 0x30, 0x13, 0x0C)
                    : Windows.UI.Color.FromArgb(0xFF, 0x05, 0x05, 0x06);
            }
        }

        _trollOverlayCanvas.Opacity = seconds >= 5d ? 1 : 0;

        if (_trollOverlayCrater is not null)
        {
            if (seconds >= 22d)
            {
                var pulse = (Math.Sin(seconds * 5d) + 1d) / 2d;
                _trollOverlayCrater.Opacity = 0.45 + pulse * 0.35;
                _trollOverlayCrater.Width = 260 + pulse * 120;
                _trollOverlayCrater.Height = 180 + pulse * 90;

                if (_trollOverlayCrater.RenderTransform is RotateTransform rotate)
                {
                    rotate.Angle = Math.Sin(seconds * 1.7d) * 4d;
                }
            }
            else
            {
                _trollOverlayCrater.Opacity = 0;
            }
        }

        var targetActors = seconds switch
        {
            < 8d => 10,
            < 20d => 26,
            < 25d => 40,
            < 27d => 28,
            _ => 54
        };

        var isFinalBossPhase = seconds >= 27d;
        if (_trollOverlayBoss is not null)
        {
            if (isFinalBossPhase)
            {
                var pulse = (Math.Sin(seconds * 20d) + 1d) / 2d;
                _trollOverlayBoss.Opacity = 0.52 + pulse * 0.46;
                _trollOverlayBoss.Text = pulse > 0.62
                    ? (UseLegacyTrollGlyphs ? "TROLL" : "🧌")
                    : (UseLegacyTrollGlyphs ? "BOOM" : "💥");
                if (_trollOverlayBoss.RenderTransform is ScaleTransform scale)
                {
                    scale.ScaleX = 1.12 + pulse * 0.82;
                    scale.ScaleY = 1.12 + pulse * 0.82;
                }
            }
            else
            {
                _trollOverlayBoss.Opacity = 0;
            }
        }

        if (_trollOverlayStatus is not null)
        {
            if (isFinalBossPhase)
            {
                _trollOverlayStatus.Text = "TROLL CORE MELTDOWN";
                _trollOverlayStatus.Opacity = 0.88;
                if (_trollOverlayStatus.Foreground is SolidColorBrush fg)
                {
                    fg.Color = ((int)(seconds * 18d) % 2 == 0)
                        ? Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xB3, 0x6A)
                        : Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xE2, 0xA8);
                }
            }
            else
            {
                _trollOverlayStatus.Opacity = 0;
                _trollOverlayStatus.Text = string.Empty;
            }
        }

        while (_trollOverlayActors.Count < targetActors)
        {
            SpawnTrollActor(width, height);
        }

        while (_trollOverlayActors.Count > targetActors && _trollOverlayActors.Count > 0)
        {
            var last = _trollOverlayActors[^1];
            _trollOverlayCanvas.Children.Remove(last.Sprite);
            _trollOverlayActors.RemoveAt(_trollOverlayActors.Count - 1);
        }

        foreach (var actor in _trollOverlayActors)
        {
            var velocityBoost = seconds >= 20d ? 1.55d : (seconds >= 12d ? 1.2d : 1d);
            actor.X += actor.VX * velocityBoost;
            actor.Y += actor.VY * velocityBoost;
            actor.Angle += actor.Spin;

            if (string.Equals(actor.Glyph, "🔥", StringComparison.Ordinal) || string.Equals(actor.Glyph, "FIRE", StringComparison.Ordinal))
            {
                actor.Y -= (seconds >= 20d ? 0.9d : 0.35d);
            }

            if ((string.Equals(actor.Glyph, "💥", StringComparison.Ordinal)
                || string.Equals(actor.Glyph, "BOOM", StringComparison.Ordinal)
                || string.Equals(actor.Glyph, "CRASH", StringComparison.Ordinal))
                && seconds >= 18d)
            {
                actor.Angle += actor.Spin * 0.8d;
            }

            if (actor.X < -80)
            {
                actor.X = width + 20;
            }
            else if (actor.X > width + 40)
            {
                actor.X = -60;
            }

            if (actor.Y < -80)
            {
                actor.Y = height + 20;
            }
            else if (actor.Y > height + 40)
            {
                actor.Y = -60;
            }

            if (actor.Sprite.RenderTransform is RotateTransform rotate)
            {
                rotate.Angle = actor.Angle;
            }

            Canvas.SetLeft(actor.Sprite, actor.X);
            Canvas.SetTop(actor.Sprite, actor.Y);
        }
    }

    private void SpawnTrollActor(double width, double height)
    {
        if (_trollOverlayCanvas is null)
        {
            return;
        }

        var glyph = TrollSprites[_trollRandom.Next(TrollSprites.Length)];
        var spriteSize = glyph switch
        {
            "🧌" => _trollRandom.Next(64, 110),
            "🔥" => _trollRandom.Next(52, 94),
            "💥" => _trollRandom.Next(58, 102),
            "TROLL" => _trollRandom.Next(68, 108),
            "FIRE" => _trollRandom.Next(62, 96),
            "BOOM" => _trollRandom.Next(64, 100),
            _ => _trollRandom.Next(42, 86)
        };

        var sprite = new TextBlock
        {
            Text = glyph,
            FontSize = spriteSize,
            Opacity = _trollRandom.NextDouble() * 0.35 + 0.58,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
            RenderTransform = new RotateTransform()
        };

        var actor = new TrollActorState
        {
            Sprite = sprite,
            Glyph = glyph,
            X = _trollRandom.NextDouble() * Math.Max(80, width - 40),
            Y = _trollRandom.NextDouble() * Math.Max(80, height - 40),
            VX = (_trollRandom.NextDouble() * 4.2d + 0.9d) * (_trollRandom.Next(0, 2) == 0 ? -1 : 1),
            VY = (_trollRandom.NextDouble() * 3.0d + 0.5d) * (_trollRandom.Next(0, 2) == 0 ? -1 : 1),
            Angle = _trollRandom.NextDouble() * 360d,
            Spin = (_trollRandom.NextDouble() * 7d + 1.2d) * (_trollRandom.Next(0, 2) == 0 ? -1 : 1)
        };

        _trollOverlayCanvas.Children.Add(sprite);
        _trollOverlayActors.Add(actor);
        Canvas.SetLeft(sprite, actor.X);
        Canvas.SetTop(sprite, actor.Y);
    }

    private void HideTrollOverlay()
    {
        ResetTrollSceneWarp();

        if (_trollOverlayHost is not null)
        {
            if (_trollOverlayDimmer is not null)
            {
                _trollOverlayHost.Children.Remove(_trollOverlayDimmer);
            }

            if (_trollOverlayCrater is not null)
            {
                _trollOverlayHost.Children.Remove(_trollOverlayCrater);
            }

            if (_trollOverlayCanvas is not null)
            {
                _trollOverlayHost.Children.Remove(_trollOverlayCanvas);
            }

            if (_trollOverlayBoss is not null)
            {
                _trollOverlayHost.Children.Remove(_trollOverlayBoss);
            }

            if (_trollOverlayStatus is not null)
            {
                _trollOverlayHost.Children.Remove(_trollOverlayStatus);
            }
        }

        if (_trollOverlayCanvas is not null)
        {
            _trollOverlayCanvas.Children.Clear();
            _trollOverlayCanvas.Opacity = 0;
        }

        _trollOverlayActors.Clear();

        if (_trollOverlayCrater is not null)
        {
            _trollOverlayCrater.Opacity = 0;
        }

        if (_trollOverlayDimmer is not null)
        {
            _trollOverlayDimmer.Opacity = 0;
        }

        if (_trollOverlayBoss is not null)
        {
            _trollOverlayBoss.Opacity = 0;
        }

        if (_trollOverlayStatus is not null)
        {
            _trollOverlayStatus.Opacity = 0;
            _trollOverlayStatus.Text = string.Empty;
        }

        _trollOverlayHost = null;
        _trollOverlayDimmer = null;
        _trollOverlayCrater = null;
        _trollOverlayCanvas = null;
        _trollOverlayBoss = null;
        _trollOverlayStatus = null;
        _trollSceneTarget = null;
        _trollSceneTranslate = null;
        _trollSceneRotate = null;
    }

    private void ApplyTrollSceneWarp(double seconds)
    {
        if (_trollSceneTranslate is null || _trollSceneRotate is null)
        {
            return;
        }

        if (seconds < 4d)
        {
            ResetTrollSceneWarp();
            return;
        }

        var intensity = seconds switch
        {
            < 9d => 2.4d,
            < 20d => 5.4d,
            < 25d => 8.2d,
            < 27d => 4.2d,
            _ => 11.5d
        };

        var wobbleX = Math.Sin(seconds * 31d) * intensity
                      + Math.Sin(seconds * 67d) * (intensity * 0.45d);
        var wobbleY = Math.Cos(seconds * 28d) * (intensity * 0.75d)
                      + Math.Sin(seconds * 53d) * (intensity * 0.32d);

        _trollSceneTranslate.X = wobbleX;
        _trollSceneTranslate.Y = wobbleY;

        var maxAngle = intensity * 0.35d;
        _trollSceneRotate.Angle = Math.Clamp(Math.Sin(seconds * 9.5d) * maxAngle, -8d, 8d);
    }

    private void ResetTrollSceneWarp()
    {
        if (_trollSceneTranslate is not null)
        {
            _trollSceneTranslate.X = 0;
            _trollSceneTranslate.Y = 0;
        }

        if (_trollSceneRotate is not null)
        {
            _trollSceneRotate.Angle = 0;
        }
    }

    private async Task PlayTrollRecoveryMomentAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_trollOverlayDimmer is not null)
        {
            _trollOverlayDimmer.Opacity = 0.42;
            if (_trollOverlayDimmer.Background is SolidColorBrush dimBrush)
            {
                dimBrush.Color = Windows.UI.Color.FromArgb(0xEA, 0x09, 0x1B, 0x10);
            }
        }

        if (_trollOverlayBoss is not null)
        {
            _trollOverlayBoss.Text = UseLegacyTrollGlyphs ? "OK" : "✅";
            _trollOverlayBoss.Opacity = 0.78;
            if (_trollOverlayBoss.RenderTransform is ScaleTransform scale)
            {
                scale.ScaleX = 1.12;
                scale.ScaleY = 1.12;
            }
        }

        if (_trollOverlayStatus is not null)
        {
            _trollOverlayStatus.Text = "SYSTEM RECOVERED";
            _trollOverlayStatus.Opacity = 0.96;
            if (_trollOverlayStatus.Foreground is SolidColorBrush fg)
            {
                fg.Color = Windows.UI.Color.FromArgb(0xFF, 0x9D, 0xFF, 0xBE);
            }
        }

        await Task.Delay(900, cancellationToken);

        if (_trollOverlayBoss is not null)
        {
            _trollOverlayBoss.Opacity = 0;
        }

        if (_trollOverlayStatus is not null)
        {
            _trollOverlayStatus.Opacity = 0;
            _trollOverlayStatus.Text = string.Empty;
        }
    }

    private async Task FadeOutTrollOverlayForRestartAsync()
    {
        if (_trollOverlayDimmer is null)
        {
            return;
        }

        if (_trollOverlayDimmer.Background is SolidColorBrush dimBrush)
        {
            dimBrush.Color = Windows.UI.Color.FromArgb(0xFF, 0x03, 0x03, 0x04);
        }

        var initialDim = _trollOverlayDimmer.Opacity;
        for (var step = 0; step < 7; step++)
        {
            var t = (step + 1) / 7d;
            _trollOverlayDimmer.Opacity = Math.Clamp(initialDim + (0.9d - initialDim) * t, 0d, 0.92d);

            if (_trollOverlayCanvas is not null)
            {
                _trollOverlayCanvas.Opacity = Math.Max(0d, _trollOverlayCanvas.Opacity * (1d - 0.2d));
            }

            if (_trollOverlayBoss is not null)
            {
                _trollOverlayBoss.Opacity = Math.Max(0d, _trollOverlayBoss.Opacity * (1d - 0.24d));
            }

            if (_trollOverlayStatus is not null)
            {
                _trollOverlayStatus.Opacity = Math.Max(0d, _trollOverlayStatus.Opacity * (1d - 0.24d));
            }

            await Task.Delay(24);
        }

        await Task.Delay(80);
    }

    private void ApplyTrollShake(double seconds, PointInt32? basePosition)
    {
        RestoreMainWindowPosition(basePosition);
    }

    private void RestoreMainWindowPosition(PointInt32? basePosition)
    {
        if (basePosition is null || _mainWindow?.AppWindow is not AppWindow appWindow)
        {
            return;
        }

        try
        {
            appWindow.Move(basePosition.Value);
        }
        catch
        {
        }
    }

    private static Windows.UI.Color MixColor(Windows.UI.Color from, Windows.UI.Color to, double amount)
    {
        var t = Math.Clamp(amount, 0d, 1d);
        return Windows.UI.Color.FromArgb(
            LerpByte(from.A, to.A, t),
            LerpByte(from.R, to.R, t),
            LerpByte(from.G, to.G, t),
            LerpByte(from.B, to.B, t));
    }

    private static byte LerpByte(byte from, byte to, double amount)
    {
        return (byte)Math.Clamp((int)Math.Round(from + (to - from) * amount), 0, 255);
    }

    private static void SetBrushColorValue(ResourceDictionary resources, string key, Windows.UI.Color color)
    {
        if (resources.TryGetValue(key, out var existingValue) && existingValue is SolidColorBrush existingBrush)
        {
            existingBrush.Color = color;
            return;
        }

        resources[key] = new SolidColorBrush(color);
    }

    private static Windows.UI.Color HsvToColor(double hue, double saturation, double value, byte alpha)
    {
        var normalizedHue = hue % 360d;
        if (normalizedHue < 0d)
        {
            normalizedHue += 360d;
        }

        var chroma = value * saturation;
        var x = chroma * (1d - Math.Abs((normalizedHue / 60d) % 2d - 1d));
        var m = value - chroma;

        double rPrime;
        double gPrime;
        double bPrime;

        if (normalizedHue < 60d)
        {
            rPrime = chroma;
            gPrime = x;
            bPrime = 0d;
        }
        else if (normalizedHue < 120d)
        {
            rPrime = x;
            gPrime = chroma;
            bPrime = 0d;
        }
        else if (normalizedHue < 180d)
        {
            rPrime = 0d;
            gPrime = chroma;
            bPrime = x;
        }
        else if (normalizedHue < 240d)
        {
            rPrime = 0d;
            gPrime = x;
            bPrime = chroma;
        }
        else if (normalizedHue < 300d)
        {
            rPrime = x;
            gPrime = 0d;
            bPrime = chroma;
        }
        else
        {
            rPrime = chroma;
            gPrime = 0d;
            bPrime = x;
        }

        var r = (byte)Math.Clamp((int)Math.Round((rPrime + m) * 255d), 0, 255);
        var g = (byte)Math.Clamp((int)Math.Round((gPrime + m) * 255d), 0, 255);
        var b = (byte)Math.Clamp((int)Math.Round((bPrime + m) * 255d), 0, 255);
        return Windows.UI.Color.FromArgb(alpha, r, g, b);
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        if (IsRecoverableUiInteropError(e.Exception))
        {
            Log.Warning(
                e.Exception,
                "Recoverable UI interop error encountered. Continuing application. HResult={HResult}; Stack={Stack}",
                e.Exception.HResult,
                e.Exception.ToString());
            e.Handled = true;
            return;
        }

        ShowFatalErrorAndExit(e.Exception, "Ein unerwarteter UI-Fehler ist aufgetreten.");
        e.Handled = true;
    }

    private static bool IsRecoverableUiInteropError(Exception exception)
    {
        if (exception is InvalidCastException)
        {
            return true;
        }

        if (exception is System.Runtime.InteropServices.COMException comException)
        {
            return comException.HResult == unchecked((int)0x80004005)
                   || comException.HResult == unchecked((int)0x80004002)
                   || comException.HResult == unchecked((int)0x80004003);
        }

        return false;
    }

    private static string ResolveConfigPath()
    {
        try
        {
            var overridePath = Environment.GetEnvironmentVariable("HYPERTOOL_CONFIG_PATH");
            if (!string.IsNullOrWhiteSpace(overridePath))
            {
                return overridePath.Trim();
            }

            var localAppDataConfigPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HyperTool",
                "HyperTool.config.json");

            var localAppDataDirectory = Path.GetDirectoryName(localAppDataConfigPath);
            if (!string.IsNullOrWhiteSpace(localAppDataDirectory))
            {
                Directory.CreateDirectory(localAppDataDirectory);
            }

            return localAppDataConfigPath;
        }
        catch
        {
            return Path.Combine(AppContext.BaseDirectory, "HyperTool.config.json");
        }
    }

    private static void TryMigrateLegacyConfig(string targetConfigPath)
    {
        try
        {
            var legacyConfigPath = Path.Combine(AppContext.BaseDirectory, "HyperTool.config.json");
            if (string.Equals(legacyConfigPath, targetConfigPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!File.Exists(legacyConfigPath) || File.Exists(targetConfigPath))
            {
                return;
            }

            var targetDirectory = Path.GetDirectoryName(targetConfigPath);
            if (!string.IsNullOrWhiteSpace(targetDirectory))
            {
                Directory.CreateDirectory(targetDirectory);
            }

            File.Copy(legacyConfigPath, targetConfigPath, overwrite: false);
            Log.Information("Legacy config migrated from {LegacyConfigPath} to {TargetConfigPath}", legacyConfigPath, targetConfigPath);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Legacy config migration failed.");
        }
    }

    private static void TryRemoveLegacyUsbFirewallRules()
    {
        if (!ShouldRunLegacyUsbFirewallCleanupAtStartup())
        {
            Log.Information("Skipping legacy USB firewall cleanup at startup (opt-in disabled).");
            return;
        }

        try
        {
            var cleanupScript = "$legacyNames=@('HyperTool USB Discovery (UDP-In)','HyperTool USB Discovery (UDP-Out)','HyperTool Guest USB Discovery (UDP-Out)'); foreach($n in $legacyNames){ Get-NetFirewallRule -DisplayName $n -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue }; Get-NetFirewallRule -Direction Inbound -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match '(?i)usbipd' } | Remove-NetFirewallRule -ErrorAction SilentlyContinue";

            _ = Task.Run(() =>
            {
                try
                {
                    using var process = Process.Start(new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = "-NoProfile -NonInteractive -Command \"" + cleanupScript + "\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    });

                    process?.WaitForExit(12000);
                }
                catch (Exception ex)
                {
                    Log.Debug(ex, "Legacy firewall cleanup skipped.");
                }
            });
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Legacy firewall cleanup initialization skipped.");
        }
    }

    private static bool ShouldRunLegacyUsbFirewallCleanupAtStartup()
    {
        var value = Environment.GetEnvironmentVariable("HYPERTOOL_ENABLE_STARTUP_FIREWALL_CLEANUP");
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return string.Equals(value, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase);
    }

    private void TryInitializeTray(MainWindow mainWindow, MainViewModel mainViewModel)
    {
        _isTrayFunctional = false;

        try
        {
            Action requestExit = () => _ = RunExitSequenceAsync(mainWindow);

            _trayControlCenterService = new TrayControlCenterService(mainWindow.DispatcherQueue);
            _trayControlCenterService.Initialize(
                showMainWindowAction: () => EnqueueMainWindowAction(mainWindow, BringMainWindowToFront),
                hideMainWindowAction: () => EnqueueMainWindowAction(mainWindow, () => mainWindow.AppWindow.Hide()),
                isMainWindowVisible: () => GetMainWindowVisibility(mainWindow),
                getUiTheme: () => mainViewModel.UiTheme,
                getVms: () => mainViewModel.GetTrayVms(),
                getVmAdapters: vmName => mainViewModel.GetVmNetworkAdaptersForTrayAsync(vmName),
                getSwitches: () => mainViewModel.GetTraySwitches(),
                getUsbDevices: () => mainViewModel.GetUsbDevicesForTray(),
                selectUsbDeviceAction: busId => mainViewModel.SelectUsbDeviceForTrayAsync(busId),
                isTrayMenuEnabled: () => mainViewModel.UiEnableTrayMenu,
                refreshTrayDataAction: () => mainViewModel.RefreshTrayDataAsync(),
                subscribeTrayStateChanged: handler => mainViewModel.TrayStateChanged += handler,
                unsubscribeTrayStateChanged: handler => mainViewModel.TrayStateChanged -= handler,
                startVmAction: vmName => mainViewModel.StartVmFromTrayAsync(vmName),
                stopVmAction: vmName => mainViewModel.StopVmFromTrayAsync(vmName),
                restartVmAction: vmName => mainViewModel.RestartVmByNameCommand.ExecuteAsync(vmName),
                openConsoleAction: vmName => mainViewModel.OpenConsoleFromTrayAsync(vmName),
                createSnapshotAction: vmName => mainViewModel.CreateSnapshotFromTrayAsync(vmName),
                connectVmToSwitchAction: (vmName, switchName, adapterName) => mainViewModel.ConnectVmSwitchFromTrayAsync(vmName, switchName, adapterName),
                getSelectedUsbDevice: () => mainViewModel.GetSelectedUsbDeviceForTray(),
                refreshUsbDevicesAction: () => mainViewModel.RefreshUsbDevicesFromTrayAsync(),
                shareSelectedUsbAction: () => mainViewModel.ShareSelectedUsbFromTrayAsync(),
                unshareSelectedUsbAction: () => mainViewModel.UnshareSelectedUsbFromTrayAsync(),
                exitAction: requestExit);

            _trayService = new HyperTool.WinUI.Services.TrayService();
            _trayService.Initialize(
                showAction: () => EnqueueMainWindowAction(mainWindow, BringMainWindowToFront),
                hideAction: () => EnqueueMainWindowAction(mainWindow, () => mainWindow.AppWindow.Hide()),
                toggleControlCenterAction: () => _trayControlCenterService?.ToggleFull(),
                toggleControlCenterCompactAction: () => _trayControlCenterService?.ToggleCompact(),
                hideControlCenterAction: () => _trayControlCenterService?.Hide(),
                getUiTheme: () => mainViewModel.UiTheme,
                isWindowVisible: () => GetMainWindowVisibility(mainWindow),
                isTrayMenuEnabled: () => mainViewModel.UiEnableTrayMenu,
                getVms: () => mainViewModel.GetTrayVms(),
                getSwitches: () => mainViewModel.GetTraySwitches(),
                refreshTrayDataAction: () => mainViewModel.RefreshTrayDataAsync(),
                subscribeTrayStateChanged: handler => mainViewModel.TrayStateChanged += handler,
                unsubscribeTrayStateChanged: handler => mainViewModel.TrayStateChanged -= handler,
                startVmAction: vmName => mainViewModel.StartVmFromTrayAsync(vmName),
                stopVmAction: vmName => mainViewModel.StopVmFromTrayAsync(vmName),
                restartVmAction: vmName => mainViewModel.RestartVmByNameCommand.ExecuteAsync(vmName),
                openConsoleAction: vmName => mainViewModel.OpenConsoleFromTrayAsync(vmName),
                createSnapshotAction: vmName => mainViewModel.CreateSnapshotFromTrayAsync(vmName),
                connectVmToSwitchAction: (vmName, switchName) => mainViewModel.ConnectVmSwitchFromTrayAsync(vmName, switchName),
                disconnectVmSwitchAction: vmName => mainViewModel.DisconnectVmSwitchFromTrayAsync(vmName),
                getSelectedUsbDevice: () => mainViewModel.GetSelectedUsbDeviceForTray(),
                refreshUsbDevicesAction: () => mainViewModel.RefreshUsbDevicesFromTrayAsync(),
                shareSelectedUsbAction: () => mainViewModel.ShareSelectedUsbFromTrayAsync(),
                unshareSelectedUsbAction: () => mainViewModel.UnshareSelectedUsbFromTrayAsync(),
                exitAction: requestExit);

            _isTrayFunctional = true;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Tray initialization failed. App continues without tray icon.");
        }
    }

    private void AttachMainViewModelTrayStateRefreshHook(MainViewModel mainViewModel)
    {
        DetachMainViewModelTrayStateRefreshHook();

        _mainViewModelTrayStateChangedHandler = (_, _) =>
        {
            try
            {
                if (_isExitRequested || _isThemeWindowReopenInProgress)
                {
                    return;
                }

                if (Volatile.Read(ref _suppressTrayStateTriggeredUsbRefresh) > 0)
                {
                    return;
                }

                var now = DateTimeOffset.UtcNow;
                if ((now - _lastUsbTrayStateTriggeredRefreshUtc) < UsbTrayStateRefreshDebounceInterval)
                {
                    return;
                }

                _lastUsbTrayStateTriggeredRefreshUtc = now;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await RefreshHostUsbDevicesSafeAsync(force: false);
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "Host USB refresh after tray-state change failed.");
                    }
                });
            }
            catch
            {
            }
        };

        mainViewModel.TrayStateChanged += _mainViewModelTrayStateChangedHandler;
    }

    private void DetachMainViewModelTrayStateRefreshHook()
    {
        if (_mainViewModelTrayStateChangedHandler is null || _mainViewModel is null)
        {
            _mainViewModelTrayStateChangedHandler = null;
            return;
        }

        try
        {
            _mainViewModel.TrayStateChanged -= _mainViewModelTrayStateChangedHandler;
        }
        catch
        {
        }

        _mainViewModelTrayStateChangedHandler = null;
    }

    private static void EnqueueMainWindowAction(MainWindow mainWindow, Action action)
    {
        try
        {
            if (mainWindow.DispatcherQueue.HasThreadAccess)
            {
                action();
                return;
            }

            _ = mainWindow.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    action();
                }
                catch
                {
                }
            });
        }
        catch
        {
        }
    }

    private static bool GetMainWindowVisibility(MainWindow mainWindow)
    {
        try
        {
            if (mainWindow.DispatcherQueue.HasThreadAccess)
            {
                return mainWindow.AppWindow?.IsVisible ?? true;
            }

            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!mainWindow.DispatcherQueue.TryEnqueue(() =>
                {
                    try
                    {
                        completion.TrySetResult(mainWindow.AppWindow?.IsVisible ?? true);
                    }
                    catch (Exception ex)
                    {
                        completion.TrySetException(ex);
                    }
                }))
            {
                return true;
            }

            if (!completion.Task.Wait(TimeSpan.FromMilliseconds(500)))
            {
                return true;
            }

            return completion.Task.Result;
        }
        catch
        {
            return true;
        }
    }

    private async Task RunExitSequenceAsync(MainWindow mainWindow)
    {
        if (_isExitSequenceRunning)
        {
            return;
        }

        _isExitSequenceRunning = true;
        _isExitRequested = true;
        StopBackgroundOperationsForExit();

        try
        {
            var exitAnimationStopwatch = Stopwatch.StartNew();
            const int inlineExitAnimationDurationMs = 2000;

            try
            {
                await mainWindow.ShowLifecycleGuardAsync("Beende HyperTool …");
            }
            catch
            {
            }

            await ExecuteUsbShutdownCleanupAsync();

            _trayControlCenterService?.Dispose();
            _trayControlCenterService = null;
            _trayService?.Dispose();
            _trayService = null;

            var remainingMs = inlineExitAnimationDurationMs - (int)exitAnimationStopwatch.ElapsedMilliseconds;
            if (remainingMs > 0)
            {
                try
                {
                    await Task.Delay(remainingMs);
                }
                catch
                {
                }
            }

            try
            {
                mainWindow.AppWindow.Hide();
            }
            catch
            {
            }
        }
        catch
        {
        }
        finally
        {
            try
            {
                mainWindow.CloseAuxiliaryWindows();
                mainWindow.Close();
            }
            catch
            {
            }

            _isExitSequenceRunning = false;
        }
    }

    private async Task ExecuteUsbShutdownCleanupAsync(bool forceCleanupDuringSessionEnding = false)
    {
        if (Interlocked.Exchange(ref _usbShutdownCleanupStarted, 1) == 1)
        {
            return;
        }

        var sessionEndingActive = Interlocked.CompareExchange(ref _sessionEndingExitStarted, 0, 0) == 1
            || Environment.HasShutdownStarted
            || AppDomain.CurrentDomain.IsFinalizingForUnload();

        if (sessionEndingActive)
        {
            Log.Information("USB cleanup on shutdown running in safe mode because OS session ending is in progress.");
        }

        using var telemetryScope = OrchestrationTelemetry.Begin(
            operation: "host.shutdown.usb-cleanup",
            source: "App.ExecuteUsbShutdownCleanupAsync",
            fingerprint: $"session-ending:{sessionEndingActive}|forced:{forceCleanupDuringSessionEnding}");

        if (_mainViewModel is null)
        {
            telemetryScope.MarkSuccess("skipped-no-mainviewmodel");
            return;
        }

        if (!_mainViewModel.UsbUnshareOnExit && !forceCleanupDuringSessionEnding)
        {
            Log.Information("USB cleanup on shutdown skipped by setting (UsbUnshareOnExit=false).");
            telemetryScope.MarkSuccess("skipped-by-setting");
            return;
        }

        if (!_mainViewModel.UsbUnshareOnExit && forceCleanupDuringSessionEnding)
        {
            Log.Information("USB cleanup on shutdown is forced during SessionEnding although UsbUnshareOnExit=false.");
        }

        try
        {
            var detachOnly = sessionEndingActive;
            await _mainViewModel.UnshareAllSharedUsbOnShutdownAsync(detachOnlyDuringSessionEnding: detachOnly);
            telemetryScope.MarkSuccess(detachOnly ? "detach-only" : "full-cleanup");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "USB cleanup on shutdown failed.");
            telemetryScope.MarkFailure("cleanup-failed", ex);
        }
    }

    private void StopBackgroundOperationsForExit()
    {
        DetachMainViewModelTrayStateRefreshHook();
        StopUsbEventRefreshScheduling();
        StopUsbAutoRefreshLoop();
        StopUsbDiagnosticsLoop();
        StopUsbHostDiscoveryResponder();
        StopHostHyperVMonitorLoop();
        StopResourceMonitorLoop();

        lock (_usbDisconnectDebounceSync)
        {
            foreach (var cts in _pendingUsbDisconnectDebounceByKey.Values)
            {
                try
                {
                    cts.Cancel();
                }
                catch
                {
                }

                cts.Dispose();
            }

            _pendingUsbDisconnectDebounceByKey.Clear();
        }
    }

    private void RegisterSessionEndingHook()
    {
        lock (_sessionEndingHookSync)
        {
            if (_sessionEndingHookRegistered)
            {
                return;
            }

            try
            {
                SystemEvents.SessionEnding += OnSystemSessionEnding;
                _sessionEndingHookRegistered = true;
                Log.Debug("Windows SessionEnding-Hook registriert (Host).");
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Windows SessionEnding-Hook konnte nicht registriert werden (Host).");
            }
        }
    }

    private void UnregisterSessionEndingHook()
    {
        lock (_sessionEndingHookSync)
        {
            if (!_sessionEndingHookRegistered)
            {
                return;
            }

            try
            {
                SystemEvents.SessionEnding -= OnSystemSessionEnding;
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Windows SessionEnding-Hook konnte nicht deregistriert werden (Host).");
            }

            _sessionEndingHookRegistered = false;
        }
    }

    private void OnSystemSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        if (Interlocked.Exchange(ref _sessionEndingExitStarted, 1) == 1)
        {
            return;
        }

        _isExitRequested = true;

        try
        {
            StopBackgroundOperationsForExit();
            Log.Information("Windows SessionEnding erkannt. Hintergrund-Loops gestoppt. Reason={Reason}", e.Reason);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Stoppen der Hintergrund-Loops bei SessionEnding fehlgeschlagen.");
        }

        if (Interlocked.Exchange(ref _sessionEndingCleanupStarted, 1) == 1)
        {
            return;
        }

        try
        {
            _mainViewModel?.SetUsbShutdownCleanupMode(true);
        }
        catch
        {
        }

        var shutdownBlockEnabled = TryEnableShutdownBlockReason("HyperTool trennt USB-Verbindungen vor dem Herunterfahren …");
        try
        {
            var cleanupTask = Task.Run(() => ExecuteUsbShutdownCleanupAsync(forceCleanupDuringSessionEnding: true));
            if (!cleanupTask.Wait(TimeSpan.FromSeconds(HostSessionEndingCleanupTimeoutSeconds)))
            {
                Log.Warning("USB cleanup during SessionEnding reached timeout window. TimeoutSeconds={TimeoutSeconds}", HostSessionEndingCleanupTimeoutSeconds);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "USB cleanup during SessionEnding failed.");
        }
        finally
        {
            try
            {
                _mainViewModel?.SetUsbShutdownCleanupMode(false);
            }
            catch
            {
            }

            if (shutdownBlockEnabled)
            {
                TryDisableShutdownBlockReason();
            }
        }
    }

    private bool TryEnableShutdownBlockReason(string reason)
    {
        if (_mainWindow is null)
        {
            return false;
        }

        if (Interlocked.Exchange(ref _sessionEndingShutdownBlockActive, 1) == 1)
        {
            return true;
        }

        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_mainWindow);
            if (hwnd == nint.Zero)
            {
                Interlocked.Exchange(ref _sessionEndingShutdownBlockActive, 0);
                return false;
            }

            var created = ShutdownBlockReasonCreate(hwnd, reason);
            if (!created)
            {
                Interlocked.Exchange(ref _sessionEndingShutdownBlockActive, 0);
                return false;
            }

            Log.Debug("Windows shutdown temporarily blocked to finish USB cleanup. Reason={Reason}", reason);
            return true;
        }
        catch
        {
            Interlocked.Exchange(ref _sessionEndingShutdownBlockActive, 0);
            return false;
        }
    }

    private void TryDisableShutdownBlockReason()
    {
        if (_mainWindow is null)
        {
            Interlocked.Exchange(ref _sessionEndingShutdownBlockActive, 0);
            return;
        }

        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_mainWindow);
            if (hwnd != nint.Zero)
            {
                _ = ShutdownBlockReasonDestroy(hwnd);
            }
        }
        catch
        {
        }
        finally
        {
            Interlocked.Exchange(ref _sessionEndingShutdownBlockActive, 0);
        }
    }

    private void StartUsbDiagnosticsLoop()
    {
        StopUsbDiagnosticsLoop();

        var cts = new CancellationTokenSource();
        _usbDiagnosticsCts = cts;
        _usbDiagnosticsTask = Task.Run(() => RunUsbDiagnosticsLoopAsync(cts.Token));
    }

    private void StartHostHyperVMonitorLoop()
    {
        StopHostHyperVMonitorLoop();

        var cts = new CancellationTokenSource();
        _hostHyperVMonitorCts = cts;
        _hostHyperVMonitorTask = Task.Run(() => RunHostHyperVMonitorLoopAsync(cts.Token));
    }

    private void StopHostHyperVMonitorLoop()
    {
        try
        {
            _hostHyperVMonitorCts?.Cancel();
        }
        catch
        {
        }

        _hostHyperVMonitorCts?.Dispose();
        _hostHyperVMonitorCts = null;
        _hostHyperVMonitorTask = null;
    }

    private void StopUsbDiagnosticsLoop()
    {
        try
        {
            _usbDiagnosticsCts?.Cancel();
        }
        catch
        {
        }

        _usbDiagnosticsCts?.Dispose();
        _usbDiagnosticsCts = null;
        _usbDiagnosticsTask = null;
    }

    private void StartUsbAutoRefreshLoop()
    {
        StopUsbAutoRefreshLoop();

        var cts = new CancellationTokenSource();
        _usbAutoRefreshCts = cts;
        _usbAutoRefreshTask = Task.Run(() => RunUsbAutoRefreshLoopAsync(cts.Token));
    }

    private void StartUsbHostDiscoveryResponder()
    {
        StopUsbHostDiscoveryResponder();

        var cts = new CancellationTokenSource();
        _usbHostDiscoveryCts = cts;
        _usbHostDiscoveryTask = Task.Run(() => RunUsbHostDiscoveryResponderAsync(cts.Token));
    }

    private void StopUsbHostDiscoveryResponder()
    {
        try
        {
            _usbHostDiscoveryCts?.Cancel();
        }
        catch
        {
        }

        _usbHostDiscoveryCts?.Dispose();
        _usbHostDiscoveryCts = null;
        _usbHostDiscoveryTask = null;
    }

    private async Task RunUsbHostDiscoveryResponderAsync(CancellationToken cancellationToken)
    {
        try
        {
            await UsbHostDiscoveryService.RunHostResponderAsync(
                hostComputerName: Environment.MachineName,
                getHostAddresses: () => UsbHostDiscoveryService.GetLocalIpv4Addresses(),
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "USB host discovery responder failed.");
        }
    }

    private void StopUsbAutoRefreshLoop()
    {
        try
        {
            _usbAutoRefreshCts?.Cancel();
        }
        catch
        {
        }

        _usbAutoRefreshCts?.Dispose();
        _usbAutoRefreshCts = null;
        _usbAutoRefreshTask = null;
    }

    private void StopUsbEventRefreshScheduling()
    {
        List<CancellationTokenSource> activeRefreshSchedules;
        lock (_usbEventRefreshSync)
        {
            activeRefreshSchedules = _usbEventRefreshCtsByKey.Values.ToList();
            _usbEventRefreshCtsByKey.Clear();
        }

        foreach (var scheduleCts in activeRefreshSchedules)
        {
            try
            {
                scheduleCts.Cancel();
            }
            catch
            {
            }
            finally
            {
                scheduleCts.Dispose();
            }
        }
    }

    private void TriggerHostUsbRefreshForDiagnosticsEvent(string eventType, string? busId, string? hardwareId, string? sourceVmId, string? guestComputerName)
    {
        var refreshSchedulingKey = BuildUsbDiagnosticsRefreshSchedulingKey(eventType, busId, hardwareId, sourceVmId, guestComputerName);
        Log.Debug(
            "trace.host.usb_refresh.schedule EventType={EventType}; BusId={BusId}; HardwareId={HardwareId}; SourceVmId={SourceVmId}; GuestComputerName={GuestComputerName}; SchedulingKey={SchedulingKey}",
            eventType,
            busId,
            hardwareId,
            sourceVmId,
            guestComputerName,
            refreshSchedulingKey);

        var refreshCts = new CancellationTokenSource();
        CancellationTokenSource? previousCts = null;

        lock (_usbEventRefreshSync)
        {
            if (_usbEventRefreshCtsByKey.TryGetValue(refreshSchedulingKey, out previousCts))
            {
                _usbEventRefreshCtsByKey[refreshSchedulingKey] = refreshCts;
            }
            else
            {
                _usbEventRefreshCtsByKey.Add(refreshSchedulingKey, refreshCts);
            }
        }

        if (previousCts is not null)
        {
            try
            {
                previousCts.Cancel();
            }
            catch
            {
            }
            finally
            {
                previousCts.Dispose();
            }
        }

        var refreshToken = refreshCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(HostUsbRefreshEventDebounceInterval, refreshToken);
                Log.Debug(
                    "trace.host.usb_refresh.execute EventType={EventType}; BusId={BusId}; HardwareId={HardwareId}; SourceVmId={SourceVmId}; GuestComputerName={GuestComputerName}; SchedulingKey={SchedulingKey}",
                    eventType,
                    busId,
                    hardwareId,
                    sourceVmId,
                    guestComputerName,
                    refreshSchedulingKey);
                await RefreshHostUsbDevicesSafeAsync(force: true);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Deferred host USB refresh after diagnostics event failed.");
            }
            finally
            {
                lock (_usbEventRefreshSync)
                {
                    if (_usbEventRefreshCtsByKey.TryGetValue(refreshSchedulingKey, out var current)
                        && ReferenceEquals(current, refreshCts))
                    {
                        _usbEventRefreshCtsByKey.Remove(refreshSchedulingKey);
                    }
                }

                refreshCts.Dispose();
            }
        }, refreshToken);
    }

    private async Task RefreshHostUsbDevicesSafeAsync(bool force = false)
    {
        if (_mainViewModel is null
            || _isExitRequested
            || _isThemeWindowReopenInProgress)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (!force && (now - _lastHostUsbRefreshUtc) < HostUsbRefreshThrottleInterval)
        {
            return;
        }

        using var telemetryScope = OrchestrationTelemetry.Begin(
            operation: "host.usb.refresh.safe",
            source: "App.RefreshHostUsbDevicesSafeAsync",
            fingerprint: $"force:{force}");

        if (!await _hostUsbRefreshGate.WaitAsync(0))
        {
            // Avoid replay storms from periodic background ticks while a long refresh is running.
            // Only forced callers (diagnostics/manual critical paths) request a replay.
            if (force)
            {
                Interlocked.Exchange(ref _hostUsbRefreshReplayRequested, 1);
            }

            telemetryScope.MarkSuccess(force
                ? "gate-busy-replay-requested"
                : "gate-busy-skipped");

            return;
        }

        try
        {
            Log.Debug("trace.host.usb_refresh.begin Force={Force}; LastRefreshUtc={LastRefreshUtc}", force, _lastHostUsbRefreshUtc);
            string? newFingerprint = null;
            Interlocked.Increment(ref _suppressTrayStateTriggeredUsbRefresh);

            if (_mainWindow?.DispatcherQueue is { } queue && !queue.HasThreadAccess)
            {
                var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!queue.TryEnqueue(async () =>
                    {
                        try
                        {
                            if (_mainViewModel is null)
                            {
                                completion.TrySetResult(true);
                                return;
                            }

                            await _mainViewModel.RefreshUsbDevicesFromTrayAsync();
                            newFingerprint = ComputeUsbShareFingerprint();
                            completion.TrySetResult(true);
                        }
                        catch (Exception ex)
                        {
                            completion.TrySetException(ex);
                        }
                    }))
                {
                    telemetryScope.MarkFailure("dispatcher-enqueue-failed");
                    return;
                }

                await completion.Task;
            }
            else
            {
                await _mainViewModel.RefreshUsbDevicesFromTrayAsync();
                newFingerprint = ComputeUsbShareFingerprint();
            }

            _lastHostUsbRefreshUtc = DateTimeOffset.UtcNow;

            Log.Debug("trace.host.usb_refresh.done Force={Force}; FingerprintChanged={FingerprintChanged}; SubscriberCount={SubscriberCount}",
                force,
                newFingerprint is not null && !string.Equals(newFingerprint, _lastUsbShareStateFingerprint, StringComparison.Ordinal),
                _usbChangeNotificationHostListener?.SubscriberCount ?? 0);

            telemetryScope.MarkSuccess($"fingerprint:{newFingerprint ?? string.Empty}|subs:{_usbChangeNotificationHostListener?.SubscriberCount ?? 0}");

            if (!string.IsNullOrWhiteSpace(newFingerprint))
            {
                _ = TryScheduleUsbPushBroadcastForFingerprint(newFingerprint, "host-refresh");
            }
        }
        catch (Exception ex)
        {
            telemetryScope.MarkFailure("refresh-exception", ex);
            throw;
        }
        finally
        {
            Interlocked.Decrement(ref _suppressTrayStateTriggeredUsbRefresh);
            _hostUsbRefreshGate.Release();

            if (Interlocked.Exchange(ref _hostUsbRefreshReplayRequested, 0) == 1)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await RefreshHostUsbDevicesSafeAsync(force: true);
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "Deferred host USB refresh replay failed.");
                    }
                });
            }
        }
    }

    private async Task BroadcastUsbChangeNotificationAsync()
    {
        var listener = _usbChangeNotificationHostListener;
        if (listener is null)
        {
            return;
        }

        lock (_hostHyperVMetricsSync)
        {
            _metricUsbPushBroadcastAttempts++;
        }

        try
        {
            await listener.BroadcastAsync();
        }
        catch (Exception ex)
        {
            TrackHostHyperVFailure("usb-change-notification.broadcast", ex);
            lock (_hostHyperVMetricsSync)
            {
                _metricUsbPushBroadcastFailures++;
                _lastUsbPushBroadcastFailure = BuildExceptionSnapshot("usb-change-notification.broadcast", ex);
            }

            Log.Debug(ex, "USB change-notification broadcast failed.");
        }
    }

    private bool TryScheduleUsbPushBroadcastForCurrentSnapshot(string source)
    {
        var fingerprint = ComputeUsbShareFingerprint();
        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            return false;
        }

        return TryScheduleUsbPushBroadcastForFingerprint(fingerprint, source);
    }

    private bool TryScheduleUsbPushBroadcastForFingerprint(string fingerprint, string source)
    {
        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            return false;
        }

        TimeSpan? deferredDelay = null;
        var shouldBroadcastNow = false;

        lock (_usbPushBroadcastSync)
        {
            if (string.Equals(fingerprint, _lastUsbShareStateFingerprint, StringComparison.Ordinal))
            {
                // State returned to the already broadcast baseline (e.g. quick lock/unlock);
                // drop any stale deferred fingerprint so we do not broadcast an outdated snapshot.
                _pendingUsbShareStateFingerprint = string.Empty;
                return false;
            }

            var nowUtc = DateTimeOffset.UtcNow;
            var subscriberCount = _usbChangeNotificationHostListener?.SubscriberCount ?? 0;
            if (subscriberCount <= 0)
            {
                // Keep the baseline in sync while no guests are listening to avoid
                // pointless deferred broadcast scheduling during idle periods.
                _lastUsbShareStateFingerprint = fingerprint;
                _lastUsbPushBroadcastUtc = nowUtc;
                _pendingUsbShareStateFingerprint = string.Empty;
                return false;
            }

            var elapsedSinceLastBroadcast = nowUtc - _lastUsbPushBroadcastUtc;
            if (elapsedSinceLastBroadcast >= UsbPushBroadcastMinInterval)
            {
                _lastUsbShareStateFingerprint = fingerprint;
                _lastUsbPushBroadcastUtc = nowUtc;
                _pendingUsbShareStateFingerprint = string.Empty;
                shouldBroadcastNow = true;
            }
            else
            {
                _pendingUsbShareStateFingerprint = fingerprint;
                deferredDelay = UsbPushBroadcastMinInterval - elapsedSinceLastBroadcast;
            }
        }

        if (shouldBroadcastNow)
        {
            Log.Debug("USB share state changed - notifying guest subscribers via push channel. Source={Source}", source);
            _ = BroadcastUsbChangeNotificationAsync();
            return true;
        }

        if (deferredDelay.HasValue
            && Interlocked.CompareExchange(ref _usbPushBroadcastPending, 1, 0) == 0)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(deferredDelay.Value + TimeSpan.FromMilliseconds(50));
                    FlushPendingUsbPushBroadcast("deferred");
                }
                catch (Exception ex)
                {
                    Log.Debug(ex, "Deferred USB push broadcast scheduling failed.");
                }
                finally
                {
                    Interlocked.Exchange(ref _usbPushBroadcastPending, 0);
                }
            });
        }

        return false;
    }

    private void FlushPendingUsbPushBroadcast(string source)
    {
        string fingerprint;
        lock (_usbPushBroadcastSync)
        {
            fingerprint = _pendingUsbShareStateFingerprint;
            _pendingUsbShareStateFingerprint = string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(fingerprint))
        {
            _ = TryScheduleUsbPushBroadcastForFingerprint(fingerprint, source);
        }
    }

    private string ComputeUsbShareFingerprint()
    {
        if (_mainViewModel is null)
        {
            return string.Empty;
        }

        var deviceParts = _mainViewModel.UsbDevices
            .Where(d => !string.IsNullOrWhiteSpace(d.BusId))
            .OrderBy(d => d.BusId, StringComparer.OrdinalIgnoreCase)
            .Select(d => string.Concat(
                d.BusId,
                ":",
                d.IsShared,
                ":",
                d.IsAttached,
                ":",
                d.IsConnected,
                ":",
                (d.HardwareIdentityKey ?? d.HardwareId ?? string.Empty).Trim().ToUpperInvariant(),
                ":",
                (d.InstanceId ?? string.Empty).Trim().ToUpperInvariant(),
                ":",
                (d.Description ?? string.Empty).Trim()))
            .ToArray();

        var metadataParts = _mainViewModel.GetUsbDeviceMetadataSnapshot()
            .Where(entry => !string.IsNullOrWhiteSpace(entry.DeviceKey))
            .OrderBy(entry => entry.DeviceKey, StringComparer.OrdinalIgnoreCase)
            .Select(entry =>
                $"{entry.DeviceKey}:{entry.BlockInGuest}:{(entry.CustomName ?? string.Empty).Trim()}:{(entry.Comment ?? string.Empty).Trim()}")
            .ToArray();

        if (metadataParts.Length == 0)
        {
            return string.Join("|", deviceParts);
        }

        if (deviceParts.Length == 0)
        {
            return "meta:" + string.Join("|", metadataParts);
        }

        return string.Join("|", deviceParts) + "||meta:" + string.Join("|", metadataParts);
    }

    private void ProcessDiagnosticsAck(HyperVSocketDiagnosticsAck ack, bool isThemeRestart)
    {
        var eventType = (ack.EventType ?? string.Empty).Trim();
        var isUsbConnectionEvent = string.Equals(eventType, "usb-connected", StringComparison.OrdinalIgnoreCase)
            || string.Equals(eventType, "usb-disconnected", StringComparison.OrdinalIgnoreCase)
            || string.Equals(eventType, "usb-heartbeat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(eventType, "usb-export-stale-suspect", StringComparison.OrdinalIgnoreCase);

        lock (_hostHyperVMetricsSync)
        {
            _metricDiagnosticsAckReceived++;
            _lastDiagnosticsAckUtc = DateTimeOffset.UtcNow;
            _lastDiagnosticsAckEventType = ack.EventType;
        }

        Log.Debug(
            "trace.host.diagnostics_ack EventType={EventType}; BusId={BusId}; HardwareId={HardwareId}; GuestComputerName={GuestComputerName}; SourceVmId={SourceVmId}; IsUsbConnectionEvent={IsUsbConnectionEvent}",
            ack.EventType,
            ack.BusId,
            ack.HardwareId,
            ack.GuestComputerName,
            ack.SourceVmId,
            isUsbConnectionEvent);

        try
        {
            UsbGuestConnectionRegistry.UpdateFromDiagnosticsAck(ack);
        }
        catch (Exception ex)
        {
            TrackHostHyperVFailure("diagnostics-ack.registry-update", ex);
            Log.Warning(ex, "Diagnostics ack registry update failed. EventType={EventType}; BusId={BusId}", ack.EventType, ack.BusId);
        }

        if (!isUsbConnectionEvent)
        {
            try
            {
                if (_mainWindow?.DispatcherQueue is { } queue && !queue.HasThreadAccess)
                {
                    _ = queue.TryEnqueue(() =>
                    {
                        try
                        {
                            GuestNetworkDiagnosticsRegistry.UpdateFromDiagnosticsAck(ack);
                            _mainViewModel?.RefreshVmNetworkDiagnosticsFromRegistry();
                        }
                        catch (Exception ex)
                        {
                            TrackHostHyperVFailure("diagnostics-ack.network-update-dispatch", ex);
                            Log.Warning(ex, "Diagnostics ack network update failed. EventType={EventType}; BusId={BusId}", ack.EventType, ack.BusId);
                        }
                    });
                }
                else
                {
                    GuestNetworkDiagnosticsRegistry.UpdateFromDiagnosticsAck(ack);
                    _mainViewModel?.RefreshVmNetworkDiagnosticsFromRegistry();
                }
            }
            catch (Exception ex)
            {
                TrackHostHyperVFailure("diagnostics-ack.network-update", ex);
                Log.Warning(ex, "Diagnostics ack network update failed. EventType={EventType}; BusId={BusId}", ack.EventType, ack.BusId);
            }
        }

        if (!isUsbConnectionEvent
            && _mainViewModel is not null
            && !string.IsNullOrWhiteSpace(ack.GuestComputerName)
            && ack.GuestCpuPercent.HasValue
            && ack.GuestRamUsedGb.HasValue
            && ack.GuestRamTotalGb.HasValue)
        {
            try
            {
                if (_mainWindow?.DispatcherQueue is { } queue && !queue.HasThreadAccess)
                {
                    _ = queue.TryEnqueue(() =>
                    {
                        try
                        {
                            _mainViewModel.UpdateGuestResourceMonitoring(new ResourceMonitorPacket
                            {
                                Vm = ack.GuestComputerName,
                                SourceVmId = ack.SourceVmId,
                                Cpu = ack.GuestCpuPercent.Value,
                                RamUsed = ack.GuestRamUsedGb.Value,
                                RamTotal = ack.GuestRamTotalGb.Value,
                                SentAtUtc = ack.SentAtUtc ?? DateTime.UtcNow.ToString("O")
                            });
                        }
                        catch (Exception ex)
                        {
                            TrackHostHyperVFailure("diagnostics-ack.resource-update-dispatch", ex);
                            Log.Warning(ex, "Diagnostics ack resource update failed. EventType={EventType}; BusId={BusId}", ack.EventType, ack.BusId);
                        }
                    });
                }
                else
                {
                    _mainViewModel.UpdateGuestResourceMonitoring(new ResourceMonitorPacket
                    {
                        Vm = ack.GuestComputerName,
                        SourceVmId = ack.SourceVmId,
                        Cpu = ack.GuestCpuPercent.Value,
                        RamUsed = ack.GuestRamUsedGb.Value,
                        RamTotal = ack.GuestRamTotalGb.Value,
                        SentAtUtc = ack.SentAtUtc ?? DateTime.UtcNow.ToString("O")
                    });
                }
            }
            catch (Exception ex)
            {
                TrackHostHyperVFailure("diagnostics-ack.resource-update", ex);
                Log.Warning(ex, "Diagnostics ack resource update failed. EventType={EventType}; BusId={BusId}", ack.EventType, ack.BusId);
            }
        }

        if (_mainViewModel is not null
            && (!string.IsNullOrWhiteSpace(ack.BusId) || !string.IsNullOrWhiteSpace(ack.HardwareId))
            && string.Equals(eventType, "usb-disconnected", StringComparison.OrdinalIgnoreCase))
        {
            ScheduleUsbClientDisconnectEvent(ack.BusId, ack.HardwareId, ack.SourceVmId, ack.GuestComputerName);
        }

        if (_mainViewModel is not null
            && (!string.IsNullOrWhiteSpace(ack.BusId) || !string.IsNullOrWhiteSpace(ack.HardwareId))
            && string.Equals(eventType, "usb-connected", StringComparison.OrdinalIgnoreCase))
        {
            CancelPendingUsbClientDisconnectEvent(ack.BusId, ack.HardwareId, ack.SourceVmId, ack.GuestComputerName);
        }

        if (_mainViewModel is not null
            && (!string.IsNullOrWhiteSpace(ack.BusId) || !string.IsNullOrWhiteSpace(ack.HardwareId))
            && (string.Equals(eventType, "usb-connected", StringComparison.OrdinalIgnoreCase)
                || string.Equals(eventType, "usb-disconnected", StringComparison.OrdinalIgnoreCase)))
        {
            if (ShouldTriggerHostUsbRefreshForDiagnosticsEvent(ack))
            {
                TriggerHostUsbRefreshForDiagnosticsEvent(eventType, ack.BusId, ack.HardwareId, ack.SourceVmId, ack.GuestComputerName);
            }
        }

        if (!string.Equals(eventType, "usb-heartbeat", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(eventType, "usb-export-stale-suspect", StringComparison.OrdinalIgnoreCase))
        {
            Log.Information(
                isThemeRestart
                    ? "Hyper-V socket diagnostics acknowledged (theme restart). EventType={EventType}; BusId={BusId}; HardwareId={HardwareId}; GuestComputerName={GuestComputerName}; HostComputerName={HostComputerName}; GuestHyperVSocketActive={GuestHyperVSocketActive}; GuestRegistryServiceOk={GuestRegistryServiceOk}; GuestIpv4Address={GuestIpv4Address}; GuestIpv4SubnetMask={GuestIpv4SubnetMask}; GuestIpv4Gateway={GuestIpv4Gateway}; GuestCpuPercent={GuestCpuPercent}; GuestRamUsedGb={GuestRamUsedGb}; GuestRamTotalGb={GuestRamTotalGb}; GuestSentAtUtc={GuestSentAtUtc}; UsbTunnelActive={UsbTunnelActive}; RegistryServiceOk={RegistryServiceOk}"
                    : "Hyper-V socket diagnostics acknowledged. EventType={EventType}; BusId={BusId}; HardwareId={HardwareId}; GuestComputerName={GuestComputerName}; HostComputerName={HostComputerName}; GuestHyperVSocketActive={GuestHyperVSocketActive}; GuestRegistryServiceOk={GuestRegistryServiceOk}; GuestIpv4Address={GuestIpv4Address}; GuestIpv4SubnetMask={GuestIpv4SubnetMask}; GuestIpv4Gateway={GuestIpv4Gateway}; GuestCpuPercent={GuestCpuPercent}; GuestRamUsedGb={GuestRamUsedGb}; GuestRamTotalGb={GuestRamTotalGb}; GuestSentAtUtc={GuestSentAtUtc}; UsbTunnelActive={UsbTunnelActive}; RegistryServiceOk={RegistryServiceOk}",
                ack.EventType,
                ack.BusId,
                ack.HardwareId,
                ack.GuestComputerName,
                Environment.MachineName,
                ack.HyperVSocketActive,
                ack.RegistryServiceOk,
                ack.GuestIpv4Address,
                ack.GuestIpv4SubnetMask,
                ack.GuestIpv4Gateway,
                ack.GuestCpuPercent,
                ack.GuestRamUsedGb,
                ack.GuestRamTotalGb,
                ack.SentAtUtc,
                _usbHostTunnel?.IsRunning == true,
                HyperVSocketUsbHostTunnel.IsServiceRegistered());

            if (ack.HyperVSocketActive == true && ack.RegistryServiceOk == true)
            {
                Log.Information(
                    "Hyper-V socket stability confirmed by guest diagnostics. EventType={EventType}; GuestComputerName={GuestComputerName}; BusId={BusId}; HardwareId={HardwareId}",
                    ack.EventType,
                    ack.GuestComputerName,
                    ack.BusId,
                    ack.HardwareId);
            }
        }
    }

    private void ScheduleUsbClientDisconnectEvent(string? busId, string? hardwareId, string? sourceVmId, string? guestComputerName)
    {
        var correlationKey = BuildUsbDisconnectCorrelationKey(busId, hardwareId, sourceVmId, guestComputerName);
        if (string.IsNullOrWhiteSpace(correlationKey))
        {
            _ = HandleUsbClientDisconnectEventAsync(busId, hardwareId, sourceVmId, guestComputerName);
            return;
        }

        CancellationTokenSource? previousCts = null;
        var cts = new CancellationTokenSource();

        lock (_usbDisconnectDebounceSync)
        {
            if (_pendingUsbDisconnectDebounceByKey.TryGetValue(correlationKey, out previousCts))
            {
                _pendingUsbDisconnectDebounceByKey[correlationKey] = cts;
            }
            else
            {
                _pendingUsbDisconnectDebounceByKey.Add(correlationKey, cts);
            }
        }

        if (previousCts is not null)
        {
            try
            {
                previousCts.Cancel();
            }
            catch
            {
            }
            finally
            {
                previousCts.Dispose();
            }
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(UsbDisconnectDebounceMilliseconds, cts.Token);
                if (!cts.IsCancellationRequested)
                {
                    await HandleUsbClientDisconnectEventAsync(busId, hardwareId, sourceVmId, guestComputerName);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "USB disconnect debounce worker failed. BusId={BusId}; HardwareId={HardwareId}", busId, hardwareId);
            }
            finally
            {
                lock (_usbDisconnectDebounceSync)
                {
                    if (_pendingUsbDisconnectDebounceByKey.TryGetValue(correlationKey, out var current)
                        && ReferenceEquals(current, cts))
                    {
                        _pendingUsbDisconnectDebounceByKey.Remove(correlationKey);
                    }
                }

                cts.Dispose();
            }
        });
    }

    private void CancelPendingUsbClientDisconnectEvent(string? busId, string? hardwareId, string? sourceVmId, string? guestComputerName)
    {
        var correlationKey = BuildUsbDisconnectCorrelationKey(busId, hardwareId, sourceVmId, guestComputerName);
        if (string.IsNullOrWhiteSpace(correlationKey))
        {
            return;
        }

        CancellationTokenSource? cts = null;
        lock (_usbDisconnectDebounceSync)
        {
            if (_pendingUsbDisconnectDebounceByKey.TryGetValue(correlationKey, out cts))
            {
                _pendingUsbDisconnectDebounceByKey.Remove(correlationKey);
            }
        }

        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
            Log.Debug("Cancelled pending auto-detach after quick USB reconnect. BusId={BusId}; HardwareId={HardwareId}", busId, hardwareId);
        }
        catch
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    private static string BuildUsbDisconnectCorrelationKey(string? busId, string? hardwareId, string? sourceVmId, string? guestComputerName)
    {
        var scope = BuildUsbDiagnosticsScope(sourceVmId, guestComputerName);

        if (!string.IsNullOrWhiteSpace(busId))
        {
            return "bus:" + busId.Trim() + "@" + scope;
        }

        if (!string.IsNullOrWhiteSpace(hardwareId))
        {
            return "hw:" + NormalizeUsbHardwareIdForCorrelation(hardwareId) + "@" + scope;
        }

        return string.Empty;
    }

    private static string BuildUsbDiagnosticsScope(string? sourceVmId, string? guestComputerName)
    {
        var normalizedSourceVmId = (sourceVmId ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(normalizedSourceVmId))
        {
            return "vmid:" + normalizedSourceVmId.ToLowerInvariant();
        }

        var normalizedGuestComputerName = (guestComputerName ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(normalizedGuestComputerName))
        {
            return "guest:" + normalizedGuestComputerName.ToLowerInvariant();
        }

        return "global";
    }

    private bool ShouldTriggerHostUsbRefreshForDiagnosticsEvent(HyperVSocketDiagnosticsAck ack)
    {
        var eventType = (ack.EventType ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(eventType))
        {
            return false;
        }

        var correlationKey = BuildUsbDisconnectCorrelationKey(ack.BusId, ack.HardwareId, ack.SourceVmId, ack.GuestComputerName);
        if (string.IsNullOrWhiteSpace(correlationKey))
        {
            return true;
        }

        var refreshEventGroup = BuildUsbDiagnosticsRefreshEventGroup(eventType);
        var dedupeKey = refreshEventGroup + ":" + correlationKey;
        var now = DateTimeOffset.UtcNow;

        lock (_usbDisconnectDebounceSync)
        {
            if (_lastUsbDiagnosticsRefreshTriggerByKey.TryGetValue(dedupeKey, out var lastTriggeredUtc)
                && (now - lastTriggeredUtc) < UsbDiagnosticsRefreshDebounceInterval)
            {
                return false;
            }

            _lastUsbDiagnosticsRefreshTriggerByKey[dedupeKey] = now;

            if (_lastUsbDiagnosticsRefreshTriggerByKey.Count > 128)
            {
                var obsoleteKeys = _lastUsbDiagnosticsRefreshTriggerByKey
                    .Where(entry => (now - entry.Value) > TimeSpan.FromMinutes(2))
                    .Select(entry => entry.Key)
                    .ToList();

                foreach (var key in obsoleteKeys)
                {
                    _lastUsbDiagnosticsRefreshTriggerByKey.Remove(key);
                }
            }
        }

        return true;
    }

    private static string BuildUsbDiagnosticsRefreshSchedulingKey(string eventType, string? busId, string? hardwareId, string? sourceVmId, string? guestComputerName)
    {
        var refreshEventGroup = BuildUsbDiagnosticsRefreshEventGroup(eventType);
        var correlationKey = BuildUsbDisconnectCorrelationKey(busId, hardwareId, sourceVmId, guestComputerName);
        return string.IsNullOrWhiteSpace(correlationKey)
            ? refreshEventGroup + ":" + BuildUsbDiagnosticsScope(sourceVmId, guestComputerName)
            : refreshEventGroup + ":" + correlationKey;
    }

    private static string BuildUsbDiagnosticsRefreshEventGroup(string eventType)
    {
        if (string.Equals(eventType, "usb-connected", StringComparison.OrdinalIgnoreCase)
            || string.Equals(eventType, "usb-disconnected", StringComparison.OrdinalIgnoreCase))
        {
            return "usb-connection-change";
        }

        return eventType.Trim().ToLowerInvariant();
    }

    private static string NormalizeUsbHardwareIdForCorrelation(string hardwareId)
    {
        var normalized = hardwareId.Trim();
        if (normalized.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized.Substring(4);
        }

        normalized = normalized.Replace('\\', ':');
        return normalized.ToUpperInvariant();
    }

    private async Task HandleUsbClientDisconnectEventAsync(string? busId, string? hardwareId, string? sourceVmId, string? guestComputerName)
    {
        if (_mainViewModel is null
            || _isExitRequested
            || _isThemeWindowReopenInProgress
            || (string.IsNullOrWhiteSpace(busId) && string.IsNullOrWhiteSpace(hardwareId)))
        {
            return;
        }

        if (_mainWindow?.DispatcherQueue is { } queue && !queue.HasThreadAccess)
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!queue.TryEnqueue(async () =>
                {
                    try
                    {
                        await HandleUsbClientDisconnectEventAsync(busId, hardwareId, sourceVmId, guestComputerName);
                        completion.TrySetResult(true);
                    }
                    catch (Exception ex)
                    {
                        completion.TrySetException(ex);
                    }
                }))
            {
                return;
            }

            await completion.Task;
            return;
        }

        try
        {
            await _mainViewModel.HandleUsbClientDisconnectedAsync(
                busId ?? string.Empty,
                hardwareId,
                sourceVmId,
                guestComputerName);
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "Automatic host detach on usb-disconnected event failed. BusId={BusId}; HardwareId={HardwareId}", busId, hardwareId);
        }
    }

    private async Task RunUsbAutoRefreshLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var hostUsbSharingEnabled = _mainViewModel?.HostUsbSharingEnabled == true;

                if (_mainViewModel is not null
                    && !_isExitRequested
                    && !_isThemeWindowReopenInProgress
                    && hostUsbSharingEnabled)
                {
                    await RefreshHostUsbDevicesSafeAsync();
                }
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "USB auto refresh loop iteration failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(GetHostUsbAutoRefreshIntervalSeconds()), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private int GetHostUsbAutoRefreshIntervalSeconds()
    {
        if (_mainViewModel?.HostUsbSharingEnabled != true)
        {
            return HostUsbAutoRefreshSlowSeconds;
        }

        var hasActiveGuestSubscribers = (_usbChangeNotificationHostListener?.SubscriberCount ?? 0) > 0;
        return hasActiveGuestSubscribers
            ? HostUsbAutoRefreshFastSeconds
            : HostUsbAutoRefreshSlowSeconds;
    }

    private async Task RunUsbDiagnosticsLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                UpdateHostUsbDiagnostics();
            }
            catch
            {
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunHostHyperVMonitorLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var debugMode = _hostHyperVMonitorEnabled || (_mainViewModel?.UiDebugLoggingEnabled == true);
                if (!_isExitRequested && debugMode)
                {
                    var snapshot = BuildHostHyperVMonitorSnapshot();
                    Log.Debug("hyperv.host.monitor.heartbeat {@Snapshot}", snapshot);
                }
            }
            catch
            {
            }

            try
            {
                await Task.Delay(HostHyperVMonitorHeartbeatInterval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private object BuildHostHyperVMonitorSnapshot()
    {
        lock (_hostHyperVMetricsSync)
        {
            return new
            {
                transport = new
                {
                    hostComputerName = Environment.MachineName,
                    usbTunnelRunning = _usbHostTunnel?.IsRunning == true,
                    sharedFolderFileServiceSocketActive = _sharedFolderFileServiceSocketActive,
                    debugLoggingEnabled = _mainViewModel?.UiDebugLoggingEnabled ?? _hostHyperVMonitorEnabled
                },
                listeners = new
                {
                    diagnostics = _usbDiagnosticsHostListener?.IsRunning == true,
                    sharedFolderCatalog = _sharedFolderCatalogHostListener?.IsRunning == true,
                    hostIdentity = _hostIdentityHostListener?.IsRunning == true,
                    fileService = _fileHostListener?.IsRunning == true,
                    resourceMonitor = _resourceMonitorHostListener?.IsRunning == true,
                    usbChangeNotification = _usbChangeNotificationHostListener?.IsRunning == true,
                    usbChangeNotificationSubscribers = _usbChangeNotificationHostListener?.SubscriberCount ?? 0
                },
                tasks = new
                {
                    usbDiagnosticsLoopRunning = _usbDiagnosticsTask is { IsCompleted: false },
                    usbHostDiscoveryResponderRunning = _usbHostDiscoveryTask is { IsCompleted: false },
                    usbAutoRefreshLoopRunning = _usbAutoRefreshTask is { IsCompleted: false },
                    resourceMonitorLoopRunning = _resourceMonitorTask is { IsCompleted: false },
                    hostHyperVMonitorLoopRunning = _hostHyperVMonitorTask is { IsCompleted: false }
                },
                registration = new
                {
                    allRequiredServicesRegistered = GetMissingHyperVSocketServiceIds().Count == 0,
                    missingServiceIds = GetMissingHyperVSocketServiceIds()
                },
                metrics = new
                {
                    diagnosticsAckReceived = _metricDiagnosticsAckReceived,
                    lastDiagnosticsAckUtc = _lastDiagnosticsAckUtc,
                    lastDiagnosticsAckEventType = _lastDiagnosticsAckEventType,
                    fileServiceRequestsServed = _metricFileServiceRequestsServed,
                    lastFileServiceRequestUtc = _lastFileServiceRequestUtc,
                    resourceMonitorPacketsReceived = _metricResourceMonitorPacketsReceived,
                    lastResourceMonitorPacketUtc = _lastResourceMonitorPacketUtc,
                    resourceMonitorLoopFailures = _metricResourceMonitorLoopFailures,
                    usbPushBroadcastAttempts = _metricUsbPushBroadcastAttempts,
                    usbPushBroadcastFailures = _metricUsbPushBroadcastFailures,
                    lastSharedFolderFileServiceActivityUtc = _sharedFolderFileServiceLastActivityUtc,
                    orchestration = OrchestrationTelemetry.GetSnapshot()
                },
                lastFailures = new
                {
                    hostHyperVFailure = _lastHostHyperVFailure,
                    resourceMonitorLoopFailure = _lastResourceMonitorLoopFailure,
                    usbPushBroadcastFailure = _lastUsbPushBroadcastFailure
                }
            };
        }
    }

    private void TrackHostHyperVFailure(string stage, Exception ex)
    {
        lock (_hostHyperVMetricsSync)
        {
            _lastHostHyperVFailure = BuildExceptionSnapshot(stage, ex);
        }
    }

    private static object BuildExceptionSnapshot(string stage, Exception ex)
    {
        return new
        {
            stage,
            atUtc = DateTimeOffset.UtcNow,
            exceptionType = ex.GetType().FullName,
            ex.HResult,
            ex.Message,
            socketErrorCode = ex is SocketException socketEx ? socketEx.SocketErrorCode : (SocketError?)null,
            nativeErrorCode = ex is SocketException nativeSocketEx ? nativeSocketEx.NativeErrorCode : (int?)null,
            innerExceptionType = ex.InnerException?.GetType().FullName,
            innerMessage = ex.InnerException?.Message
        };
    }

    private void UpdateHostUsbDiagnostics()
    {
        if (_mainViewModel is null)
        {
            return;
        }

        TrySelfHealHostUsbTunnelIfNeeded();

        var hyperVActiveText = _usbHostTunnel?.IsRunning == true ? "Ja" : "Nein";
        var missingServiceIds = GetMissingHyperVSocketServiceIds();
        var registryText = missingServiceIds.Count == 0 ? "Ja" : "Nein";
        const string fallbackText = "Nein (Host ist Quelle)";

        var missingServicesLogKey = string.Join("|", missingServiceIds.OrderBy(static id => id, StringComparer.OrdinalIgnoreCase));
        if (!string.Equals(_lastMissingHyperVSocketServicesLogKey, missingServicesLogKey, StringComparison.Ordinal))
        {
            _lastMissingHyperVSocketServicesLogKey = missingServicesLogKey;
            if (missingServiceIds.Count > 0)
            {
                Log.Warning("Registry service check: missing Hyper-V socket service IDs: {ServiceIds}", string.Join(", ", missingServiceIds));
            }
            else
            {
                Log.Information("Registry service check: all Hyper-V socket service IDs are present.");
            }
        }

        void apply()
        {
            if (_mainViewModel is null)
            {
                return;
            }

            _mainViewModel.UsbDiagnosticsHyperVSocketText = hyperVActiveText;
            _mainViewModel.UsbDiagnosticsRegistryServiceText = registryText;
            _mainViewModel.UsbDiagnosticsFallbackText = fallbackText;
        }

        if (_mainWindow?.DispatcherQueue is { } queue && !queue.HasThreadAccess)
        {
            queue.TryEnqueue(apply);
            return;
        }

        apply();
    }

    private void TrySelfHealHostUsbTunnelIfNeeded()
    {
        if (_isExitRequested || _isThemeWindowReopenInProgress)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (now < _suppressHostUsbTunnelSelfHealUntilUtc)
        {
            return;
        }

        if (_mainViewModel?.UsbDevices.Any(device => device.IsAttached) == true)
        {
            return;
        }

        if (_usbHostTunnel?.IsRunning == true)
        {
            return;
        }

        if ((now - _lastHostUsbTunnelSelfHealAttemptUtc) < HostUsbTunnelSelfHealBackoff)
        {
            return;
        }

        _lastHostUsbTunnelSelfHealAttemptUtc = now;

        try
        {
            _usbDiagnosticsHostListener?.Dispose();
            _usbDiagnosticsHostListener = null;
            _usbHostTunnel?.Dispose();
            _usbHostTunnel = null;

            _usbHostTunnel = new HyperVSocketUsbHostTunnel();
            _usbHostTunnel.Start();
            _usbDiagnosticsHostListener = new HyperVSocketDiagnosticsHostListener(ack => ProcessDiagnosticsAck(ack, isThemeRestart: false));
            _usbDiagnosticsHostListener.Start();

            if (_hostUsbTunnelSelfHealFailureCount > 0)
            {
                Log.Information(
                    "Host USB Hyper-V tunnel self-heal succeeded after previous failures. PreviousFailures={FailureCount}",
                    _hostUsbTunnelSelfHealFailureCount);
            }
            else
            {
                Log.Information("Host USB Hyper-V tunnel self-heal executed successfully.");
            }

            _hostUsbTunnelSelfHealFailureCount = 0;
        }
        catch (Exception ex)
        {
            _hostUsbTunnelSelfHealFailureCount++;
            Log.Warning(
                ex,
                "Host USB Hyper-V tunnel self-heal failed. Attempt={Attempt}; BackoffSeconds={BackoffSeconds}",
                _hostUsbTunnelSelfHealFailureCount,
                (int)HostUsbTunnelSelfHealBackoff.TotalSeconds);
        }
    }

    private void RegisterGlobalExceptionHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
        {
            var exception = eventArgs.ExceptionObject as Exception ?? new Exception("Unknown unhandled exception");
            ShowFatalErrorAndExit(exception, "Ein kritischer Fehler ist aufgetreten.");
        };
    }

    private static string InitializeLogging(bool debugLoggingEnabled)
    {
        return HostLoggingService.Initialize(debugLoggingEnabled);
    }

    private static string InitializeLogging()
    {
        try
        {
            var configPath = ResolveConfigPath();
            TryMigrateLegacyConfig(configPath);
            var configResult = new ConfigService().LoadOrCreate(configPath);
            return InitializeLogging(configResult.Config.Ui.DebugLoggingEnabled);
        }
        catch
        {
            return InitializeLogging(debugLoggingEnabled: false);
        }
    }

    private bool TryInitializeSingleInstance()
    {
        try
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
            if (!createdNew)
            {
                try
                {
                    _singleInstanceMutex.Dispose();
                }
                catch
                {
                }

                _singleInstanceMutex = null;
                TryNotifyRunningInstanceToShow();
                return false;
            }

            _singleInstanceOwned = true;
            _singleInstanceServerCts = new CancellationTokenSource();
            _singleInstanceServerTask = Task.Run(() => RunSingleInstancePipeServerAsync(_singleInstanceServerCts.Token));
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Single-instance initialization failed. Continuing without strict single-instance lock.");
            return true;
        }
    }

    private void TryNotifyRunningInstanceToShow()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", SingleInstancePipeName, PipeDirection.Out, PipeOptions.Asynchronous);
            client.Connect(450);
            using var writer = new StreamWriter(client, Encoding.UTF8, leaveOpen: false);
            writer.WriteLine("SHOW");
            writer.Flush();
        }
        catch
        {
        }
    }

    private async Task RunSingleInstancePipeServerAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    SingleInstancePipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(cancellationToken);

                using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
                var command = await reader.ReadLineAsync();
                if (!string.Equals(command?.Trim(), "SHOW", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (_mainWindow is null)
                {
                    _pendingSingleInstanceShow = true;
                    continue;
                }

                _ = _mainWindow.DispatcherQueue.TryEnqueue(() => BringMainWindowToFront());
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Single-instance activation listener error.");
                try
                {
                    await Task.Delay(250, cancellationToken);
                }
                catch
                {
                }
            }
        }
    }

    private void BringMainWindowToFront()
    {
        _pendingSingleInstanceShow = false;

        if (_mainWindow is null)
        {
            return;
        }

        try
        {
            _mainWindow.ForceDismissStartupSplash();
            _mainWindow.AppWindow.Show();
        }
        catch
        {
        }

        try
        {
            _mainWindow.Activate();
        }
        catch
        {
        }

        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_mainWindow);
            if (hwnd != nint.Zero)
            {
                if (IsIconic(hwnd))
                {
                    _ = ShowWindow(hwnd, SwRestore);
                }
                else
                {
                    _ = ShowWindow(hwnd, SwShow);
                }

                _ = SetForegroundWindow(hwnd);
            }
        }
        catch
        {
        }
    }

    private void ShutdownSingleInstanceInfrastructure()
    {
        try
        {
            _singleInstanceServerCts?.Cancel();
        }
        catch
        {
        }

        _singleInstanceServerCts?.Dispose();
        _singleInstanceServerCts = null;
        _singleInstanceServerTask = null;

        if (_singleInstanceMutex is null)
        {
            return;
        }

        try
        {
            if (_singleInstanceOwned)
            {
                _singleInstanceMutex.ReleaseMutex();
            }
        }
        catch
        {
        }
        finally
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            _singleInstanceOwned = false;
        }
    }

    private void ShowFatalErrorAndExit(Exception exception, string userMessage)
    {
        if (_isFatalErrorShown)
        {
            return;
        }

        _isFatalErrorShown = true;

        try
        {
            Log.Fatal(exception, "Fatal startup/runtime error");
            Log.CloseAndFlush();
            WriteCrashDump(exception);
        }
        catch
        {
        }

        NativeMessageBox.Show(
            $"{userMessage}{Environment.NewLine}{Environment.NewLine}{exception.Message}{Environment.NewLine}{Environment.NewLine}Details:{Environment.NewLine}{exception}",
            "HyperTool - Fataler Fehler",
            NativeMessageBoxButtons.Ok,
            NativeMessageBoxIcon.Error);

        _isExitRequested = true;
        StopBackgroundOperationsForExit();
        UnregisterSessionEndingHook();
        ShutdownSingleInstanceInfrastructure();
        Microsoft.UI.Xaml.Application.Current.Exit();
    }

    private static void WriteCrashDump(Exception exception)
    {
        try
        {
            var crashDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HyperTool",
                "crash");

            Directory.CreateDirectory(crashDir);
            var crashFile = Path.Combine(crashDir, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(crashFile, exception.ToString());
        }
        catch
        {
        }
    }

    public async Task RestartApplicationAsync(string? reason = null, int restartDelaySeconds = 5)
    {
        if (_isRestartInProgress)
        {
            return;
        }

        _isRestartInProgress = true;

        try
        {
            var executablePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                executablePath = Process.GetCurrentProcess().MainModule?.FileName;
            }

            if (string.IsNullOrWhiteSpace(executablePath))
            {
                Log.Warning("Restart requested but executable path could not be determined. Reason: {Reason}", reason ?? "Unknown");
                return;
            }

            restartDelaySeconds = Math.Clamp(restartDelaySeconds, 1, 30);
            var escapedExecutablePath = executablePath.Replace("\"", "\"\"");
            var restartArguments = $"/C timeout /T {restartDelaySeconds} /NOBREAK >NUL & start \"\" \"{escapedExecutablePath}\"";

            Log.Information("Restarting HyperTool with delay. Reason: {Reason}; DelaySeconds={DelaySeconds}", reason ?? "Unknown", restartDelaySeconds);

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = restartArguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(executablePath) ?? AppContext.BaseDirectory
            });

            _isExitRequested = true;

            await Task.Delay(120);

            try
            {
                _mainWindow?.Close();
            }
            catch
            {
            }

            await Task.Delay(250);

            Microsoft.UI.Xaml.Application.Current.Exit();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to restart HyperTool.");
        }
        finally
        {
            _isRestartInProgress = false;
        }
    }

    private void RunRestartHnsHelperMode()
    {
        try
        {
            InitializeLogging();
        }
        catch
        {
        }

        var (success, message) = ExecuteHnsRestart();

        if (success)
        {
            NativeMessageBox.Show(
                "HNS-Dienst wurde erfolgreich neu gestartet.",
                "HyperTool Elevated Helper",
                NativeMessageBoxButtons.Ok,
                NativeMessageBoxIcon.Information);
            Microsoft.UI.Xaml.Application.Current.Exit();
            return;
        }

        NativeMessageBox.Show(
            message,
            "Fehler beim Neustart des HNS-Dienstes",
            NativeMessageBoxButtons.Ok,
            NativeMessageBoxIcon.Error);
        Microsoft.UI.Xaml.Application.Current.Exit();
    }

    private void RunRegisterSharedFolderSocketHelperMode()
    {
        try
        {
            InitializeLogging();
        }
        catch
        {
        }

        var (success, message) = ExecuteSharedFolderSocketRegistration();
        if (!success)
        {
            Log.Error("Shared-folder socket service registration failed: {Message}", message);
        }

        Environment.ExitCode = success ? 0 : 1;
        Microsoft.UI.Xaml.Application.Current.Exit();
    }

    private void RunUsbipdElevatedWorkerMode(string pipeName, string token)
    {
        try
        {
            InitializeLogging();
        }
        catch
        {
        }

        var exitCode = ExecuteUsbipdElevatedWorker(pipeName, token);
        Environment.ExitCode = exitCode;
        Microsoft.UI.Xaml.Application.Current.Exit();
    }

    private static int ExecuteUsbipdElevatedWorker(string pipeName, string token)
    {
        if (string.IsNullOrWhiteSpace(pipeName) || string.IsNullOrWhiteSpace(token))
        {
            return 2;
        }

        try
        {
            using var pipe = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);

            pipe.Connect(120000);

            using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
            using var writer = new StreamWriter(pipe, Encoding.UTF8, bufferSize: 4096, leaveOpen: true)
            {
                AutoFlush = true
            };

            writer.WriteLine("READY");

            while (true)
            {
                var requestLine = reader.ReadLine();
                if (requestLine is null)
                {
                    break;
                }

                UsbElevatedWorkerRequest? request;
                try
                {
                    request = JsonSerializer.Deserialize<UsbElevatedWorkerRequest>(requestLine);
                }
                catch
                {
                    var invalidJson = new UsbElevatedWorkerResponse
                    {
                        ExitCode = 1,
                        StandardOutput = string.Empty,
                        StandardError = "Ungültiges Request-Format.",
                        ContinueRunning = true
                    };
                    writer.WriteLine(JsonSerializer.Serialize(invalidJson));
                    continue;
                }

                if (request is null || !string.Equals(request.Token, token, StringComparison.Ordinal))
                {
                    var unauthorized = new UsbElevatedWorkerResponse
                    {
                        ExitCode = 5,
                        StandardOutput = string.Empty,
                        StandardError = "Unauthorized.",
                        ContinueRunning = false
                    };
                    writer.WriteLine(JsonSerializer.Serialize(unauthorized));
                    return 5;
                }

                if (string.Equals(request.Command, "shutdown", StringComparison.OrdinalIgnoreCase))
                {
                    var shutdown = new UsbElevatedWorkerResponse
                    {
                        ExitCode = 0,
                        StandardOutput = string.Empty,
                        StandardError = string.Empty,
                        ContinueRunning = false
                    };
                    writer.WriteLine(JsonSerializer.Serialize(shutdown));
                    return 0;
                }

                var commandResult = ExecuteUsbipdWorkerCommand(request.Command, request.Arguments);
                writer.WriteLine(JsonSerializer.Serialize(commandResult));

                if (!commandResult.ContinueRunning)
                {
                    return commandResult.ExitCode;
                }
            }

            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Log.Error(ex, "USB elevated worker failed.");
            }
            catch
            {
            }

            return 1;
        }
    }

    private static UsbElevatedWorkerResponse ExecuteUsbipdWorkerCommand(string? command, IReadOnlyList<string>? arguments)
    {
        if (!string.Equals(command, "usbipd", StringComparison.OrdinalIgnoreCase))
        {
            return new UsbElevatedWorkerResponse
            {
                ExitCode = 1,
                StandardOutput = string.Empty,
                StandardError = "Unbekannter Befehl.",
                ContinueRunning = true
            };
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = ResolveUsbipdExecutablePath(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        if (arguments is not null)
        {
            foreach (var argument in arguments)
            {
                if (string.IsNullOrWhiteSpace(argument))
                {
                    continue;
                }

                startInfo.ArgumentList.Add(argument);
            }
        }

        try
        {
            using var process = Process.Start(startInfo)
                                ?? throw new InvalidOperationException("usbipd konnte nicht gestartet werden.");

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            return new UsbElevatedWorkerResponse
            {
                ExitCode = process.ExitCode,
                StandardOutput = stdout,
                StandardError = stderr,
                ContinueRunning = true
            };
        }
        catch (Exception ex)
        {
            return new UsbElevatedWorkerResponse
            {
                ExitCode = 1,
                StandardOutput = string.Empty,
                StandardError = ex.Message,
                ContinueRunning = true
            };
        }
    }

    private static string ResolveUsbipdExecutablePath()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var candidate = Path.Combine(programFiles, "usbipd-win", "usbipd.exe");
        if (File.Exists(candidate))
        {
            return candidate;
        }

        return "usbipd";
    }

    private sealed class UsbElevatedWorkerRequest
    {
        public string Token { get; init; } = string.Empty;

        public string Command { get; init; } = string.Empty;

        public IReadOnlyList<string> Arguments { get; init; } = [];
    }

    private sealed class UsbElevatedWorkerResponse
    {
        public int ExitCode { get; init; }

        public string StandardOutput { get; init; } = string.Empty;

        public string StandardError { get; init; } = string.Empty;

        public bool ContinueRunning { get; init; } = true;
    }

    private static bool TryGetLaunchArgumentValue(string? rawArguments, string key, out string value)
    {
        value = string.Empty;
        if (string.IsNullOrWhiteSpace(rawArguments) || string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var args = rawArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < args.Length; index++)
        {
            if (!string.Equals(args[index], key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (index + 1 >= args.Length)
            {
                return false;
            }

            value = args[index + 1];
            return !string.IsNullOrWhiteSpace(value);
        }

        return false;
    }

    private static (bool Success, string Message) ExecuteSharedFolderSocketRegistration()
    {
        try
        {
            const string rootPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Virtualization\GuestCommunicationServices";

            using var rootKey = Registry.LocalMachine.CreateSubKey(rootPath, writable: true);
            if (rootKey is null)
            {
                return (false, "Registry-Pfad für GuestCommunicationServices konnte nicht geöffnet werden.");
            }

            foreach (var (serviceId, elementName) in RequiredHyperVSocketServices)
            {
                using var serviceKey = rootKey.CreateSubKey(serviceId, writable: true);
                if (serviceKey is null)
                {
                    return (false, $"Registry-Eintrag für Hyper-V Socket Service {serviceId} konnte nicht erstellt werden.");
                }

                serviceKey.SetValue("ElementName", elementName, RegistryValueKind.String);
            }

            return (true, "OK");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private void EnsureHyperVSocketServiceRegistrationsAtStartup()
    {
        var missingServiceIds = GetMissingHyperVSocketServiceIds();
        if (missingServiceIds.Count == 0)
        {
            Log.Information("All required Hyper-V socket registry entries are present.");
            return;
        }

        Log.Warning("Missing Hyper-V socket registry entries detected at startup: {ServiceIds}", string.Join(", ", missingServiceIds));

        // Never force UAC/elevation during startup. Some environments block child elevation
        // (CreateProcess code 5), which can prevent reliable app launch.
        if (!TryRegisterSharedFolderSocketServiceElevated(allowPrompt: false))
        {
            Log.Warning("Could not auto-register missing Hyper-V socket registry entries at startup (prompt suppressed).");
            return;
        }

        var remainingMissing = GetMissingHyperVSocketServiceIds();
        if (remainingMissing.Count == 0)
        {
            Log.Information("Missing Hyper-V socket registry entries were successfully created by elevated helper.");
            return;
        }

        Log.Warning("Hyper-V socket registry entries are still missing after elevated helper: {ServiceIds}", string.Join(", ", remainingMissing));
    }

    private bool TryRegisterSharedFolderSocketServiceWithoutPrompt()
    {
        if (!IsRunningAsAdministrator())
        {
            return false;
        }

        var (success, message) = ExecuteSharedFolderSocketRegistration();
        if (!success)
        {
            Log.Warning("Silent Hyper-V socket registration failed: {Message}", message);
            return false;
        }

        Log.Information("Silent Hyper-V socket registration completed (process already elevated).");
        return true;
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static List<string> GetMissingHyperVSocketServiceIds()
    {
        var missing = new List<string>();
        foreach (var (serviceId, _) in RequiredHyperVSocketServices)
        {
            if (!Guid.TryParse(serviceId, out var parsedServiceId)
                || !HyperVSocketUsbHostTunnel.IsServiceRegistered(parsedServiceId))
            {
                missing.Add(serviceId);
            }
        }

        return missing;
    }

    public static bool AreAllRequiredHyperVSocketServicesRegistered()
    {
        return GetMissingRequiredHyperVSocketServiceIds().Count == 0;
    }

    public static IReadOnlyList<string> GetMissingRequiredHyperVSocketServiceIds()
    {
        return GetMissingHyperVSocketServiceIds();
    }

    private void StartSharedFolderCatalogListenerWithRecovery(bool isThemeRestart = false)
    {
        if (_mainViewModel is null)
        {
            return;
        }

        try
        {
            _sharedFolderCatalogHostListener = new HyperVSocketSharedFolderCatalogHostListener(
                () => _mainViewModel.GetHostSharedFoldersSnapshot());
            _sharedFolderCatalogHostListener.Start();
            Log.Information(isThemeRestart
                ? "Hyper-V socket shared-folder catalog listener restarted after theme change."
                : "Hyper-V socket shared-folder catalog listener started.");
            return;
        }
        catch (Exception ex)
        {
            _sharedFolderCatalogHostListener?.Dispose();
            _sharedFolderCatalogHostListener = null;
            TrackHostHyperVFailure("listener.start.shared-folder-catalog", ex);
            Log.Warning(ex, isThemeRestart
                ? "Hyper-V socket shared-folder catalog listener could not be restarted after theme change."
                : "Hyper-V socket shared-folder catalog listener could not be started.");

            if (!IsMissingSharedFolderSocketRegistration(ex))
            {
                return;
            }
        }

        if (!TryRegisterSharedFolderSocketServiceElevated(allowPrompt: false))
        {
            Log.Information("Hyper-V socket shared-folder catalog listener remains disabled until registry entries exist (startup prompt disabled).");
            return;
        }

        try
        {
            _sharedFolderCatalogHostListener = new HyperVSocketSharedFolderCatalogHostListener(
                () => _mainViewModel.GetHostSharedFoldersSnapshot());
            _sharedFolderCatalogHostListener.Start();
            Log.Information("Hyper-V socket shared-folder catalog listener started after elevated registration helper.");
        }
        catch (Exception ex)
        {
            _sharedFolderCatalogHostListener?.Dispose();
            _sharedFolderCatalogHostListener = null;
            TrackHostHyperVFailure("listener.start.shared-folder-catalog.after-registration", ex);
            Log.Warning(ex, "Hyper-V socket shared-folder catalog listener still unavailable after elevated registration helper.");
        }
    }

    private void StartHostIdentityListenerWithRecovery(bool isThemeRestart = false)
    {
        try
        {
            _hostIdentityHostListener = new HyperVSocketHostIdentityHostListener(
                featureAvailabilityProvider: () => new HyperTool.Models.HostFeatureAvailability
                {
                    UsbSharingEnabled = _mainViewModel?.HostUsbSharingEnabled ?? true,
                    SharedFoldersEnabled = _mainViewModel?.HostSharedFoldersEnabled ?? true,
                    UsbDeviceAttachments = _mainViewModel?.GetUsbDeviceAttachmentSnapshot().ToList() ?? []
                },
                usbMetadataProvider: () => _mainViewModel?.GetUsbDeviceMetadataSnapshot() ?? [],
                usbDescriptionProvider: () => _mainViewModel?.GetUsbDeviceDescriptionSnapshot() ?? [],
                usbShareStateProvider: () => _mainViewModel?.GetUsbDeviceShareStateSnapshot() ?? [],
                usbShareCommandHandler: async (request, cancellationToken) =>
                {
                    if (_mainViewModel is null)
                    {
                        return new HostUsbShareCommandResult
                        {
                            Success = false,
                            AlreadyShared = false,
                            BusId = (request.BusId ?? string.Empty).Trim(),
                            ErrorCode = "host_not_ready",
                            Message = "Host ist noch nicht bereit."
                        };
                    }

                    return await _mainViewModel.EnsureUsbSharedByBusIdAsync(request, cancellationToken);
                },
                guestVmNetworkOverviewHandler: async (request, cancellationToken) =>
                {
                    if (_mainViewModel is null)
                    {
                        return new GuestVmNetworkOverviewResult
                        {
                            Success = false,
                            ErrorCode = "host_not_ready",
                            Message = "Host ist noch nicht bereit."
                        };
                    }

                    return await _mainViewModel.GetGuestVmNetworkOverviewAsync(request, cancellationToken);
                },
                guestVmNetworkSwitchHandler: async (request, cancellationToken) =>
                {
                    if (_mainViewModel is null)
                    {
                        return new GuestVmNetworkSwitchCommandResult
                        {
                            Success = false,
                            AdapterName = (request.AdapterName ?? string.Empty).Trim(),
                            SwitchName = (request.SwitchName ?? string.Empty).Trim(),
                            ErrorCode = "host_not_ready",
                            Message = "Host ist noch nicht bereit."
                        };
                    }

                    var switchResult = await _mainViewModel.SwitchGuestVmNetworkAdapterAsync(request, cancellationToken);
                    ScheduleVmUiRefreshAfterGuestVmSwitch(switchResult);
                    return switchResult;
                });
            _hostIdentityHostListener.Start();
            Log.Information(isThemeRestart
                ? "Hyper-V socket host-identity listener restarted after theme change."
                : "Hyper-V socket host-identity listener started.");
            return;
        }
        catch (Exception ex)
        {
            _hostIdentityHostListener?.Dispose();
            _hostIdentityHostListener = null;
            TrackHostHyperVFailure("listener.start.host-identity", ex);
            Log.Warning(ex, isThemeRestart
                ? "Hyper-V socket host-identity listener could not be restarted after theme change."
                : "Hyper-V socket host-identity listener could not be started.");

            if (!IsMissingSharedFolderSocketRegistration(ex))
            {
                return;
            }
        }

        if (!TryRegisterSharedFolderSocketServiceElevated(allowPrompt: false))
        {
            Log.Information("Hyper-V socket host-identity listener remains disabled until registry entries exist (startup prompt disabled).");
            return;
        }

        try
        {
            _hostIdentityHostListener = new HyperVSocketHostIdentityHostListener(
                featureAvailabilityProvider: () => new HyperTool.Models.HostFeatureAvailability
                {
                    UsbSharingEnabled = _mainViewModel?.HostUsbSharingEnabled ?? true,
                    SharedFoldersEnabled = _mainViewModel?.HostSharedFoldersEnabled ?? true,
                    UsbDeviceAttachments = _mainViewModel?.GetUsbDeviceAttachmentSnapshot().ToList() ?? []
                },
                usbMetadataProvider: () => _mainViewModel?.GetUsbDeviceMetadataSnapshot() ?? [],
                usbDescriptionProvider: () => _mainViewModel?.GetUsbDeviceDescriptionSnapshot() ?? [],
                usbShareStateProvider: () => _mainViewModel?.GetUsbDeviceShareStateSnapshot() ?? [],
                usbShareCommandHandler: async (request, cancellationToken) =>
                {
                    if (_mainViewModel is null)
                    {
                        return new HostUsbShareCommandResult
                        {
                            Success = false,
                            AlreadyShared = false,
                            BusId = (request.BusId ?? string.Empty).Trim(),
                            ErrorCode = "host_not_ready",
                            Message = "Host ist noch nicht bereit."
                        };
                    }

                    return await _mainViewModel.EnsureUsbSharedByBusIdAsync(request, cancellationToken);
                },
                guestVmNetworkOverviewHandler: async (request, cancellationToken) =>
                {
                    if (_mainViewModel is null)
                    {
                        return new GuestVmNetworkOverviewResult
                        {
                            Success = false,
                            ErrorCode = "host_not_ready",
                            Message = "Host ist noch nicht bereit."
                        };
                    }

                    return await _mainViewModel.GetGuestVmNetworkOverviewAsync(request, cancellationToken);
                },
                guestVmNetworkSwitchHandler: async (request, cancellationToken) =>
                {
                    if (_mainViewModel is null)
                    {
                        return new GuestVmNetworkSwitchCommandResult
                        {
                            Success = false,
                            AdapterName = (request.AdapterName ?? string.Empty).Trim(),
                            SwitchName = (request.SwitchName ?? string.Empty).Trim(),
                            ErrorCode = "host_not_ready",
                            Message = "Host ist noch nicht bereit."
                        };
                    }

                    var switchResult = await _mainViewModel.SwitchGuestVmNetworkAdapterAsync(request, cancellationToken);
                    ScheduleVmUiRefreshAfterGuestVmSwitch(switchResult);
                    return switchResult;
                });
            _hostIdentityHostListener.Start();
            Log.Information("Hyper-V socket host-identity listener started after elevated registration helper.");
        }
        catch (Exception ex)
        {
            _hostIdentityHostListener?.Dispose();
            _hostIdentityHostListener = null;
            TrackHostHyperVFailure("listener.start.host-identity.after-registration", ex);
            Log.Warning(ex, "Hyper-V socket host-identity listener still unavailable after elevated registration helper.");
        }
    }

    private void StartFileHostListenerWithRecovery(bool isThemeRestart = false)
    {
        if (_mainViewModel is null)
        {
            return;
        }

        try
        {
            _fileHostListener = new HyperVSocketFileHostListener(
                () => _mainViewModel.GetHostSharedFoldersSnapshot(),
                onRequestServed: OnSharedFolderFileServiceRequestServed);
            _fileHostListener.Start();
            _sharedFolderFileServiceSocketActive = true;
            UpdateSharedFolderFileServiceStatusPanel();
            Log.Information(isThemeRestart
                ? "Hyper-V socket file listener restarted after theme change."
                : "Hyper-V socket file listener started.");
            return;
        }
        catch (Exception ex)
        {
            _fileHostListener?.Dispose();
            _fileHostListener = null;
            _sharedFolderFileServiceSocketActive = false;
            UpdateSharedFolderFileServiceStatusPanel();
            TrackHostHyperVFailure("listener.start.file-service", ex);
            Log.Warning(ex, isThemeRestart
                ? "Hyper-V socket file listener could not be restarted after theme change."
                : "Hyper-V socket file listener could not be started.");

            if (!IsMissingSharedFolderSocketRegistration(ex))
            {
                return;
            }
        }

        if (!TryRegisterSharedFolderSocketServiceElevated(allowPrompt: false))
        {
            _sharedFolderFileServiceSocketActive = false;
            UpdateSharedFolderFileServiceStatusPanel();
            Log.Information("Hyper-V socket file listener remains disabled until registry entries exist (startup prompt disabled).");
            return;
        }

        try
        {
            _fileHostListener = new HyperVSocketFileHostListener(
                () => _mainViewModel.GetHostSharedFoldersSnapshot(),
                onRequestServed: OnSharedFolderFileServiceRequestServed);
            _fileHostListener.Start();
            _sharedFolderFileServiceSocketActive = true;
            UpdateSharedFolderFileServiceStatusPanel();
            Log.Information("Hyper-V socket file listener started after elevated registration helper.");
        }
        catch (Exception ex)
        {
            _fileHostListener?.Dispose();
            _fileHostListener = null;
            _sharedFolderFileServiceSocketActive = false;
            UpdateSharedFolderFileServiceStatusPanel();
            TrackHostHyperVFailure("listener.start.file-service.after-registration", ex);
            Log.Warning(ex, "Hyper-V socket file listener still unavailable after elevated registration helper.");
        }
    }

    private void StartResourceMonitorListenerWithRecovery(bool isThemeRestart = false)
    {
        if (_mainViewModel is null)
        {
            return;
        }

        try
        {
            _resourceMonitorHostListener = new HyperVSocketResourceMonitorHostListener(packet =>
            {
                lock (_hostHyperVMetricsSync)
                {
                    _metricResourceMonitorPacketsReceived++;
                    _lastResourceMonitorPacketUtc = DateTimeOffset.UtcNow;
                }

                _ = DispatchGuestResourceMonitoringAsync(packet);
            });
            _resourceMonitorHostListener.Start();
            Log.Information(isThemeRestart
                ? "Hyper-V socket resource monitor listener restarted after theme change."
                : "Hyper-V socket resource monitor listener started.");
        }
        catch (Exception ex)
        {
            _resourceMonitorHostListener?.Dispose();
            _resourceMonitorHostListener = null;
            TrackHostHyperVFailure("listener.start.resource-monitor", ex);
            Log.Warning(ex, isThemeRestart
                ? "Hyper-V socket resource monitor listener could not be restarted after theme change."
                : "Hyper-V socket resource monitor listener could not be started.");
        }
    }

    private void StartUsbChangeNotificationListenerWithRecovery(bool isThemeRestart = false)
    {
        try
        {
            _usbChangeNotificationHostListener = new HyperVSocketUsbChangeNotificationHostListener(
                usbDeviceSnapshotProvider: () => _mainViewModel?.GetUsbDevicesForGuestSnapshot() ?? []);
            _usbChangeNotificationHostListener.Start();
            Log.Information(isThemeRestart
                ? "Hyper-V socket USB change-notification listener restarted after theme change."
                : "Hyper-V socket USB change-notification listener started.");
        }
        catch (Exception ex)
        {
            _usbChangeNotificationHostListener?.Dispose();
            _usbChangeNotificationHostListener = null;
            TrackHostHyperVFailure("listener.start.usb-change-notification", ex);
            Log.Warning(ex, isThemeRestart
                ? "Hyper-V socket USB change-notification listener could not be restarted after theme change."
                : "Hyper-V socket USB change-notification listener could not be started.");
        }
    }

    private void StartResourceMonitorLoop()
    {
        if (_mainViewModel is null)
        {
            return;
        }

        StopResourceMonitorLoop();

        _mainViewModel.ConfigureResourceMonitoring(
            _mainViewModel.MonitoringEnabled,
            _mainViewModel.MonitoringIntervalMs,
            _mainViewModel.MonitoringHistoryMinutes,
            _mainViewModel.MonitoringHistorySize);

        _resourceMonitorCts = new CancellationTokenSource();
        _resourceMonitorTask = Task.Run(() => RunResourceMonitorLoopAsync(_resourceMonitorCts.Token));
    }

    private void StopResourceMonitorLoop()
    {
        try
        {
            _resourceMonitorCts?.Cancel();
        }
        catch
        {
        }

        _resourceMonitorCts?.Dispose();
        _resourceMonitorCts = null;
        _resourceMonitorTask = null;
    }

    private async Task RunResourceMonitorLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (_mainViewModel is null || !_mainViewModel.MonitoringEnabled)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), token);
                    continue;
                }

                double cpu;
                double ramUsed;
                double ramTotal;

                try
                {
                    (cpu, ramUsed, ramTotal) = _hostResourceSampler.Sample();
                }
                catch (Exception ex)
                {
                    LogResourceMonitorLoopFailure(ex);
                    await Task.Delay(TimeSpan.FromSeconds(2), token);
                    continue;
                }

                await DispatchHostVmResourceMonitoringRefreshAsync(token);

                try
                {
                    await ApplyResourceMonitorSampleAsync(cpu, ramUsed, ramTotal, token);
                }
                catch (Exception ex)
                {
                    LogResourceMonitorLoopFailure(ex);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(Math.Clamp(_mainViewModel.MonitoringIntervalMs, 500, 5000)), token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogResourceMonitorLoopFailure(ex);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    private async Task DispatchHostVmResourceMonitoringRefreshAsync(CancellationToken token)
    {
        if (_mainViewModel is null)
        {
            return;
        }

        var uiQueue = _mainWindow?.DispatcherQueue;
        if (uiQueue is null || uiQueue.HasThreadAccess)
        {
            await _mainViewModel.RefreshHostVmResourceMonitoringAsync(token);
            return;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!uiQueue.TryEnqueue(async () =>
        {
            try
            {
                await _mainViewModel.RefreshHostVmResourceMonitoringAsync(token);
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }))
        {
            await _mainViewModel.RefreshHostVmResourceMonitoringAsync(token);
            return;
        }

        await tcs.Task.WaitAsync(token);
    }

    private void ScheduleVmUiRefreshAfterGuestVmSwitch(GuestVmNetworkSwitchCommandResult switchResult)
    {
        if (!switchResult.Success || _mainViewModel is null)
        {
            return;
        }

        var selectedVm = _mainViewModel.SelectedVm;
        if (selectedVm is null)
        {
            return;
        }

        var resultVmId = (switchResult.VmId ?? string.Empty).Trim();
        var resultVmName = (switchResult.VmName ?? string.Empty).Trim();
        var selectedVmId = (selectedVm.VmId ?? string.Empty).Trim();
        var selectedVmName = (selectedVm.Name ?? string.Empty).Trim();

        var isSameVm = (!string.IsNullOrWhiteSpace(resultVmId)
                && string.Equals(resultVmId, selectedVmId, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(resultVmName)
                && string.Equals(resultVmName, selectedVmName, StringComparison.OrdinalIgnoreCase));

        if (!isSameVm)
        {
            return;
        }

        async Task refreshAsync()
        {
            try
            {
                await _mainViewModel.RefreshVmStatusCommand.ExecuteAsync(null);
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "VM network cards refresh after guest switch failed.");
            }
        }

        var uiQueue = _mainWindow?.DispatcherQueue;
        if (uiQueue is null || uiQueue.HasThreadAccess)
        {
            _ = refreshAsync();
            return;
        }

        _ = uiQueue.TryEnqueue(() =>
        {
            _ = refreshAsync();
        });
    }

    private async Task DispatchGuestResourceMonitoringAsync(ResourceMonitorPacket packet)
    {
        if (_mainViewModel is null)
        {
            return;
        }

        var uiQueue = _mainWindow?.DispatcherQueue;
        if (uiQueue is null || uiQueue.HasThreadAccess)
        {
            _mainViewModel.UpdateGuestResourceMonitoring(packet);
            return;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!uiQueue.TryEnqueue(() =>
        {
            try
            {
                _mainViewModel.UpdateGuestResourceMonitoring(packet);
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }))
        {
            _mainViewModel.UpdateGuestResourceMonitoring(packet);
            return;
        }

        await tcs.Task;
    }

    private void LogResourceMonitorLoopFailure(Exception ex)
    {
        lock (_hostHyperVMetricsSync)
        {
            _metricResourceMonitorLoopFailures++;
            _lastResourceMonitorLoopFailure = BuildExceptionSnapshot("resource-monitor.loop", ex);
        }

        var now = DateTimeOffset.UtcNow;
        if ((now - _resourceMonitorLoopLastFailureLogUtc) >= ResourceMonitorFailureLogInterval)
        {
            var suppressed = _resourceMonitorLoopSuppressedFailures;
            _resourceMonitorLoopSuppressedFailures = 0;
            _resourceMonitorLoopLastFailureLogUtc = now;

            if (suppressed > 0)
            {
                Log.Warning(ex, "Resource monitor loop cycle failed; retry scheduled. SuppressedFailures={SuppressedFailures}", suppressed);
            }
            else
            {
                Log.Warning(ex, "Resource monitor loop cycle failed; retry scheduled.");
            }

            return;
        }

        _resourceMonitorLoopSuppressedFailures++;
    }

    private async Task ApplyResourceMonitorSampleAsync(double cpu, double ramUsed, double ramTotal, CancellationToken token)
    {
        if (_mainViewModel is null)
        {
            return;
        }

        var uiQueue = _mainWindow?.DispatcherQueue;
        if (uiQueue is null || uiQueue.HasThreadAccess)
        {
            _mainViewModel.UpdateHostResourceMonitoring(cpu, ramUsed, ramTotal);
            _mainViewModel.ReconcileVmMonitoringRuntimeStates();
            return;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!uiQueue.TryEnqueue(() =>
        {
            try
            {
                _mainViewModel.UpdateHostResourceMonitoring(cpu, ramUsed, ramTotal);
                _mainViewModel.ReconcileVmMonitoringRuntimeStates();
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }))
        {
            _mainViewModel.UpdateHostResourceMonitoring(cpu, ramUsed, ramTotal);
            _mainViewModel.ReconcileVmMonitoringRuntimeStates();
            return;
        }

        await tcs.Task.WaitAsync(token);
    }

    private void OnSharedFolderFileServiceRequestServed(DateTimeOffset servedAtUtc)
    {
        lock (_hostHyperVMetricsSync)
        {
            _metricFileServiceRequestsServed++;
            _lastFileServiceRequestUtc = servedAtUtc;
        }

        _sharedFolderFileServiceLastActivityUtc = servedAtUtc;
        _sharedFolderFileServiceSocketActive = _fileHostListener?.IsRunning == true;
        UpdateSharedFolderFileServiceStatusPanel();
    }

    private void UpdateSharedFolderFileServiceStatusPanel()
    {
        var socketActive = _sharedFolderFileServiceSocketActive;
        var lastActivityUtc = _sharedFolderFileServiceLastActivityUtc;

        void apply()
        {
            _mainWindow?.UpdateSharedFolderFileServiceStatus(socketActive, lastActivityUtc);
        }

        if (_mainWindow?.DispatcherQueue is { } queue && !queue.HasThreadAccess)
        {
            _ = queue.TryEnqueue(apply);
            return;
        }

        apply();
    }

    private static bool IsMissingSharedFolderSocketRegistration(Exception ex)
    {
        return ex is InvalidOperationException invalidOperation
               && invalidOperation.Message.Contains("nicht registriert", StringComparison.OrdinalIgnoreCase);
    }

    private bool TryRegisterSharedFolderSocketServiceElevated(bool allowPrompt = true)
    {
        if (TryRegisterSharedFolderSocketServiceWithoutPrompt())
        {
            return true;
        }

        if (!allowPrompt)
        {
            Log.Information("Skipping elevated Hyper-V socket registration prompt (prompt disabled for current flow).");
            return false;
        }

        if (_hyperVSocketRegistrationPromptIssued)
        {
            Log.Information("Skipping additional elevated Hyper-V socket registration prompt (already attempted in this app session).");
            return false;
        }

        _hyperVSocketRegistrationPromptIssued = true;

        try
        {
            var currentExePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentExePath) || !File.Exists(currentExePath))
            {
                Log.Warning("Elevated shared-folder registration helper could not resolve current executable path.");
                return false;
            }

            var workingDirectory = Path.GetDirectoryName(currentExePath);

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = currentExePath,
                Arguments = "--register-sharedfolder-socket",
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
                    ? Environment.CurrentDirectory
                    : workingDirectory
            });

            if (process is null)
            {
                Log.Warning("Elevated shared-folder registration helper could not be started.");
                return false;
            }

            process.WaitForExit();
            if (process.ExitCode == 0)
            {
                return true;
            }

            Log.Warning("Elevated shared-folder registration helper exited with code {ExitCode}.", process.ExitCode);
            return false;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log.Warning("UAC prompt for shared-folder socket registration was cancelled.");
            return false;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
        {
            Log.Warning(ex, "Elevated shared-folder registration helper could not be started (CreateProcess access denied).");
            return false;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to start elevated shared-folder registration helper.");
            return false;
        }
    }

    private static string BuildElevatedHyperVSocketRegistrationScript()
    {
        static string escape(string value) => value.Replace("'", "''", StringComparison.Ordinal);

        var rootPath = @"HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Virtualization\GuestCommunicationServices";
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$rootPath = '{escape(rootPath)}'");
        sb.AppendLine("New-Item -Path $rootPath -Force | Out-Null");

        foreach (var (serviceId, elementName) in RequiredHyperVSocketServices)
        {
            sb.AppendLine($"$servicePath = Join-Path $rootPath '{escape(serviceId)}'");
            sb.AppendLine("New-Item -Path $servicePath -Force | Out-Null");
            sb.AppendLine($"Set-ItemProperty -Path $servicePath -Name 'ElementName' -Type String -Value '{escape(elementName)}'");
        }

        return sb.ToString();
    }

    private static (bool Success, string Message) ExecuteHnsRestart()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -Command \"Restart-Service hns -Force -ErrorAction Stop\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                return (false, "PowerShell konnte nicht gestartet werden.");
            }

            process.WaitForExit();
            var stdErr = process.StandardError.ReadToEnd();
            var stdOut = process.StandardOutput.ReadToEnd();

            if (process.ExitCode == 0)
            {
                Log.Information("HNS restart succeeded. {Output}", stdOut);
                return (true, "OK");
            }

            var errorText = string.IsNullOrWhiteSpace(stdErr) ? stdOut : stdErr;
            return (false, string.IsNullOrWhiteSpace(errorText) ? $"ExitCode {process.ExitCode}" : errorText.Trim());
        }
        catch (Exception ex)
        {
            Log.Error(ex, "HNS restart helper failed");
            return (false, ex.Message);
        }
    }

    private const int SwShow = 5;
    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShutdownBlockReasonCreate(nint hWnd, string pwszReason);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ShutdownBlockReasonDestroy(nint hWnd);
}
