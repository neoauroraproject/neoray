using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Neoray.App.Motion;
using Neoray.App.Services;
using Neoray.Engine;
using Neoray.Engine.Models;
using Neoray.Engine.Safeguard;
using Neoray.Engine.Services;
using Neoray.Protocols.Models;

namespace Neoray.App.ViewModels;

public enum AppTab
{
    Servers,
    Home,
    Routes,
    Speed,
    Tools,
    Settings,
    Shield,
    Usage
}

public partial class MainViewModel : ObservableObject
{
    private readonly AppEngine _engine;

    [ObservableProperty]
    private bool _safeguardEnabled = true;

    [ObservableProperty]
    private bool _safeguardSyncTimezone = true;

    [ObservableProperty]
    private bool _safeguardSyncRegion = true;

    [ObservableProperty]
    private bool _safeguardBlockLocation = true;

    [ObservableProperty]
    private bool _safeguardKillSwitch = true;

    [ObservableProperty]
    private bool _safeguardDnsLeakTest = true;

    [ObservableProperty]
    private int _safeguardMonitorSeconds = 180;

    [ObservableProperty]
    private bool _hasSafeguardReport;

    [ObservableProperty]
    private bool _safeguardDetailsOpen;

    [ObservableProperty]
    private int _safeguardScore;

    [ObservableProperty]
    private string _safeguardGrade = "";

    [ObservableProperty]
    private string _safeguardSummary = "";

    [ObservableProperty]
    private string _safeguardStatusLine = "";

    [ObservableProperty]
    private IBrush _safeguardScoreBrush = Brushes.Gray;

    [ObservableProperty]
    private AppTab _selectedTab = AppTab.Home;

    [ObservableProperty]
    private string _pageTitle = "Connect";

    [ObservableProperty]
    private ConnectionState _connectionState = ConnectionState.Disconnected;

    [ObservableProperty]
    private ConnectionMode _connectionMode = ConnectionMode.Proxy;

    [ObservableProperty]
    private RoutingMode _routingMode = RoutingMode.Smart;

    [ObservableProperty]
    private string _selectedServerName = "Select a server";

    [ObservableProperty]
    private string _selectedServerMeta = "Paste a link or open Servers";

    [ObservableProperty]
    private string _publicIp = "—";

    [ObservableProperty]
    private string _locationLabel = "—";

    [ObservableProperty]
    private string _statusMessage = "Ready";

    [ObservableProperty]
    private double _speedMbps;

    [ObservableProperty]
    private bool _speedRunning;

    [ObservableProperty]
    private string _speedError = "";

    [ObservableProperty]
    private string? _selectedProfileId;

    [ObservableProperty]
    private bool _isProxyMode = true;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _importText = "";

    [ObservableProperty]
    private string _subscriptionUrl = "";

    [ObservableProperty]
    private string _subscriptionName = "";

    [ObservableProperty]
    private int _autoUpdateMinutes = 60;

    [ObservableProperty]
    private string _settingsDnsRemote = "https://1.1.1.1/dns-query";

    [ObservableProperty]
    private string _settingsDnsDirect = "local";

    [ObservableProperty]
    private bool _fakeDns;

    [ObservableProperty]
    private string _dnsStrategy = "prefer_ipv4";

    [ObservableProperty]
    private string _customDnsJson = "";

    [ObservableProperty]
    private int _mixedPort = 2080;

    [ObservableProperty]
    private int _httpPort = 2081;

    [ObservableProperty]
    private int _socksPort = 2082;

    [ObservableProperty]
    private bool _sniffingEnabled = true;

    [ObservableProperty]
    private bool _allowLan;

    [ObservableProperty]
    private string _inboundUser = "";

    [ObservableProperty]
    private string _inboundPass = "";

    [ObservableProperty]
    private string _systemProxyMode = "Global";

    [ObservableProperty]
    private string _proxyBypass = "";

    [ObservableProperty]
    private string _pacPath = "";

    [ObservableProperty]
    private string _tunStack = "mixed";

    [ObservableProperty]
    private string _tunInterfaceName = "neoray-tun";

    [ObservableProperty]
    private int _tunMtu = 9000;

    [ObservableProperty]
    private bool _tunStrictRoute = true;

    [ObservableProperty]
    private bool _tunIpv6;

    [ObservableProperty]
    private string _tunAddress = "172.19.0.1/30";

    [ObservableProperty]
    private string _corePreference = "SingBox";

    [ObservableProperty]
    private string _extraCorePath = "";

    [ObservableProperty]
    private bool _muxEnabled;

    [ObservableProperty]
    private bool _fragmentEnabled;

    [ObservableProperty]
    private string _geoSource = "Loyalsoldier";

    [ObservableProperty]
    private string _updateChannel = "stable";

    [ObservableProperty]
    private string _updateRepo = "neoauroraproject/neoray";

    [ObservableProperty]
    private bool _autoCheckUpdate = true;

    [ObservableProperty]
    private bool _startWithSystem;

    [ObservableProperty]
    private bool _autoConnectOnStart;

    [ObservableProperty]
    private bool _hideOnStart;

    [ObservableProperty]
    private bool _startMinimal;

    [ObservableProperty]
    private bool _motionEnabled = true;

    [ObservableProperty]
    private string _theme = "system";

    [ObservableProperty]
    private string _language = "en";

    [ObservableProperty]
    private string _hotkeyShow = "Ctrl+Shift+N";

    [ObservableProperty]
    private string _hotkeyToggleProxy = "Ctrl+Shift+P";

    [ObservableProperty]
    private string _hotkeyToggleTun = "Ctrl+Shift+T";

    [ObservableProperty]
    private string _webDavUrl = "";

    [ObservableProperty]
    private string _webDavUser = "";

    [ObservableProperty]
    private string _webDavPass = "";

    [ObservableProperty]
    private string _backupStatus = "";

    [ObservableProperty]
    private string _importBackupPath = "";

    [ObservableProperty]
    private string _updateStatus = "";

    [ObservableProperty]
    private string _assetStatus = "";

    [ObservableProperty]
    private string _logs = "";

    [ObservableProperty]
    private string _newRulePattern = "";

    [ObservableProperty]
    private string _settingsCategory = "Connection";

    [ObservableProperty]
    private SettingsCategoryItem? _selectedCategoryItem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SettingsBarText))]
    private bool _hasPendingSettings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SettingsBarText))]
    private string _settingsApplyStatus = "";

    /// <summary>The one line on the Settings bar: what is going on now, else whether anything is unsaved.</summary>
    public string SettingsBarText =>
        SettingsApplyStatus.Length > 0 ? SettingsApplyStatus
        : HasPendingSettings ? "Unsaved changes" : "All changes saved";

    [ObservableProperty]
    private bool _tunDisablePrivateBypass;

    [ObservableProperty]
    private bool _hasSingBox;

    [ObservableProperty]
    private bool _hasXray;

    [ObservableProperty]
    private bool _hasWintun;

    [ObservableProperty]
    private bool _hasGeoAssets;

    [ObservableProperty]
    private string _coreStatusLine = "Checking components…";

    [ObservableProperty]
    private bool _isAssetsBusy;

    [ObservableProperty]
    private GroupTab? _selectedGroupTab;

    [ObservableProperty]
    private bool _connectButtonConnected;

    [ObservableProperty]
    private bool _connectButtonConnecting;

    [ObservableProperty]
    private bool _connectButtonError;

    private static readonly HashSet<string> SettingsPropertyNames = new HashSet<string>
    {
        "MixedPort", "HttpPort", "SocksPort", "SettingsDnsRemote", "SettingsDnsDirect", "FakeDns", "DnsStrategy", "CustomDnsJson", "SniffingEnabled", "AllowLan",
        "InboundUser", "InboundPass", "SystemProxyMode", "ProxyBypass", "PacPath", "TunStack", "TunInterfaceName", "TunMtu", "TunStrictRoute", "TunIpv6",
        "TunAddress", "TunDisablePrivateBypass", "CorePreference", "ExtraCorePath", "MuxEnabled", "FragmentEnabled", "GeoSource", "UpdateRepo", "AutoCheckUpdate",
        "StartWithSystem", "AutoConnectOnStart", "HideOnStart", "StartMinimal", "MotionEnabled", "Theme", "Language", "HotkeyShow", "HotkeyToggleProxy", "HotkeyToggleTun",
        "WebDavUrl", "WebDavUser", "WebDavPass", "SafeguardEnabled", "SafeguardSyncTimezone", "SafeguardSyncRegion", "SafeguardBlockLocation", "SafeguardKillSwitch", "SafeguardDnsLeakTest", "SafeguardMonitorSeconds",
        "PingMethodDisplay", "PingTestUrl", "SpeedTestUrl", "SpeedTestSeconds", "PingConcurrency", "UpdateSubscriptionsOnStart", "SendDeviceId", "LanguageDisplay"
    };

    private bool _loadingSettings;

    public ObservableCollection<SafeguardCheckRow> SafeguardChecks { get; } = new ObservableCollection<SafeguardCheckRow>();

    public bool ShowSafeguardCard => SafeguardEnabled && (HasSafeguardReport || SafeguardStatusLine.Length > 0);

    public ObservableCollection<ProfileRow> Profiles { get; } = new ObservableCollection<ProfileRow>();

    public ObservableCollection<GroupRow> Groups { get; } = new ObservableCollection<GroupRow>();

    public ObservableCollection<GroupTab> GroupTabs { get; } = new ObservableCollection<GroupTab>();

    public ObservableCollection<RouteRule> Rules { get; } = new ObservableCollection<RouteRule>();

    public ObservableCollection<SettingsCategoryItem> SettingsCategories { get; } = new ObservableCollection<SettingsCategoryItem>
    {
        new SettingsCategoryItem("Connection", "Mode, system proxy and the TUN tunnel"),
        new SettingsCategoryItem("Servers", "Ping, speed tests and subscription updates"),
        new SettingsCategoryItem("Network", "Local ports, DNS resolution, routing and geo data"),
        new SettingsCategoryItem("Engine", "Core selection, transport tweaks and components"),
        new SettingsCategoryItem("App", "Startup, appearance, shortcuts, backup and version")
    };

    public ObservableCollection<string> TunStackOptions { get; } = new ObservableCollection<string> { "system", "gvisor", "mixed" };

    public ObservableCollection<string> CorePreferenceOptions { get; } = new ObservableCollection<string> { "SingBox", "Xray" };

    public ObservableCollection<string> ThemeOptions { get; } = new ObservableCollection<string> { "system", "light", "dark" };

    public ObservableCollection<string> ProxyModeOptions { get; } = new ObservableCollection<string> { "Off", "Global", "Pac" };

    public ObservableCollection<string> DnsStrategyOptions { get; } = new ObservableCollection<string> { "prefer_ipv4", "prefer_ipv6", "ipv4_only", "ipv6_only" };

    public ObservableCollection<string> GeoSourceOptions { get; } = new ObservableCollection<string> { "Loyalsoldier", "Chocolate4U", "runetfreedom" };

    public bool IsConnected => ConnectionState == ConnectionState.Connected;

    public bool IsBusy => ConnectionState == ConnectionState.Connecting;

    public bool CanRunSpeedTest => (OoklaInstalled && !IsBusy) || SpeedRunning;

    public bool IsHomeVisible => SelectedTab == AppTab.Home;

    public bool IsServersVisible => SelectedTab == AppTab.Servers;

    public bool IsRoutesVisible => SelectedTab == AppTab.Routes;

    public bool IsSpeedVisible => SelectedTab == AppTab.Speed;

    public bool IsToolsVisible => SelectedTab == AppTab.Tools;

    public bool IsSettingsVisible => SelectedTab == AppTab.Settings;

    public bool IsShieldVisible => SelectedTab == AppTab.Shield;

    public bool IsUsageVisible => SelectedTab == AppTab.Usage;

    public bool IsCategoryConnection => SettingsCategory == "Connection";

    public bool IsCategoryNetwork => SettingsCategory == "Network";

    public bool IsCategoryEngine => SettingsCategory == "Engine";

    public bool IsCategoryApp => SettingsCategory == "App";

    public string SettingsCategoryTitle
    {
        get
        {
            string settingsCategory = SettingsCategory;
            string result = settingsCategory switch
            {
                "Network" => "Network", 
                "Servers" => "Servers & tests", 
                "Engine" => "Engine", 
                "App" => "Application", 
                _ => "Connection", 
            };
            return Loc.T(result);
        }
    }

    public string SettingsCategoryDescription => SettingsCategories.FirstOrDefault((SettingsCategoryItem c) => c.Key == SettingsCategory)?.Description ?? "";

    public string SignalLabel
    {
        get
        {
            if (!IsConnected)
            {
                return "";
            }
            int? selectedProfileLatencyMs = SelectedProfileLatencyMs;
            bool flag = ((!selectedProfileLatencyMs.HasValue || selectedProfileLatencyMs.GetValueOrDefault() == 0) ? true : false);
            return flag ? "▂▃▅▆" : ((SelectedProfileLatencyMs < 200) ? "▂▃▅▆▇" : ((SelectedProfileLatencyMs < 600) ? "▂▃▅" : "▂"));
        }
    }

    private int? SelectedProfileLatencyMs { get; set; }

    public string ConnectButtonText
    {
        get
        {
            ConnectionState connectionState = ConnectionState;
            if (IsReconnecting)
                return "Cancel";
            string result = connectionState switch
            {
                ConnectionState.Connected => "Disconnect", 
                ConnectionState.Connecting => "Connecting…", 
                ConnectionState.Error => "Retry", 
                _ => "Connect", 
            };
            return result;
        }
    }

    public string SpeedButtonText => SpeedRunning ? "Cancel" : "Start";

    public MainViewModel(AppEngine engine)
    {
        _engine = engine;
        _engine.Connection.PortsMoved += (_, moved) => Dispatcher.UIThread.Post(async () =>
        {
            // Show the new ports in Settings without marking anything as an unsaved edit.
            var s = await _engine.GetSettingsAsync();
            var wasLoading = _loadingSettings;
            _loadingSettings = true;
            try
            {
                MixedPort = s.MixedPort;
                HttpPort = s.HttpPort;
                SocksPort = s.SocksPort;
            }
            finally
            {
                _loadingSettings = wasLoading;
            }
            FileLog.Write("ports", "Windows reserved a local port; moved " + string.Join(", ", moved));
            Toast("Local ports changed", Loc.F("Windows reserved the old ports, so Neoray now listens on {0} (HTTP {1}).", s.MixedPort, s.HttpPort));
        });
        _engine.Connection.StateChanged += delegate(object? _, ConnectionState state)
        {
            Dispatcher.UIThread.Post(delegate
            {
                ConnectionState = state;
                OnPropertyChanged("ConnectButtonText");
                OnPropertyChanged("IsConnected");
                OnPropertyChanged("IsBusy");
                OnPropertyChanged("CanRunSpeedTest");
                SyncConnectButtonClasses();
                SyncRowStates();
            });
        };
        _engine.Connection.CoreOutput += delegate(object? _, string line)
        {
            string line2 = line;
            Dispatcher.UIThread.Post(delegate
            {
                Logs = Logs + line2 + Environment.NewLine;
                if (Logs.Length > 20000)
                {
                    MainViewModel mainViewModel = this;
                    string logs = Logs;
                    int length = logs.Length;
                    int num = length - 16000;
                    mainViewModel.Logs = logs.Substring(num, length - num);
                }
            });
        };
        InitShell();
        _engine.Safeguard.ReportUpdated += delegate(object? _, SafeguardReport report)
        {
            SafeguardReport report2 = report;
            Dispatcher.UIThread.Post(delegate
            {
                ApplySafeguardReport(report2);
            });
        };
        _engine.Safeguard.Alert += delegate(object? _, string message)
        {
            string message3 = message;
            Dispatcher.UIThread.Post(delegate
            {
                ShowNotice("Safeguard", message3, canDownload: false);
                StatusMessage = message3;
                KillSwitchActive = _engine.Safeguard.KillSwitchActive;
            });
        };
        _engine.Connection.SafeguardError += delegate(object? _, string message)
        {
            string message2 = message;
            Dispatcher.UIThread.Post(delegate
            {
                SafeguardStatusLine = Loc.F("Safeguard check failed: {0}", message2);
            });
        };
        LoadAsync();
    }

    [RelayCommand]
    private void ToggleSafeguardDetails()
    {
        SafeguardDetailsOpen = !SafeguardDetailsOpen;
    }

    [RelayCommand]
    private async Task RecheckSafeguardAsync()
    {
        if (!IsConnected)
        {
            return;
        }
        SafeguardStatusLine = "Re-checking…";
        try
        {
            AppSettings settings = await _engine.GetSettingsAsync();
            await _engine.Safeguard.RunAsync(settings, settings.ConnectionMode == ConnectionMode.Tun);
        }
        catch (Exception ex)
        {
            SafeguardStatusLine = Loc.F("Safeguard check failed: {0}", ex.Message);
        }
    }

    private void ApplySafeguardReport(SafeguardReport report)
    {
        SafeguardScore = report.Score;
        SafeguardGrade = report.Grade;
        int score = report.Score;
        SolidColorBrush safeguardScoreBrush = ((score >= 90) ? new SolidColorBrush(Color.Parse("#5B5CF6")) : ((score < 70) ? new SolidColorBrush(Color.Parse("#C4314B")) : new SolidColorBrush(Color.Parse("#B45F06"))));
        SafeguardScoreBrush = safeguardScoreBrush;
        GeoVerdict exit = report.Exit;
        List<string> list = new List<string>();
        if ((object)exit != null && exit.Success)
        {
            list.Add(Loc.F("Exit: {0}", exit.Display + " · " + exit.Ip));
        }
        string appliedTimeZone = report.AppliedTimeZone;
        if (appliedTimeZone != null)
        {
            list.Add(Loc.F("Time zone: {0}", appliedTimeZone));
        }
        if (report.KillSwitchActive)
        {
            list.Add("Kill switch on");
        }
        SafeguardSummary = string.Join("   ·   ", list);
        int num = report.Checks.Count(delegate(SafeguardCheck c)
        {
            CheckStatus status = c.Status;
            return (uint)(status - 2) <= 1u;
        });
        SafeguardStatusLine = ((num == 0) ? Loc.F("All {0} checks passed · {1}", report.Checks.Count, report.At.ToString("HH:mm")) : Loc.F("{0} issue(s) found · {1}", num, report.At.ToString("HH:mm")));
        SafeguardChecks.Clear();
        foreach (SafeguardCheck item in report.Checks.OrderByDescending((SafeguardCheck c) => c.Status))
        {
            SafeguardChecks.Add(SafeguardCheckRow.From(item));
        }
        HasSafeguardReport = true;
        ApplyExit(exit);
        _ = RememberExitCountryAsync(exit);
        KillSwitchActive = report.KillSwitchActive;
        NotifyStage();
        if ((object)exit != null && exit.Success)
        {
            PublicIp = exit.Ip;
            LocationLabel = exit.Display;
        }
        if (report.Checks.Any((SafeguardCheck c) => c.Status == CheckStatus.Fail))
        {
            SafeguardDetailsOpen = true;
        }
    }

    private void ClearSafeguardReport()
    {
        HasSafeguardReport = false;
        SafeguardStatusLine = "";
        SafeguardChecks.Clear();
        SafeguardDetailsOpen = false;
    }

    [RelayCommand]
    private void SetProxyMode()
    {
        IsProxyMode = true;
    }

    [RelayCommand]
    private void SetTunMode()
    {
        IsProxyMode = false;
    }

    private void NotifyTabVisibility()
    {
        OnPropertyChanged("IsHomeVisible");
        OnPropertyChanged("IsServersVisible");
        OnPropertyChanged("IsRoutesVisible");
        OnPropertyChanged("IsSpeedVisible");
        OnPropertyChanged("IsToolsVisible");
        OnPropertyChanged("IsSettingsVisible");
        OnPropertyChanged("IsShieldVisible");
        OnPropertyChanged("IsUsageVisible");
        OnPropertyChanged(nameof(IsSettingsAreaVisible));
    }

    private void SyncConnectButtonClasses()
    {
        ConnectButtonConnected = ConnectionState == ConnectionState.Connected;
        ConnectButtonConnecting = ConnectionState == ConnectionState.Connecting || IsReconnecting;
        ConnectButtonError = ConnectionState == ConnectionState.Error && !IsReconnecting;
    }

    private async Task LoadAsync()
    {
        try
        {
            await _engine.InitializeAsync();
            AppSettings settings = await _engine.GetSettingsAsync();
            ApplySettingsToVm(settings);
            ThemeService.Apply(settings.Theme);
            MotionSystem.IsEnabled = settings.MotionEnabled;
            if (SelectedCategoryItem == null)
            {
                SelectedCategoryItem = SettingsCategories.FirstOrDefault();
            }
            OnSettingsCategoryChanged(SettingsCategory);
            SelectedProfileId = settings.SelectedProfileId;
            await RefreshListsAsync();
            await RefreshSelectedLabelAsync();
            SyncConnectButtonClasses();
            RefreshCoreStatus();
            DetectHomeAsync();
            _ = RefreshComponentVersionsAsync();
            await AnnounceIranRoutingAsync(settings);
            bool needsTun = settings.ConnectionMode == ConnectionMode.Tun;
            if (!_engine.Assets.HasRequiredCores(needsTun))
            {
                string missing = ((!File.Exists(_engine.Paths.SingBoxExe)) ? "sing-box core" : "wintun.dll (required for TUN mode)");
                ShowNotice("Downloading components", Loc.F("Fetching {0} in the background…", missing), canDownload: false);
                await DownloadAssetsAsync();
            }
            WatchSubscriptions();
            if (settings.UpdateSubscriptionsOnStart && Groups.Any((GroupRow g) => g.Type == "Subscription"))
            {
                // Every launch starts from fresh server lists; quietly, in the background.
                _ = Dispatcher.UIThread.InvokeAsync(() => RefreshGroupCoreAsync("__all__", SubscriptionFetchMode.Direct));
            }
            // Relaunched elevated from "Restart as Administrator": finish the TUN connect the user asked for.
            StartUpdateWatch();
            StartAdWatch();
            if (settings.AutoStart)
                _ = Task.Run(() => AutoStart.Set(true)); // refresh the logon task (exe path, old Run key)
            // Opened by double-clicking a .neoray file or a neoray:// link (and anything a second launch left).
            await ImportLaunchItemsAsync(LaunchInbox.Normalize(App.StartupArgs));
            await ProcessInboxAsync();
            bool resumeTun = App.StartupArgs.Contains(App.ResumeTunArg) && Elevator.IsElevated();
            if (resumeTun)
            {
                IsProxyMode = false;
                SelectedTab = AppTab.Home;
            }
            if ((resumeTun || settings.AutoConnectOnStart) && !string.IsNullOrEmpty(SelectedProfileId) && !IsConnected)
            {
                await Task.Delay(600);
                await ConnectToggleAsync();
            }
        }
        catch (Exception ex2)
        {
            Exception ex = ex2;
            StatusMessage = ex.Message;
        }
    }

    private bool _subscriptionsWatched;
    private int _subscriptionRefreshQueued;

    /// <summary>Timer-driven subscription updates show up in the lists as soon as they land.</summary>
    private void WatchSubscriptions()
    {
        if (_subscriptionsWatched)
            return;
        _subscriptionsWatched = true;
        _engine.Subscriptions.Updated += (_, _) =>
        {
            if (Interlocked.Exchange(ref _subscriptionRefreshQueued, 1) == 1)
                return;
            Dispatcher.UIThread.Post(async () =>
            {
                await Task.Delay(400);
                Interlocked.Exchange(ref _subscriptionRefreshQueued, 0);
                try { await RefreshListsAsync(); }
                catch (Exception ex) { FileLog.Write("subs", ex.Message); }
            });
        };
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!_loadingSettings && e.PropertyName != null && SettingsPropertyNames.Contains(e.PropertyName))
        {
            HasPendingSettings = true;
            SettingsApplyStatus = "";
        }
    }

    partial void OnSafeguardEnabledChanged(bool value)
    {
        OnPropertyChanged("ShowSafeguardCard");
    }

    partial void OnHasSafeguardReportChanged(bool value)
    {
        OnPropertyChanged("ShowSafeguardCard");
        NotifyRedesign();
    }

    partial void OnSafeguardStatusLineChanged(string value)
    {
        OnPropertyChanged("ShowSafeguardCard");
    }

    partial void OnSelectedTabChanged(AppTab value)
    {
        string pageTitle = value switch
        {
            AppTab.Servers => "Servers", 
            AppTab.Home => "Connect", 
            AppTab.Routes => "Routing", 
            AppTab.Speed => "Speed Test", 
            AppTab.Tools => "Logs", 
            AppTab.Settings => "Settings", 
            AppTab.Shield => "Safeguard", 
            AppTab.Usage => "Subscriptions", 
            _ => "Neoray", 
        };
        PageTitle = pageTitle;
        NotifyTabVisibility();
        if (value == AppTab.Usage)
        {
            _ = LoadUsageAsync();
        }
    }

    partial void OnSpeedRunningChanged(bool value)
    {
        OnPropertyChanged("SpeedButtonText");
        OnPropertyChanged("CanRunSpeedTest");
        OnPropertyChanged(nameof(StartSpeedText));
    }

    partial void OnIsProxyModeChanged(bool value)
    {
        ConnectionMode = ((!value) ? ConnectionMode.Tun : ConnectionMode.Proxy);
        NotifyKillSwitch();
        NotifySpeedAvailability();
        NotifyRoutingCard();
        PersistModeAsync();
    }

    partial void OnSettingsCategoryChanged(string value)
    {
        OnPropertyChanged("IsCategoryConnection");
        OnPropertyChanged("IsCategoryNetwork");
        OnPropertyChanged("IsCategoryTests");
        OnPropertyChanged("IsCategoryEngine");
        OnPropertyChanged("IsCategoryApp");
        OnPropertyChanged("SettingsCategoryTitle");
        OnPropertyChanged("SettingsCategoryDescription");
        foreach (SettingsCategoryItem settingsCategory in SettingsCategories)
        {
            settingsCategory.IsActive = settingsCategory.Key == value;
        }
    }

    partial void OnSelectedCategoryItemChanged(SettingsCategoryItem? value)
    {
        if (value != null)
        {
            SettingsCategory = value.Key;
        }
    }

    private void ApplySettingsToVm(AppSettings s)
    {
        _loadingSettings = true;
        try
        {
            ApplySettingsToVmCore(s);
        }
        finally
        {
            _loadingSettings = false;
            HasPendingSettings = false;
        }
    }

    private void ApplySettingsToVmCore(AppSettings s)
    {
        LoadProfileSettings(s);
        LoadDirectCountries(s);
        LoadApps(s);
        ConnectionMode = s.ConnectionMode;
        IsProxyMode = s.ConnectionMode == ConnectionMode.Proxy;
        RoutingMode = s.RoutingMode;
        MixedPort = s.MixedPort;
        HttpPort = s.HttpPort;
        SocksPort = s.SocksPort;
        SettingsDnsRemote = s.RemoteDns;
        SettingsDnsDirect = s.DirectDns;
        FakeDns = s.FakeDns;
        DnsStrategy = s.DnsStrategy;
        CustomDnsJson = s.CustomDnsJson ?? "";
        SniffingEnabled = s.SniffingEnabled;
        AllowLan = s.AllowLan;
        InboundUser = s.InboundUser;
        InboundPass = s.InboundPass;
        SystemProxyMode = s.SystemProxyMode;
        ProxyBypass = s.ProxyBypass;
        PacPath = s.PacPath ?? "";
        TunStack = s.TunStack;
        TunInterfaceName = s.TunInterfaceName;
        TunMtu = s.TunMtu;
        TunStrictRoute = s.TunStrictRoute;
        TunIpv6 = s.TunIpv6;
        TunAddress = s.TunAddress;
        TunDisablePrivateBypass = s.TunDisablePrivateBypass;
        SafeguardEnabled = s.SafeguardEnabled;
        SafeguardSyncTimezone = s.SafeguardSyncTimezone;
        SafeguardSyncRegion = s.SafeguardSyncRegion;
        SafeguardBlockLocation = s.SafeguardBlockLocation;
        SafeguardKillSwitch = s.SafeguardKillSwitch;
        SafeguardDnsLeakTest = s.SafeguardDnsLeakTest;
        SafeguardMonitorSeconds = s.SafeguardMonitorSeconds;
        KillSwitchEnabled = s.SafeguardKillSwitch;
        CorePreference = s.CorePreference.ToString();
        ExtraCorePath = s.ExtraCorePath;
        MuxEnabled = s.MuxEnabled;
        FragmentEnabled = s.FragmentEnabled;
        GeoSource = s.GeoSource;
        UpdateChannel = s.UpdateChannel;
        LoadComponentSettings(s);
        UpdateRepo = s.UpdateRepo;
        AutoCheckUpdate = s.AutoCheckUpdate;
        StartWithSystem = s.AutoStart;
        AutoConnectOnStart = s.AutoConnectOnStart;
        HideOnStart = s.HideOnStart;
        StartMinimal = s.StartMinimal;
        MotionEnabled = s.MotionEnabled;
        Theme = s.Theme;
        Language = s.Language;
        WindowsNotifications = s.WindowsNotifications;
        HotkeyShow = s.HotkeyShow;
        HotkeyToggleProxy = s.HotkeyToggleProxy;
        HotkeyToggleTun = s.HotkeyToggleTun;
        WebDavUrl = s.WebDavUrl;
        WebDavUser = s.WebDavUser;
        WebDavPass = s.WebDavPass;
        LoadTestSettings(s);
    }

    private void WriteVmToSettings(AppSettings s)
    {
        s.MixedPort = MixedPort;
        s.HttpPort = HttpPort;
        s.SocksPort = SocksPort;
        s.RemoteDns = SettingsDnsRemote;
        s.DirectDns = SettingsDnsDirect;
        s.FakeDns = FakeDns;
        s.DnsStrategy = DnsStrategy;
        s.CustomDnsJson = (string.IsNullOrWhiteSpace(CustomDnsJson) ? null : CustomDnsJson);
        s.SniffingEnabled = SniffingEnabled;
        s.AllowLan = AllowLan;
        s.InboundUser = InboundUser;
        s.InboundPass = InboundPass;
        s.SystemProxyMode = SystemProxyMode;
        s.ProxyBypass = ProxyBypass;
        s.PacPath = (string.IsNullOrWhiteSpace(PacPath) ? null : PacPath);
        s.TunStack = TunStack;
        s.TunInterfaceName = TunInterfaceName;
        s.TunMtu = TunMtu;
        s.TunStrictRoute = TunStrictRoute;
        s.TunIpv6 = TunIpv6;
        s.TunAddress = TunAddress;
        s.TunDisablePrivateBypass = TunDisablePrivateBypass;
        s.SafeguardEnabled = SafeguardEnabled;
        s.SafeguardSyncTimezone = SafeguardSyncTimezone;
        s.SafeguardSyncRegion = SafeguardSyncRegion;
        s.SafeguardBlockLocation = SafeguardBlockLocation;
        s.SafeguardKillSwitch = SafeguardKillSwitch;
        s.SafeguardDnsLeakTest = SafeguardDnsLeakTest;
        s.SafeguardMonitorSeconds = SafeguardMonitorSeconds;
        s.CorePreference = (Enum.TryParse<CoreKind>(CorePreference, out var result) ? result : CoreKind.SingBox);
        s.ExtraCorePath = ExtraCorePath;
        s.MuxEnabled = MuxEnabled;
        s.FragmentEnabled = FragmentEnabled;
        s.GeoSource = GeoSource;
        s.UpdateChannel = UpdateChannel;
        s.UpdateRepo = UpdateRepo;
        s.AutoCheckUpdate = AutoCheckUpdate;
        s.AutoStart = StartWithSystem;
        s.AutoConnectOnStart = AutoConnectOnStart;
        s.HideOnStart = HideOnStart;
        s.StartMinimal = StartMinimal;
        s.MotionEnabled = MotionEnabled;
        s.Theme = Theme;
        s.Language = Language;
        s.HotkeyShow = HotkeyShow;
        s.HotkeyToggleProxy = HotkeyToggleProxy;
        s.HotkeyToggleTun = HotkeyToggleTun;
        s.WebDavUrl = WebDavUrl;
        s.WebDavUser = WebDavUser;
        s.WebDavPass = WebDavPass;
        s.ConnectionMode = ConnectionMode;
        s.RoutingMode = RoutingMode;
        WriteTestSettings(s);
        Loc.Save(_engine.Paths.Root, s.Language);
    }

    private async Task PersistModeAsync()
    {
        AppSettings s = await _engine.GetSettingsAsync();
        bool wasConnected = IsConnected;
        s.ConnectionMode = ConnectionMode;
        await _engine.SaveSettingsAsync(s);
        StatusMessage = ((ConnectionMode == ConnectionMode.Tun) ? "Mode: TUN" : "Mode: PROXY");
        if (wasConnected)
        {
            await _engine.DisconnectAsync();
            await _engine.ConnectAsync(SelectedProfileId);
        }
    }

    private static string? SourceHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Host.Length == 0)
            return null;
        return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
    }

    private static string UpdatedAgo(DateTimeOffset? lastUtc, int autoMinutes)
    {
        string auto = autoMinutes > 0
            ? " · " + (autoMinutes % 60 == 0 ? Loc.F("auto every {0}h", autoMinutes / 60) : Loc.F("auto every {0} min", autoMinutes))
            : "";
        if (lastUtc is not { } t)
            return Loc.T("Not updated yet") + auto;
        var ago = DateTimeOffset.UtcNow - t;
        string when = ago.TotalMinutes < 1 ? Loc.T("just now")
            : ago.TotalHours < 1 ? Loc.F("{0} min ago", (int)ago.TotalMinutes)
            : ago.TotalDays < 1 ? Loc.F("{0}h ago", (int)ago.TotalHours)
            : Loc.F("{0}d ago", (int)ago.TotalDays);
        return Loc.F("Updated {0}", when) + auto;
    }

    public async Task RefreshListsAsync()
    {
        Dictionary<string, (int? LatencyMs, double? SpeedMbps)> prevLatency = Profiles.ToDictionary((ProfileRow p) => p.Id, (ProfileRow p) => (LatencyMs: p.LatencyMs, SpeedMbps: p.SpeedMbps));
        string selectedTabId = SelectedGroupTab?.Id;
        IReadOnlyList<GroupEntity> groups = await _engine.Database.ListGroupsAsync();
        IReadOnlyList<ProfileEntity> profiles = await _engine.Database.ListProfilesAsync();
        IReadOnlyList<RouteRule> rules = await _engine.Database.ListRouteRulesAsync();
        _serviceGroups = await _engine.GetServiceGroupsAsync();
        await Dispatcher.UIThread.InvokeAsync(delegate
        {
            Profiles.Clear();
            Groups.Clear();
            Rules.Clear();
            GroupTabs.Clear();
            foreach (GroupEntity item2 in groups)
            {
                Groups.Add(new GroupRow(item2.Id, item2.Name, item2.Type.ToString(), item2.Url ?? "", item2.AutoUpdateMinutes, item2.LastUpdatedUtc));
            }
            List<ProfileEntity> list = profiles.Where((ProfileEntity p) => string.IsNullOrWhiteSpace(SearchText) || p.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase) || (!IsProtectedGroup(p.GroupId) && p.Address.Contains(SearchText, StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (ProfileEntity item3 in list)
            {
                prevLatency.TryGetValue(item3.Id, out (int?, double?) value);
                bool isProtected = IsProtectedGroup(item3.GroupId);
                ProfileRow item = new ProfileRow(item3.Id, item3.Name, item3.Protocol.ToString(), isProtected ? "" : item3.Address, isProtected ? 0 : item3.Port, value.Item1 ?? item3.LatencyMs, item3.GroupId)
                {
                    SpeedMbps = value.Item2,
                    IsSelected = (item3.Id == SelectedProfileId),
                    FlagCode = CountryHint.FromName(item3.Name) ?? DatabaseService.SavedCountry(item3),
                    IsProtected = isProtected,
                    Meta = isProtected ? $"{item3.Protocol} · {ProtectedLabel(_serviceGroups.ContainsKey(item3.Id) ? item3.Id : item3.GroupId)}" : DescribeProfile(item3)
                };
                Profiles.Add(item);
            }
            GroupTabs.Add(new GroupTab("__all__", Loc.T("All"), Profiles.Count, isAll: true)
            {
                Profiles = new ObservableCollection<ProfileRow>(Profiles)
            });
            var sameName = Groups.GroupBy(g => g.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (GroupRow g in Groups)
            {
                List<ProfileRow> list2 = Profiles.Where((ProfileRow p) => p.GroupId == g.Id).ToList();
                bool isProtected = IsProtectedGroup(g.Id);
                bool isSub = g.Type == "Subscription";
                // The panel's host tells two subscriptions apart; locked and service lists keep it hidden.
                string? host = isSub && !isProtected ? SourceHost(g.Url) : null;
                string label = g.Name.Trim();
                if (host is not null && (label.Length == 0 || label.Equals("Subscription", StringComparison.OrdinalIgnoreCase)))
                    label = host;
                else if (host is not null && sameName.Contains(label))
                    label = $"{label} · {host}";
                // The default names ("Local", "Locked") are the app's own words, so they follow the language.
                label = GroupDisplayName(label);
                GroupTabs.Add(new GroupTab(g.Id, label.Length > 0 ? label : Loc.T("Servers"), list2.Count, isAll: false)
                {
                    IsSubscription = isSub,
                    IsProtected = isProtected,
                    SourceText = isProtected ? ProtectedLabel(g.Id) : host is not null ? host : Loc.T(isSub ? "Subscription" : "Added by hand"),
                    UpdatedText = isSub ? UpdatedAgo(g.LastUpdatedUtc, g.AutoUpdateMinutes) : null,
                    Profiles = new ObservableCollection<ProfileRow>(list2)
                });
            }
            SelectedGroupTab = GroupTabs.FirstOrDefault((GroupTab t) => t.Id == selectedTabId) ?? GroupTabs.FirstOrDefault();
            RebuildHomeSections();
            foreach (RouteRule item4 in rules)
            {
                Rules.Add(item4);
            }
            OnPropertyChanged(nameof(HasRules));
            NotifyRoutingCard();
            NotifyServerChoice();
            SyncRowStates();
        });
    }

    private static string DescribeProfile(ProfileEntity p)
    {
        try
        {
            ProxyProfile proxyProfile = ProfileMapper.ToProxyProfile(p);
            if (p.Protocol == ProtocolType.OpenVPN)
                return $"OpenVPN · {(proxyProfile.Network ?? "udp").ToUpperInvariant()}";
            if (Neoray.Protocols.Parsing.VpnConfigParser.IsWindowsVpn(p.Protocol))
                return $"{Neoray.Engine.Carriers.WindowsVpnCarrier.Describe(p.Protocol)} · Windows VPN";
            bool flag = string.IsNullOrWhiteSpace(proxyProfile.Security);
            bool flag2 = flag;
            if (!flag2)
            {
                string security = proxyProfile.Security;
                bool flag3 = ((security == "none" || security == "0") ? true : false);
                flag2 = flag3;
            }
            string text;
            if (flag2)
            {
                ProtocolType protocol = p.Protocol;
                bool flag3 = (uint)(protocol - 4) <= 2u;
                text = (flag3 ? "TLS" : "NONE");
            }
            else
            {
                text = proxyProfile.Security.ToUpperInvariant();
            }
            string value = text;
            string text2;
            if (string.IsNullOrWhiteSpace(proxyProfile.Network))
            {
                ProtocolType protocol = p.Protocol;
                bool flag3 = (uint)(protocol - 4) <= 2u;
                text2 = (flag3 ? "QUIC" : "TCP");
            }
            else
            {
                text2 = proxyProfile.Network.ToUpperInvariant();
            }
            string value2 = text2;
            return $"{p.Protocol} · {value} · {value2}";
        }
        catch
        {
            return p.Protocol.ToString();
        }
    }

    private async Task RefreshSelectedLabelAsync()
    {
        if (string.IsNullOrEmpty(SelectedProfileId))
        {
            SelectedServerName = "Select a server";
            SelectedServerMeta = "Paste a link or open Servers";
            SelectedServerFlag = null;
            return;
        }
        ProfileEntity p = await _engine.Database.GetProfileAsync(SelectedProfileId);
        if (p == null)
        {
            return;
        }
        // The same number the server list shows (its row is updated by every ping), then a fresh
        // real-delay test in the background.
        SelectedProfileLatencyMs = Profiles.FirstOrDefault(r => r.Id == p.Id)?.LatencyMs ?? p.LatencyMs;
        QueueHomePing();
        OnPropertyChanged("SignalLabel");
        OnPropertyChanged(nameof(PingValue));
        OnPropertyChanged(nameof(HasPing));
        SelectedServerName = (string.IsNullOrWhiteSpace(p.Name) ? $"{p.Address}:{p.Port}" : p.Name);
        SelectedServerMeta = p.Protocol.ToString();
        SelectedServerFlag = CountryHint.FromName(p.Name) ?? DatabaseService.SavedCountry(p);
        foreach (ProfileRow row in Profiles)
        {
            row.IsSelected = row.Id == SelectedProfileId;
        }
        OnPropertyChanged(nameof(SelectedRow));
        OnPropertyChanged(nameof(HasSelectedRow));
        SyncRowStates();
    }

    [RelayCommand]
    private void GoTab(string tab)
    {
        if (Enum.TryParse<AppTab>(tab, out var result))
        {
            SelectedTab = result;
        }
    }

    [RelayCommand]
    private async Task ConnectToggleAsync()
    {
        try
        {
            if (IsConnected || IsBusy || IsReconnecting)
            {
                StopStayingConnected();
                await _engine.DisconnectAsync();
                ClearSafeguardReport();
                StatusMessage = "Disconnected";
                SyncConnectButtonClasses();
                DetectHomeAsync();
                return;
            }
            if (UsesAutoServer ? Profiles.Count == 0 : string.IsNullOrEmpty(SelectedProfileId))
            {
                StatusMessage = UsesAutoServer ? "Add servers first" : "Pick a server first";
                SelectedTab = AppTab.Servers;
                return;
            }
            AppSettings s = await _engine.GetSettingsAsync();
            s.ConnectionMode = ConnectionMode;
            s.RoutingMode = RoutingMode;
            await _engine.SaveSettingsAsync(s);
            if (ConnectionMode == ConnectionMode.Tun && !Elevator.IsElevated())
            {
                ShowNotice("Administrator required", "TUN mode routes every app through the VPN, which needs Administrator. Neoray will restart and connect right away.", canDownload: false, canElevate: true);
                StatusMessage = "TUN requires Administrator";
                return;
            }
            await ConnectForProfileAsync();
            int? latency = _engine.Connection.EgressLatencyMs;
            StatusMessage = ((ConnectionMode == ConnectionMode.Tun) ? ("Connected (TUN)" + ((!latency.HasValue) ? "" : $" · {latency} ms")) : ("Connected (PROXY)" + ((!latency.HasValue) ? "" : $" · {latency} ms")));
            ClearNotice();
            KillSwitchActive = _engine.Safeguard.KillSwitchActive;
            if (s.SafeguardEnabled)
            {
                ClearSafeguardReport();
                SafeguardStatusLine = "Checking exit location and leaks…";
                PublicIp = "Checking…";
            }
            else
            {
                RefreshIpAsync();
            }
            SyncConnectButtonClasses();
        }
        catch (FileNotFoundException ex2)
        {
            FileNotFoundException fnf = ex2;
            ShowNotice("Core binary missing", fnf.Message, canDownload: true);
            StatusMessage = "Core missing — download from Tools";
            SyncConnectButtonClasses();
        }
        catch (Exception ex3)
        {
            Exception ex = ex3;
            ShowNotice("Connection failed", ex.Message, canDownload: false);
            StatusMessage = ex.Message;
            SyncConnectButtonClasses();
        }
    }

    private void ShowNotice(string title, string body, bool canDownload, bool canElevate = false)
    {
        ClearNotice();
        var item = PushToast(title, body, KindOf(title), notice: true);
        item.CanDownload = canDownload;
        item.CanElevate = canElevate;
    }

    private void ClearNotice()
    {
        foreach (var t in Toasts.Where(t => t.IsNotice).ToList())
            CloseToast(t);
    }

    [RelayCommand]
    private async Task RefreshIpAsync()
    {
        PublicIp = "Checking…";
        try
        {
            AppSettings settings = await _engine.GetSettingsAsync();
            bool connected = IsConnected;
            IpInfo info = await _engine.Connectivity.GetPublicIpAsync(settings, connected);
            if (info.Success)
            {
                PublicIp = info.Address;
                LocationLabel = ((!string.IsNullOrEmpty(info.Country)) ? (info.Country + (connected ? " · via Neoray" : " · direct")) : (connected ? "Via Neoray" : "Direct"));
            }
            else
            {
                PublicIp = "Unavailable";
                LocationLabel = info.Error ?? (connected ? "Tunnel not passing traffic" : "No internet");
            }
        }
        catch (Exception ex2)
        {
            Exception ex = ex2;
            PublicIp = "Unavailable";
            LocationLabel = ex.Message;
        }
    }

    [RelayCommand]
    private Task SelectProfileAsync(string? id) => UseProfileAsync(id, goHome: true);

    /// <summary>
    /// Makes <paramref name="id"/> the server Connect uses (switching the live connection to it),
    /// and opens Home when <paramref name="goHome"/>.
    /// </summary>
    private async Task UseProfileAsync(string? id, bool goHome)
    {
        if (string.IsNullOrEmpty(id))
        {
            return;
        }
        bool changed = id != SelectedProfileId;
        // Picking a server by hand means "use this one": leave the automatic profiles.
        if (UsesAutoServer)
            await SelectConnectProfileAsync("Manual");
        SelectedProfileId = id;
        await _engine.SelectProfileAsync(id);
        await RefreshSelectedLabelAsync();
        if (goHome)
            SelectedTab = AppTab.Home;
        if (!changed || !IsConnected)
        {
            return;
        }
        try
        {
            ClearSafeguardReport();
            SafeguardStatusLine = "Switching server…";
            await _engine.DisconnectAsync();
            await _engine.ConnectAsync(id);
            SyncConnectButtonClasses();
            SafeguardStatusLine = "Checking exit location and leaks…";
        }
        catch (Exception ex)
        {
            ShowNotice("Connection failed", ex.Message, canDownload: false);
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ImportClipboardAsync()
    {
        if (string.IsNullOrWhiteSpace(ImportText))
        {
            StatusMessage = "Paste a vless/vmess/hy2 link or sub body";
            return;
        }
        IReadOnlyList<ProfileEntity> list = await _engine.ImportAsync(ImportText);
        StatusMessage = $"Imported {list.Count} node(s)";
        ImportText = "";
        await RefreshListsAsync();
        if (list.Count > 0)
        {
            SelectedProfileId = list[0].Id;
            await _engine.SelectProfileAsync(list[0].Id);
            await RefreshSelectedLabelAsync();
        }
        SelectedTab = AppTab.Servers;
    }

    [RelayCommand]
    private async Task AddSubscriptionAsync()
    {
        if (string.IsNullOrWhiteSpace(SubscriptionUrl))
        {
            StatusMessage = "Enter subscription URL";
            return;
        }
        await _engine.ImportSubscriptionAsync(SubscriptionName, SubscriptionUrl.Trim(), AutoUpdateMinutes);
        StatusMessage = "Subscription fetched & scheduled";
        await RefreshListsAsync();
        SelectedTab = AppTab.Servers;
    }

    [RelayCommand]
    private Task RefreshGroupAsync(string? groupId)
    {
        return RefreshGroupCoreAsync(groupId, SubscriptionFetchMode.Direct);
    }

    [RelayCommand]
    private Task RefreshGroupViaVpnAsync(string? groupId)
    {
        return RefreshGroupCoreAsync(groupId, SubscriptionFetchMode.ThroughCore);
    }

    private async Task RefreshGroupCoreAsync(string? groupId, SubscriptionFetchMode mode)
    {
        bool viaVpn = mode == SubscriptionFetchMode.ThroughCore;
        if (viaVpn && !IsConnected)
        {
            StatusMessage = "Connect first to refresh through the VPN";
            return;
        }
        List<string> targets = ((string.IsNullOrEmpty(groupId) || groupId == "__all__") ? (from g in Groups
            where g.Type == "Subscription"
            select g.Id).ToList() : new List<string>(1) { groupId });
        if (targets.Count == 0)
        {
            StatusMessage = "No subscription groups to refresh";
            return;
        }
        AppSettings settings = await _engine.GetSettingsAsync();
        int total = 0;
        int failed = 0;
        StatusMessage = (viaVpn ? "Refreshing via VPN…" : "Refreshing subscription…");
        foreach (string id in targets)
        {
            try
            {
                int num = total;
                total = num + await _engine.Subscriptions.RefreshAsync(id, mode, settings);
            }
            catch (Exception ex)
            {
                failed++;
                StatusMessage = ex.Message;
                // The panel's own answer (device limit): refreshing again won't help, so say it out loud.
                if (ex is Neoray.Engine.Services.SubscriptionDeviceException)
                    Toast(Groups.FirstOrDefault(g => g.Id == id)?.Name ?? "Subscription", ex.Message);
            }
        }
        await RefreshListsAsync();
        StatusMessage = ((failed == 0) ? $"Updated {total} node(s){(viaVpn ? " via VPN" : "")}" : $"Updated {total} node(s), {failed} subscription(s) failed");
    }

    [RelayCommand]
    private async Task RefreshLatencyAsync()
    {
        await PingGroupAsync("__all__");
    }

    [RelayCommand]
    private Task PingGroupAsync(string? groupId) => PingScopeAsync(groupId, method: null);

    [RelayCommand]
    private Task PingGroupTcpAsync(string? groupId) => PingScopeAsync(groupId, "Tcp");

    [RelayCommand]
    private Task PingGroupRealAsync(string? groupId) => PingScopeAsync(groupId, "RealDelay");

    private static string PingMethodLabel(string method) =>
        method.Equals("Tcp", StringComparison.OrdinalIgnoreCase) ? "TCP ping" : "Real delay";

    /// <summary>
    /// Pings every server in a group (or all), in rounds of PingConcurrency.
    /// <paramref name="method"/> null = the method chosen in Settings.
    /// </summary>
    private async Task PingScopeAsync(string? groupId, string? method)
    {
        bool all = string.IsNullOrEmpty(groupId) || groupId == "__all__";
        string label = all ? "all servers" : (Groups.FirstOrDefault((GroupRow g) => g.Id == groupId)?.Name ?? "group");
        IReadOnlyList<ProfileEntity> entities = await _engine.Database.ListProfilesAsync();
        List<ProfileEntity> scoped = all ? entities.ToList() : entities.Where((ProfileEntity e) => e.GroupId == groupId).ToList();
        if (scoped.Count == 0)
        {
            StatusMessage = "No servers to ping in " + label;
            return;
        }

        AppSettings settings = await _engine.GetSettingsAsync();
        method ??= settings.PingMethod;
        string kind = PingMethodLabel(method);

        // Every row being tested shows "…", so it is clear which servers are in this run.
        foreach (ProfileEntity e in scoped)
        {
            ProfileRow? waiting = Profiles.FirstOrDefault((ProfileRow p) => p.Id == e.Id);
            if (waiting != null)
            {
                waiting.IsPingTesting = true;
            }
        }

        int done = 0;
        int ok = 0;
        (string Name, int Ms)? best = null;
        StatusMessage = $"{kind} · {label} · testing {scoped.Count} servers…";
        void Show(ProfileEntity entity, int? ms)
        {
            done++;
            if (ms is int v && v > 0)
            {
                ok++;
                if (best == null || v < best.Value.Ms)
                {
                    best = (ProfileRow.StripFlags(entity.Name), v);
                }
            }
            ProfileRow? row = Profiles.FirstOrDefault((ProfileRow p) => p.Id == entity.Id);
            if (row != null)
            {
                row.LatencyMs = ms;
                row.IsPingTesting = false;
            }
            StatusMessage = $"{kind} · {label} · {done}/{scoped.Count}";
        }

        try
        {
            await Task.Run(() => _engine.SpeedTest.MeasureManyAsync(scoped, _engine.Database, settings, method,
                (entity, ms) => Dispatcher.UIThread.Post(() => Show(entity, ms))));
            // Let the last posted results land before the summary below.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        }
        catch (Exception ex)
        {
            FileLog.Write("ping", ex.Message);
        }
        finally
        {
            foreach (ProfileEntity e in scoped)
            {
                ProfileRow? left = Profiles.FirstOrDefault((ProfileRow p) => p.Id == e.Id);
                if (left != null)
                {
                    left.IsPingTesting = false;
                }
            }
        }
        RebuildTabProfiles();
        StatusMessage = best is { } b
            ? $"{kind} · {label}: {ok}/{scoped.Count} reachable · fastest {b.Name} ({b.Ms} ms)"
            : $"{kind} · {label}: no server answered";
    }

    [RelayCommand]
    private async Task SpeedGroupAsync(string? groupId)
    {
        string groupId2 = groupId;
        IReadOnlyList<ProfileEntity> entities = await _engine.Database.ListProfilesAsync();
        IReadOnlyList<ProfileEntity> readOnlyList2;
        if (!string.IsNullOrEmpty(groupId2) && !(groupId2 == "__all__"))
        {
            IReadOnlyList<ProfileEntity> readOnlyList = entities.Where((ProfileEntity e) => e.GroupId == groupId2).ToList();
            readOnlyList2 = readOnlyList;
        }
        else
        {
            readOnlyList2 = entities;
        }
        IReadOnlyList<ProfileEntity> scoped = readOnlyList2;
        StatusMessage = "Speed testing group…";
        foreach (ProfileEntity entity in scoped)
        {
            ProfileRow row = Profiles.FirstOrDefault((ProfileRow p) => p.Id == entity.Id);
            if (row != null)
            {
                row.IsSpeedTesting = true;
            }
            try
            {
                ProfileSpeedResult result = await _engine.MeasureProfileSpeedAsync(entity.Id);
                if (row != null)
                {
                    row.SpeedMbps = result.MegabitsPerSecond;
                    row.IsSpeedTesting = false;
                }
            }
            catch
            {
                if (row != null)
                {
                    row.SpeedMbps = null;
                    row.IsSpeedTesting = false;
                }
            }
        }
        RebuildTabProfiles();
        StatusMessage = "Group speed test complete";
    }

    private void RebuildTabProfiles()
    {
        foreach (GroupTab tab in GroupTabs)
        {
            tab.Profiles.Clear();
            IEnumerable<ProfileRow> enumerable;
            if (!tab.IsAll)
            {
                enumerable = Profiles.Where((ProfileRow p) => p.GroupId == tab.Id);
            }
            else
            {
                IEnumerable<ProfileRow> profiles = Profiles;
                enumerable = profiles;
            }
            IEnumerable<ProfileRow> enumerable2 = enumerable;
            foreach (ProfileRow item in enumerable2)
            {
                tab.Profiles.Add(item);
            }
            tab.Count = tab.Profiles.Count;
        }
        RebuildHomeSections();
    }

    [RelayCommand]
    private async Task SetRoutingAsync(string mode)
    {
        if (!Enum.TryParse<RoutingMode>(mode, out var i) || i == RoutingMode)
            return;
        RoutingMode = i;
        AppSettings s = await _engine.GetSettingsAsync();
        s.RoutingMode = i;
        await _engine.SaveSettingsAsync(s);
        StatusMessage = $"Routing: {i}";
        UpdateDirectCountriesNote(s);
        Toast(Loc.F("Routing: {0}", RoutingTitle), RoutingDetail, ToastKind.Info);
        await ApplyRoutingChangeAsync();
    }

    [RelayCommand]
    private Task RunSpeedTestAsync() => RunSpeedKindAsync("auto");

    [RelayCommand]
    private async Task DownloadAssetsAsync()
    {
        if (IsAssetsBusy)
        {
            return;
        }
        IsAssetsBusy = true;
        AssetStatus = "Downloading cores & geo…";
        try
        {
            AppSettings settings = await _engine.GetSettingsAsync();
            Progress<AssetDownloadProgress> progress = new Progress<AssetDownloadProgress>(delegate(AssetDownloadProgress p)
            {
                AssetStatus = $"{p.Label}: {p.Percent:0.#}%";
            });
            AssetDownloader assets = _engine.Assets;
            string geoSource = settings.GeoSource;
            await assets.DownloadAllAsync(progress, default(CancellationToken), geoSource);
            RefreshCoreStatus();
            AssetStatus = (_engine.Assets.HasRequiredCores(requireTun: true) ? "sing-box, Xray, WinTun, geoip & geosite ready" : "Download finished but some components are still missing — retry.");
            if (_engine.Assets.HasRequiredCores(ConnectionMode == ConnectionMode.Tun))
            {
                ClearNotice();
            }
        }
        catch (Exception ex2)
        {
            Exception ex = ex2;
            AssetStatus = ex.Message;
            RefreshCoreStatus();
        }
        finally
        {
            IsAssetsBusy = false;
        }
    }

    private void RefreshCoreStatus()
    {
        HasSingBox = File.Exists(_engine.Paths.SingBoxExe);
        HasXray = _engine.Assets.HasXray();
        HasWintun = _engine.Assets.HasWintun();
        HasGeoAssets = _engine.Assets.HasGeoAssets();
        RefreshOpenVpnStatus();
        CoreStatusLine = $"sing-box {Mark(HasSingBox)}   ·   Xray {Mark(HasXray)}   ·   WinTun {Mark(HasWintun)}   ·   Geo {Mark(HasGeoAssets)}";
        static string Mark(bool ok)
        {
            return Loc.T(ok ? "ready" : "missing");
        }
    }

    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        if (IsUpdateReady)
        {
            UpdateStatus = "";
            return;
        }
        UpdateStatus = "Checking…";
        AppSettings settings = await _engine.GetSettingsAsync();
        UpdateStatus = await CheckAndDownloadUpdateAsync(settings, manual: true);
    }

    [RelayCommand]
    private async Task ApplySettingsAsync()
    {
        try
        {
            SettingsApplyStatus = "Applying…";
            AppSettings s = await _engine.GetSettingsAsync();
            string before = Snapshot(s);
            WriteVmToSettings(s);
            await _engine.SaveSettingsAsync(s);
            TrySetAutoStart(s.AutoStart);
            ThemeService.Apply(s.Theme);
            MotionSystem.IsEnabled = s.MotionEnabled;
            bool coreFieldsChanged = before != Snapshot(s);
            bool reconnected = false;
            if (IsConnected && coreFieldsChanged)
            {
                await _engine.DisconnectAsync();
                await _engine.ConnectAsync(SelectedProfileId);
                reconnected = true;
            }
            else if (!IsConnected || s.ConnectionMode == ConnectionMode.Tun)
            {
                if (s.SystemProxyMode.Equals("Off", StringComparison.OrdinalIgnoreCase))
                {
                    _engine.SystemProxy.ForceDisable();
                }
            }
            else if (s.SystemProxyMode.Equals("Off", StringComparison.OrdinalIgnoreCase))
            {
                _engine.SystemProxy.TryRevert();
            }
            else if (_engine.SystemProxy.IsSupported)
            {
                _engine.SystemProxy.Apply("127.0.0.1", s.MixedPort, s.ProxyBypass);
            }
            HasPendingSettings = false;
            if (s.Language != Loc.Code)
            {
                if (s.Language == "fa")
                    await UseIranRoutingAsync();
                RestartForLanguage();
                return;
            }
            SettingsApplyStatus = "";
            StatusMessage = "Settings applied";
            Toast("Settings saved", reconnected ? "Neoray reconnected so they take effect." : "", ToastKind.Good);
            RefreshCoreStatus();
        }
        catch (Exception ex2)
        {
            Exception ex = ex2;
            SettingsApplyStatus = "";
            StatusMessage = ex.Message;
            Toast("Couldn't save the settings", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DiscardSettingsAsync()
    {
        ApplySettingsToVm(await _engine.GetSettingsAsync());
        SettingsApplyStatus = "";
        Toast("Changes discarded", "", ToastKind.Info);
    }

    private static string Snapshot(AppSettings s)
    {
        return string.Join('|',
            s.MixedPort,
            s.HttpPort,
            s.SocksPort,
            s.AllowLan,
            s.SniffingEnabled,
            s.InboundUser,
            s.InboundPass,
            s.RemoteDns,
            s.DirectDns,
            s.FakeDns,
            s.DnsStrategy,
            s.CustomDnsJson,
            s.TunStack,
            s.TunInterfaceName,
            s.TunMtu,
            s.TunStrictRoute,
            s.TunIpv6,
            s.TunAddress,
            s.TunDisablePrivateBypass,
            s.CorePreference,
            s.ExtraCorePath,
            s.MuxEnabled,
            s.FragmentEnabled,
            s.RoutingMode,
            s.ConnectionMode);
    }

    private static void TrySetAutoStart(bool enable)
    {
        try
        {
            AutoStart.Set(enable);
        }
        catch
        {
        }
    }

    [RelayCommand]
    private async Task ExportConfigAsync()
    {
        try
        {
            AppSettings settings = await _engine.GetSettingsAsync();
            string path = Path.Combine(_engine.Paths.Data, $"neoray-backup-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            await File.WriteAllTextAsync(path, json);
            BackupStatus = Loc.F("Exported to {0}", path);
        }
        catch (Exception ex2)
        {
            Exception ex = ex2;
            BackupStatus = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ImportConfigAsync()
    {
        try
        {
            string path = ImportBackupPath.Trim();
            if (string.IsNullOrEmpty(path))
            {
                path = (from f in Directory.EnumerateFiles(_engine.Paths.Data, "neoray-backup-*.json")
                    orderby f descending
                    select f).FirstOrDefault() ?? "";
            }
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                BackupStatus = "No backup file found — enter a full path.";
                return;
            }
            AppSettings restored = JsonSerializer.Deserialize<AppSettings>(await File.ReadAllTextAsync(path));
            if (restored == null)
            {
                BackupStatus = "Backup file could not be read.";
                return;
            }
            restored.SelectedProfileId = SelectedProfileId;
            await _engine.SaveSettingsAsync(restored);
            ApplySettingsToVm(restored);
            BackupStatus = "Imported " + Path.GetFileName(path) + " — press Apply to push it to the system.";
            HasPendingSettings = true;
        }
        catch (Exception ex2)
        {
            Exception ex = ex2;
            BackupStatus = ex.Message;
        }
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        await RefreshListsAsync();
    }

    [RelayCommand]
    private async Task TestProfileSpeedAsync(string? id)
    {
        string id2 = id;
        if (string.IsNullOrEmpty(id2))
        {
            return;
        }
        ProfileRow row = Profiles.FirstOrDefault((ProfileRow p) => p.Id == id2);
        if (row != null)
        {
            row.IsSpeedTesting = true;
        }
        try
        {
            ProfileSpeedResult result = await _engine.MeasureProfileSpeedAsync(id2);
            if (row != null)
            {
                row.SpeedMbps = result.MegabitsPerSecond;
                row.IsSpeedTesting = false;
            }
            StatusMessage = (result.Success ? $"Speed: {result.MegabitsPerSecond:F1} Mbps" : (result.Error ?? "Speed test failed"));
        }
        catch (Exception ex)
        {
            if (row != null)
            {
                row.SpeedMbps = null;
                row.IsSpeedTesting = false;
            }
            StatusMessage = ConnectivityService.Unwrap(ex).Message;
        }
    }

    [RelayCommand]
    private Task TestProfilePingAsync(string? id) => PingOneAsync(id, method: null);

    [RelayCommand]
    private Task TestProfilePingTcpAsync(string? id) => PingOneAsync(id, "Tcp");

    [RelayCommand]
    private Task TestProfilePingRealAsync(string? id) => PingOneAsync(id, "RealDelay");

    private async Task PingOneAsync(string? id, string? method)
    {
        if (string.IsNullOrEmpty(id))
        {
            return;
        }
        ProfileEntity? entity = await _engine.Database.GetProfileAsync(id);
        if (entity == null)
        {
            return;
        }
        AppSettings settings = await _engine.GetSettingsAsync();
        method ??= settings.PingMethod;
        ProfileRow? row = Profiles.FirstOrDefault((ProfileRow p) => p.Id == id);
        if (row != null)
        {
            row.IsPingTesting = true;
        }
        try
        {
            int? ms = await Task.Run(() => _engine.SpeedTest.MeasureAndStoreAsync(entity, _engine.Database, settings, method));
            if (row != null)
            {
                row.LatencyMs = ms;
            }
            StatusMessage = ms.HasValue ? $"{PingMethodLabel(method)}: {ms} ms" : $"{PingMethodLabel(method)}: no answer";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            if (row != null)
            {
                row.IsPingTesting = false;
            }
        }
    }

    [RelayCommand]
    private async Task TestAllSpeedAsync()
    {
        await SpeedGroupAsync("__all__");
    }

    [RelayCommand]
    private void OpenSettings()
    {
        SelectedTab = AppTab.Settings;
    }
}

public partial class ProfileRow : ObservableObject
{
    [ObservableProperty]
    private int? _latencyMs;

    [ObservableProperty]
    private double? _speedMbps;

    [ObservableProperty]
    private bool _isSpeedTesting;

    [ObservableProperty]
    private bool _isPingTesting;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Open in the Servers page's details panel.</summary>
    [ObservableProperty]
    private bool _isViewed;

    /// <summary>The server the connection runs on right now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectTip))]
    private bool _isLive;

    /// <summary>The server being connected to (Connecting…).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectTip))]
    private bool _isDialing;

    public string ConnectTip => IsLive ? "Disconnect" : IsDialing ? "Connecting… (click to cancel)" : "Connect to this server";

    /// <summary>Picked by the Smart or Gaming profile for the current connection.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BadgeText), nameof(ShowBadge))]
    private bool _isAutoPicked;

    /// <summary>The marker that makes the server Connect uses stand out in the list.</summary>
    public string BadgeText => IsLive ? (IsAutoPicked ? "Connected · auto-picked" : "Connected")
        : IsDialing ? "Connecting…"
        : IsAutoPicked ? "Auto-picked"
        : IsSelected ? "Connect uses this"
        : "";

    public bool ShowBadge => BadgeText.Length > 0;

    partial void OnIsLiveChanged(bool value) { OnPropertyChanged(nameof(BadgeText)); OnPropertyChanged(nameof(ShowBadge)); }
    partial void OnIsDialingChanged(bool value) { OnPropertyChanged(nameof(BadgeText)); OnPropertyChanged(nameof(ShowBadge)); }
    partial void OnIsSelectedChanged(bool value) { OnPropertyChanged(nameof(BadgeText)); OnPropertyChanged(nameof(ShowBadge)); }

    private static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#7FA39E95"));

    public string Id { get; }

    public string Name { get; }

    public string Type { get; }

    public string Address { get; }

    public int Port { get; }

    public string GroupId { get; }

    public string? FlagCode { get; init; }

    public string Meta { get; init; } = "";

    public bool HasFlag => FlagCode != null;

    public string Initials => string.IsNullOrWhiteSpace(DisplayName) ? "?" : DisplayName[..Math.Min(2, DisplayName.Length)].ToUpperInvariant();

    /// <summary>
    /// Name without flag emoji: Windows fonts draw those as bare letters ("IR", "US"),
    /// and the row already shows a real flag image.
    /// </summary>
    public string DisplayName => _displayName ??= StripFlags(Name);
    private string? _displayName;

    private static readonly System.Text.RegularExpressions.Regex FlagEmoji =
        new(@"(\uD83C[\uDDE6-\uDDFF]){2}", System.Text.RegularExpressions.RegexOptions.Compiled);

    public static string StripFlags(string? name)
    {
        var cleaned = FlagEmoji.Replace(name ?? "", "").Trim(' ', '-', '|', '·', '_', '\t');
        return cleaned.Length == 0 ? (name ?? "").Trim() : cleaned;
    }

    partial void OnLatencyMsChanged(int? value)
    {
        OnPropertyChanged("ShowLatency");
        NotifySignal();
    }

    partial void OnSpeedMbpsChanged(double? value)
    {
        OnPropertyChanged("ShowSpeedResult");
    }

    partial void OnIsSpeedTestingChanged(bool value)
    {
        OnPropertyChanged("ShowSpeedResult");
    }

    partial void OnIsPingTestingChanged(bool value)
    {
        OnPropertyChanged("ShowLatency");
        NotifySignal();
    }

    public bool ShowSpeedResult => !IsSpeedTesting && SpeedMbps.HasValue;

    public bool ShowLatency => !IsPingTesting && LatencyMs.HasValue;

    public string LatencyText
    {
        get
        {
            if (IsPingTesting)
            {
                return "…";
            }
            int? latencyMs = LatencyMs;
            bool flag;
            if (latencyMs.HasValue)
            {
                int valueOrDefault = latencyMs.GetValueOrDefault();
                if (valueOrDefault > 0)
                {
                    flag = false;
                    goto IL_0034;
                }
            }
            flag = true;
            goto IL_0034;
            IL_0034:
            return (!flag) ? $"{LatencyMs}ms" : ((!LatencyMs.HasValue) ? "—" : "timeout");
        }
    }

    public int SignalLevel
    {
        get
        {
            int? latencyMs = LatencyMs;
            if (!latencyMs.HasValue)
            {
                goto IL_003c;
            }
            int valueOrDefault = latencyMs.GetValueOrDefault();
            int result;
            if (valueOrDefault >= 300)
            {
                result = ((valueOrDefault >= 600) ? 1 : 2);
            }
            else
            {
                if (valueOrDefault <= 0)
                {
                    goto IL_003c;
                }
                result = ((valueOrDefault >= 150) ? 3 : 4);
            }
            goto IL_0050;
            IL_003c:
            result = 0;
            goto IL_0050;
            IL_0050:
            return result;
        }
    }

    public IBrush SignalBrush
    {
        get
        {
            int signalLevel = SignalLevel;
            string s = signalLevel switch
            {
                4 => "#5B5CF6", 
                3 => "#5B5CF6", 
                2 => "#B45F06", 
                1 => "#C4314B", 
                _ => "#A39E95", 
            };
            return new SolidColorBrush(Color.Parse(s));
        }
    }

    public IBrush Bar1 => (SignalLevel >= 1) ? SignalBrush : Dim;

    public IBrush Bar2 => (SignalLevel >= 2) ? SignalBrush : Dim;

    public IBrush Bar3 => (SignalLevel >= 3) ? SignalBrush : Dim;

    public IBrush Bar4 => (SignalLevel >= 4) ? SignalBrush : Dim;

    public ProfileRow(string id, string name, string type, string address, int port, int? latency, string groupId)
    {
        Id = id;
        Name = name;
        Type = type;
        Address = address;
        Port = port;
        LatencyMs = latency;
        GroupId = groupId;
    }

    private void NotifySignal()
    {
        OnPropertyChanged("LatencyText");
        OnPropertyChanged("SignalLevel");
        OnPropertyChanged("SignalBrush");
        OnPropertyChanged("Bar1");
        OnPropertyChanged("Bar2");
        OnPropertyChanged("Bar3");
        OnPropertyChanged("Bar4");
    }
}

public sealed record SafeguardCheckRow(string Title, string Detail, string StatusText, IBrush StatusBrush)
{
    public static SafeguardCheckRow From(SafeguardCheck c)
    {
        string title = c.Title;
        string detail = c.Detail;
        CheckStatus status = c.Status;
        string text = status switch
        {
            CheckStatus.Pass => "OK", 
            CheckStatus.Info => "INFO", 
            CheckStatus.Warn => "WARN", 
            _ => "LEAK", 
        };
        string statusText = text;
        CheckStatus status2 = c.Status;
        string s = status2 switch
        {
            CheckStatus.Pass => "#5B5CF6", 
            CheckStatus.Info => "#A39E95", 
            CheckStatus.Warn => "#B45F06", 
            _ => "#C4314B", 
        };
        return new SafeguardCheckRow(title, detail, statusText, new SolidColorBrush(Color.Parse(s)));
    }
}

public sealed record GroupRow(string Id, string Name, string Type, string Url, int AutoUpdateMinutes, DateTimeOffset? LastUpdatedUtc = null);

public partial class SettingsCategoryItem : ObservableObject
{
    [ObservableProperty]
    private bool _isActive;

    public string Key { get; }

    public string Description { get; }

    public string Label => Neoray.App.Services.Loc.T(Key);

    public SettingsCategoryItem(string key, string description)
    {
        Key = key;
        Description = Neoray.App.Services.Loc.T(description);
    }
}

public partial class GroupTab : ObservableObject
{
    [ObservableProperty]
    private int _count;

    public string Id { get; }

    public string Name { get; }

    public bool IsAll { get; }

    public ObservableCollection<ProfileRow> Profiles { get; set; } = new ObservableCollection<ProfileRow>();

    public string Header => $"{Name} · {Count}";

    /// <summary>Second line of the source card: how many servers, and data / days left.</summary>
    public string Detail => HasQuota ? $"{CountText} · {QuotaText}" : CountText;

    public string CountText => Count == 1 ? Loc.T("1 server") : Loc.F("{0} servers", Count);

    /// <summary>Where the list comes from: the panel's host, "Added by hand", or what locked it.</summary>
    public string? SourceText { get; init; }

    /// <summary>"Updated 3h ago · auto every 12h" for subscriptions.</summary>
    public string? UpdatedText { get; init; }

    public bool IsLocal => !IsAll && !IsSubscription && !IsProtected;

    public bool IsLink => IsSubscription && !IsProtected;

    /// <summary>Open (servers shown) in the home list's section for this group.</summary>
    [ObservableProperty]
    private bool _isExpanded = true;

    /// <summary>Short quota line for the section header, e.g. "12.4 GB left · 18d".</summary>
    [ObservableProperty]
    private string? _quotaText;

    /// <summary>"7 days left", on a badge of its own: in one line with the data, right-to-left text shuffles the numbers.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDays))]
    private string? _daysText;

    public bool HasDays => !string.IsNullOrEmpty(DaysText);

    /// <summary>False for unlimited plans: no meter to draw.</summary>
    [ObservableProperty]
    private bool _hasDataLimit;

    /// <summary>Data left as 0–100 for the header meter; 100 when unlimited.</summary>
    [ObservableProperty]
    private double _quotaPercent;

    [ObservableProperty]
    private bool _quotaWarn;

    [ObservableProperty]
    private bool _quotaBad;

    public bool HasQuota => !string.IsNullOrEmpty(QuotaText);

    public bool IsSubscription { get; init; }

    public string UpdatedSuffix => string.IsNullOrEmpty(UpdatedText) ? "" : " · " + UpdatedText;

    public string ToggleText => Loc.T(IsExpanded ? "Hide servers" : "Show servers");

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ToggleText));

    partial void OnQuotaTextChanged(string? value)
    {
        OnPropertyChanged(nameof(HasQuota));
        OnPropertyChanged(nameof(Detail));
    }

    partial void OnCountChanged(int value)
    {
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(Detail));
    }

    public GroupTab(string id, string name, int count, bool isAll)
    {
        Id = id;
        Name = name;
        Count = count;
        IsAll = isAll;
    }
}
