using System.Globalization;
using System.Net;
using System.Windows.Input;
using System.Net.Sockets;
using Avalonia.Threading;
using Hoply.Desktop.Core.Android;
using Hoply.Desktop.Core.Connection;
using Hoply.Desktop.Core.Sharing;
using Hoply.Desktop.Core.Storage;
using Hoply.Desktop.Core.SystemProxy;
using Hoply.Desktop.Core.Usbmux;
using Hoply.Desktop.Localization;

namespace Hoply.Desktop.ViewModels;

/// <summary>La única pantalla: elegir cómo conectar, conectar y ver el estado.</summary>
public sealed class MainViewModel : ViewModelBase, IDisposable
{
    private enum DeviceAvailability
    {
        Unknown,
        Connected,
        AndroidConnected,
        AndroidUnauthorized,
        Missing,
        ServiceMissing,
    }

    private static readonly TimeSpan DevicePollInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CopiedFeedbackDuration = TimeSpan.FromSeconds(2);

    private readonly PhoneConnection _connection;
    private readonly IUsbmuxClient _usbmux;
    private readonly IAdbClient _adb;
    private readonly ISettingsStore _settingsStore;
    private readonly IDesktopShell _shell;
    private readonly GuestSharing _sharing;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly RelayCommand _selectUsbCommand;
    private readonly RelayCommand _selectWiFiCommand;
    private readonly AsyncRelayCommand _toggleConnectionCommand;
    private readonly AsyncRelayCommand _verifyCommand;
    private readonly AsyncRelayCommand _copyProxyAddressCommand;

    private ConnectionMode _mode;
    private string _wifiHost;
    private string _portText;
    private bool _configureSystemProxy;
    private bool _configureEnvironmentProxy;
    private bool _shareWithGuests;
    private LocalNetworkCredentials _guestCredentials;
    private string _guestSsid;
    private string _guestPassphrase;
    private bool _sharingFailed;
    private StatusKind _statusKind;
    private string _statusTitle = string.Empty;
    private string? _statusDetail;
    private DeviceAvailability _device = DeviceAvailability.Unknown;
    private string? _validationMessage;
    private bool _isTerminalCopied;
    private bool _isProxyAddressCopied;
    private ushort _savedPort;
    private bool _systemProxyApplied;
    private bool _environmentProxyApplied;
    private bool _started;

    public MainViewModel(
        PhoneConnection connection,
        GuestSharing sharing,
        IUsbmuxClient usbmux,
        IAdbClient adb,
        ISettingsStore settingsStore,
        IDesktopShell shell)
    {
        _connection = connection;
        _sharing = sharing;
        _usbmux = usbmux;
        _adb = adb;
        _settingsStore = settingsStore;
        _shell = shell;

        var settings = settingsStore.Load();
        _mode = settings.Mode;
        _wifiHost = settings.WiFiHost;
        _savedPort = settings.Port;
        _portText = settings.Port.ToString(CultureInfo.InvariantCulture);
        _configureSystemProxy = settings.ConfigureSystemProxy;
        _configureEnvironmentProxy = settings.ConfigureEnvironmentProxy;
        _shareWithGuests = settings.ShareWithGuests && sharing.IsSupported;
        // Manda la zona móvil que ya tiene Windows (los equipos ya la conocen). Lo guardado en Hoply solo se usa si Windows
        // no tiene ninguna, y solo si tampoco hay nada guardado se inventan unos.
        _guestCredentials = sharing.ReadSystemCredentials()
            ?? (string.IsNullOrEmpty(settings.GuestNetworkSsid) || settings.GuestNetworkPassphrase.Length < 8
                ? LocalNetworkFactory.GenerateCredentials()
                : new LocalNetworkCredentials(settings.GuestNetworkSsid, settings.GuestNetworkPassphrase));
        _guestSsid = _guestCredentials.Ssid;
        _guestPassphrase = _guestCredentials.Passphrase;

        _selectUsbCommand = new RelayCommand(() => Mode = ConnectionMode.Usb, () => CanEdit);
        _selectWiFiCommand = new RelayCommand(() => Mode = ConnectionMode.WiFi, () => CanEdit);
        _toggleConnectionCommand = new AsyncRelayCommand(ToggleConnectionAsync, () => !IsBusy);
        _verifyCommand = new AsyncRelayCommand(VerifyAsync, () => IsConnected);
        CopyTerminalCommand = new AsyncRelayCommand(CopyTerminalAsync);
        _copyProxyAddressCommand = new AsyncRelayCommand(CopyProxyAddressAsync, () => HasProxyAddress);
        OpenDocumentationCommand = new AsyncRelayCommand(() => _shell.OpenUrlAsync(AppLinks.Documentation));

        _connection.StateChanged += (_, _) => Dispatcher.UIThread.Post(OnConnectionStateChanged);
        _connection.ForwardingFailed += (_, exception) => Dispatcher.UIThread.Post(() => OnForwardingFailed(exception));
        _connection.HealthChanged += (_, health) => Dispatcher.UIThread.Post(() => _ = OnHealthChangedAsync(health));
        _sharing.Changed += (_, _) => Dispatcher.UIThread.Post(NotifySharingChanged);
        ShowIdleStatus();
    }

    public ICommand SelectUsbCommand => _selectUsbCommand;

    public ICommand SelectWiFiCommand => _selectWiFiCommand;

    public ICommand ToggleConnectionCommand => _toggleConnectionCommand;

    public ICommand VerifyCommand => _verifyCommand;

    public ICommand CopyTerminalCommand { get; }

    public ICommand CopyProxyAddressCommand => _copyProxyAddressCommand;

    public ICommand OpenDocumentationCommand { get; }

    public bool IsUsb => _mode == ConnectionMode.Usb;

    public bool IsWiFi => _mode == ConnectionMode.WiFi;

    public string WiFiHost
    {
        get => _wifiHost;
        set
        {
            if (SetProperty(ref _wifiHost, value))
            {
                ValidationMessage = null;
                NotifyProxyAddressChanged();
            }
        }
    }

    public string PortText
    {
        get => _portText;
        set
        {
            if (SetProperty(ref _portText, value))
            {
                ValidationMessage = null;
                NotifyProxyAddressChanged();
            }
        }
    }

    public bool ConfigureSystemProxy
    {
        get => _configureSystemProxy;
        set
        {
            if (SetProperty(ref _configureSystemProxy, value))
            {
                SaveSettings();
            }
        }
    }

    public bool IsSystemProxySupported => _connection.IsSystemProxySupported;

    public string SystemProxyHint => Localizer.Get(IsSystemProxySupported ? "systemProxy.hint" : "systemProxy.unsupported");

    public bool ConfigureEnvironmentProxy
    {
        get => _configureEnvironmentProxy;
        set
        {
            if (SetProperty(ref _configureEnvironmentProxy, value))
            {
                SaveSettings();
            }
        }
    }

    public bool IsEnvironmentProxySupported => _connection.IsEnvironmentProxySupported;

    public string EnvironmentProxyHint =>
        Localizer.Get(IsEnvironmentProxySupported ? "environmentProxy.hint" : "environmentProxy.unsupported");

    public bool CanEditEnvironmentProxy => CanEdit && IsEnvironmentProxySupported;

    public bool IsSharingSupported => _sharing.IsSupported;

    public bool ShareWithGuests
    {
        get => _shareWithGuests;
        set
        {
            if (!SetProperty(ref _shareWithGuests, value))
            {
                return;
            }
            SaveSettings();
            _ = ApplySharingAsync();
        }
    }

    public string SharingHint => Localizer.Get(IsSharingSupported ? "sharing.hint" : "sharing.unsupported");

    /// <summary>Nombre, contraseña y proxy visibles en cuanto se activa, para poder preparar los equipos antes.</summary>
    public bool ShowsSharingDetails => ShareWithGuests;

    /// <summary>Se puede cambiar mientras no hay conexión; se guarda solo cuando es válido.</summary>
    public string GuestSsid
    {
        get => _guestSsid;
        set
        {
            if (SetProperty(ref _guestSsid, value))
            {
                UpdateGuestCredentials();
            }
        }
    }

    public string GuestPassphrase
    {
        get => _guestPassphrase;
        set
        {
            if (SetProperty(ref _guestPassphrase, value))
            {
                UpdateGuestCredentials();
            }
        }
    }

    public string? GuestCredentialsError
    {
        get
        {
            if (!LocalNetworkFactory.IsValidSsid(_guestSsid.Trim()))
            {
                return Localizer.Get("sharing.invalidName");
            }
            return LocalNetworkFactory.IsValidPassphrase(_guestPassphrase) ? null : Localizer.Get("sharing.invalidPassword");
        }
    }

    public bool HasGuestCredentialsError => GuestCredentialsError is not null;

    public string SharingStatusText
    {
        get
        {
            if (_sharingFailed)
            {
                return Localizer.Get("sharing.failed");
            }
            if (!IsConnected)
            {
                return Localizer.Get("sharing.waiting");
            }
            return _sharing.GuestProxyEndPoint is { } endPoint
                ? Localizer.Format("sharing.proxy", endPoint) + Environment.NewLine
                    + Localizer.Format("sharing.guests", _sharing.ConnectedGuests)
                : Localizer.Get("sharing.starting");
        }
    }

    public bool IsConnected => _connection.State == ConnectionState.Connected;

    public bool IsBusy => _connection.State is ConnectionState.Connecting or ConnectionState.Disconnecting;

    public bool CanEdit => _connection.State == ConnectionState.Disconnected;

    public bool CanEditSystemProxy => CanEdit && IsSystemProxySupported;

    public string PrimaryActionText => Localizer.Get(_connection.State switch
    {
        ConnectionState.Connecting => "action.connecting",
        ConnectionState.Disconnecting => "action.disconnecting",
        ConnectionState.Connected => "action.disconnect",
        _ => "action.connect",
    });

    public string StatusTitle
    {
        get => _statusTitle;
        private set => SetProperty(ref _statusTitle, value);
    }

    public string? StatusDetail
    {
        get => _statusDetail;
        private set
        {
            if (SetProperty(ref _statusDetail, value))
            {
                OnPropertyChanged(nameof(HasStatusDetail));
            }
        }
    }

    public bool HasStatusDetail => !string.IsNullOrEmpty(StatusDetail);

    public bool IsStatusBusy => _statusKind == StatusKind.Busy;

    public bool IsStatusOk => _statusKind == StatusKind.Ok;

    public bool IsStatusWarning => _statusKind == StatusKind.Warning;

    public bool IsStatusError => _statusKind == StatusKind.Error;

    public bool ShowsPowerIcon => _statusKind == StatusKind.Idle;

    public bool ShowsLinkIcon => _statusKind is StatusKind.Busy or StatusKind.Ok;

    public bool ShowsAlertIcon => _statusKind is StatusKind.Warning or StatusKind.Error;

    public bool IsDeviceConnected => _device is DeviceAvailability.Connected or DeviceAvailability.AndroidConnected;

    public string DeviceStatusText => _device switch
    {
        DeviceAvailability.Connected => Localizer.Get("device.connected"),
        DeviceAvailability.AndroidConnected => Localizer.Get("device.androidConnected"),
        DeviceAvailability.AndroidUnauthorized => Localizer.Get("device.androidUnauthorized"),
        DeviceAvailability.Missing => Localizer.Get("device.missing"),
        DeviceAvailability.ServiceMissing => Localizer.Get(PlatformKey("failure.usbService")),
        _ => Localizer.Get("device.searching"),
    };

    public string? ValidationMessage
    {
        get => _validationMessage;
        private set
        {
            if (SetProperty(ref _validationMessage, value))
            {
                OnPropertyChanged(nameof(HasValidationMessage));
            }
        }
    }

    public bool HasValidationMessage => !string.IsNullOrEmpty(ValidationMessage);

    public string TerminalButtonText => Localizer.Get(_isTerminalCopied ? "terminal.copied" : "terminal.copy");

    /// <summary>host:puerto al que apuntan el proxy del sistema y la terminal; null si falta la IP del iPhone.</summary>
    public string? ProxyAddress => CurrentOptions() is { } options && ConnectionOptionsValidator.Validate(options).Count == 0
        ? options.ProxyAddress
        : null;

    public bool HasProxyAddress => ProxyAddress is not null;

    public string ProxyAddressText => ProxyAddress is { } address ? Localizer.Format("proxy.address", address) : string.Empty;

    public string ProxyAddressCopyText => Localizer.Get(_isProxyAddressCopied ? "terminal.copied" : "proxy.copy");

    private ConnectionMode Mode
    {
        get => _mode;
        set
        {
            if (!SetProperty(ref _mode, value))
            {
                return;
            }
            OnPropertiesChanged(nameof(IsUsb), nameof(IsWiFi));
            ValidationMessage = null;
            NotifyProxyAddressChanged();
            SaveSettings();
        }
    }

    /// <summary>Restaura un proxy que quedó cambiado y empieza a buscar el iPhone. Se llama al abrir la ventana.</summary>
    public async Task StartAsync()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        try
        {
            await _connection.RecoverPendingSystemProxyAsync(_lifetime.Token);
        }
        catch (SystemProxyException)
        {
            SetStatus(StatusKind.Warning, Localizer.Get("status.restoreFailed"), Localizer.Get("status.restoreFailed.detail"));
        }
        _ = PollDevicesAsync(_lifetime.Token);
        _ = PollGuestsAsync(_lifetime.Token);
    }

    /// <summary>Desconecta y deja el sistema como estaba. Se llama antes de cerrar la ventana.</summary>
    public async Task ShutdownAsync()
    {
        await _lifetime.CancelAsync();
        await _sharing.StopAsync();
        await _connection.DisconnectAsync();
    }

    public void Dispose() => _lifetime.Dispose();

    private async Task ToggleConnectionAsync()
    {
        if (IsConnected)
        {
            await DisconnectAsync();
            return;
        }

        var options = BuildValidatedOptions();
        if (options is null)
        {
            return;
        }
        SaveSettings();
        SetStatus(StatusKind.Busy, Localizer.Get("status.connecting"), null);

        try
        {
            var report = await _connection.ConnectAsync(options, _lifetime.Token);
            _systemProxyApplied = report.SystemProxyApplied;
            _environmentProxyApplied = report.EnvironmentProxyApplied;
            ShowConnectedStatus(report.PublicAddress);
            await ApplySharingAsync();
        }
        catch (ConnectionException exception)
        {
            SetStatus(StatusKind.Error, Localizer.Get("status.failed"), FailureMessage(exception.Failure, options.Port));
        }
        catch (OperationCanceledException)
        {
            ShowIdleStatus();
        }
    }

    private async Task DisconnectAsync()
    {
        await _sharing.StopAsync();
        NotifySharingChanged();
        var restored = await _connection.DisconnectAsync();
        if (restored)
        {
            ShowIdleStatus();
        }
        else
        {
            SetStatus(StatusKind.Warning, Localizer.Get("status.restoreFailed"), Localizer.Get("status.restoreFailed.detail"));
        }
    }

    /// <summary>Enciende o apaga la red propia según el interruptor y la conexión.</summary>
    private async Task ApplySharingAsync()
    {
        _sharingFailed = false;
        if (ShareWithGuests && IsConnected && _connection.ActiveOptions is { } options)
        {
            try
            {
                await _sharing.StartAsync(_guestCredentials, options.Host, options.Port);
            }
            catch (Exception exception) when (exception is LocalNetworkException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                _sharingFailed = true;
            }
        }
        else
        {
            await _sharing.StopAsync();
        }
        NotifySharingChanged();
    }

    private async Task PollGuestsAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(DevicePollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                if (_sharing.State == GuestSharingState.Running)
                {
                    OnPropertyChanged(nameof(SharingStatusText));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void UpdateGuestCredentials()
    {
        OnPropertiesChanged(nameof(GuestCredentialsError), nameof(HasGuestCredentialsError));
        if (GuestCredentialsError is null)
        {
            _guestCredentials = new LocalNetworkCredentials(_guestSsid.Trim(), _guestPassphrase);
            SaveSettings();
        }
    }

    private void NotifySharingChanged() =>
        OnPropertiesChanged(nameof(ShowsSharingDetails), nameof(SharingStatusText));

    private async Task VerifyAsync()
    {
        SetStatus(StatusKind.Busy, Localizer.Get("status.verifying"), null);
        try
        {
            ShowConnectedStatus(await _connection.VerifyAsync(_lifetime.Token));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task CopyTerminalAsync()
    {
        await _shell.CopyToClipboardAsync(TerminalProxyCommand.ForCurrentPlatform(CurrentOptions()));
        await ShowCopiedAsync(copied => _isTerminalCopied = copied, nameof(TerminalButtonText));
    }

    private async Task CopyProxyAddressAsync()
    {
        if (ProxyAddress is not { } address)
        {
            return;
        }
        await _shell.CopyToClipboardAsync(address);
        await ShowCopiedAsync(copied => _isProxyAddressCopied = copied, nameof(ProxyAddressCopyText));
    }

    private async Task ShowCopiedAsync(Action<bool> setCopied, string propertyName)
    {
        setCopied(true);
        OnPropertyChanged(propertyName);
        try
        {
            await Task.Delay(CopiedFeedbackDuration, _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
        }
        setCopied(false);
        OnPropertyChanged(propertyName);
    }

    /// <summary>
    /// La conexión activa o, si no hay, la que se haría con los datos de la ventana. Mientras el puerto escrito no es
    /// válido se usa el último guardado, nunca el de la documentación.
    /// </summary>
    private ConnectionOptions CurrentOptions() => _connection.ActiveOptions
        ?? ConnectionOptions.Create(_mode, WiFiHost, ValidPort() ?? _savedPort, configureSystemProxy: false);

    private void NotifyProxyAddressChanged()
    {
        OnPropertiesChanged(nameof(ProxyAddress), nameof(HasProxyAddress), nameof(ProxyAddressText));
        _copyProxyAddressCommand.NotifyCanExecuteChanged();
    }

    private async Task PollDevicesAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(DevicePollInterval);
        try
        {
            do
            {
                if (IsUsb && _connection.State == ConnectionState.Disconnected)
                {
                    await RefreshDeviceAsync(cancellationToken);
                }
            }
            while (await timer.WaitForNextTickAsync(cancellationToken));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RefreshDeviceAsync(CancellationToken cancellationToken)
    {
        DeviceAvailability availability;
        try
        {
            var devices = await _usbmux.ListDevicesAsync(cancellationToken);
            availability = devices.Any(device => device.IsUsb) ? DeviceAvailability.Connected : DeviceAvailability.Missing;
        }
        catch (UsbmuxException)
        {
            availability = DeviceAvailability.ServiceMissing;
        }
        if (availability != DeviceAvailability.Connected)
        {
            availability = await FindAndroidAsync(cancellationToken) ?? availability;
        }

        if (_device != availability)
        {
            _device = availability;
            OnPropertiesChanged(nameof(IsDeviceConnected), nameof(DeviceStatusText));
        }
    }

    /// <summary>Un Android con la depuración USB. El anclaje USB no se busca aquí: se detecta al conectar.</summary>
    private async Task<DeviceAvailability?> FindAndroidAsync(CancellationToken cancellationToken)
    {
        try
        {
            var devices = await _adb.ListDevicesAsync(cancellationToken);
            if (devices.Any(device => device.IsReady))
            {
                return DeviceAvailability.AndroidConnected;
            }
            return devices.Any(device => device.IsUnauthorized) ? DeviceAvailability.AndroidUnauthorized : null;
        }
        catch (AdbException)
        {
            return null;
        }
    }

    private ConnectionOptions? BuildValidatedOptions()
    {
        var options = ConnectionOptions.Create(
            _mode,
            WiFiHost,
            ParsePort() ?? (ushort)0,
            ConfigureSystemProxy && IsSystemProxySupported,
            ConfigureEnvironmentProxy && IsEnvironmentProxySupported);
        var issues = ConnectionOptionsValidator.Validate(options);
        if (issues.Count == 0)
        {
            ValidationMessage = null;
            return options;
        }
        ValidationMessage = string.Join(Environment.NewLine, issues.Select(issue => Localizer.Get(issue switch
        {
            ConnectionIssue.InvalidHost => "validation.host",
            _ => "validation.port",
        })));
        return null;
    }

    private ushort? ParsePort() =>
        ushort.TryParse(PortText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port) ? port : null;

    private ushort? ValidPort() => ParsePort() is { } port && port >= ConnectionOptions.MinimumPort ? port : null;

    private void SaveSettings()
    {
        // Un puerto a medio escribir no reemplaza al guardado.
        _savedPort = ValidPort() ?? _savedPort;
        _settingsStore.Save(new DesktopSettings
        {
            Mode = _mode,
            WiFiHost = WiFiHost.Trim(),
            Port = _savedPort,
            ConfigureSystemProxy = ConfigureSystemProxy,
            ConfigureEnvironmentProxy = ConfigureEnvironmentProxy,
            ShareWithGuests = ShareWithGuests,
            GuestNetworkSsid = _guestCredentials.Ssid,
            GuestNetworkPassphrase = _guestCredentials.Passphrase,
        });
    }

    private void OnConnectionStateChanged()
    {
        OnPropertiesChanged(
            nameof(IsConnected), nameof(IsBusy), nameof(CanEdit), nameof(CanEditSystemProxy), nameof(CanEditEnvironmentProxy),
            nameof(PrimaryActionText));
        NotifyProxyAddressChanged();
        NotifySharingChanged();
        _selectUsbCommand.NotifyCanExecuteChanged();
        _selectWiFiCommand.NotifyCanExecuteChanged();
        _toggleConnectionCommand.NotifyCanExecuteChanged();
        _verifyCommand.NotifyCanExecuteChanged();
    }

    private void OnForwardingFailed(Exception exception)
    {
        if (!IsConnected)
        {
            return;
        }
        var detailKey = exception switch
        {
            UsbmuxException { Error: UsbmuxError.DeviceNotFound } => "forward.deviceMissing",
            UsbmuxException { Error: UsbmuxError.ConnectionRefused } => "forward.refused",
            UsbmuxException { Error: UsbmuxError.ServiceUnavailable } => PlatformKey("failure.usbService"),
            AdbException { Error: AdbError.DeviceNotFound or AdbError.ServiceUnavailable } => "forward.deviceMissing",
            AdbException { Error: AdbError.Unauthorized } => "failure.androidUnauthorized",
            AdbException { Error: AdbError.ConnectionRefused } => "forward.refused",
            SocketException => "forward.tetherMissing",
            _ => "forward.other",
        };
        SetStatus(StatusKind.Warning, Localizer.Get("status.phoneUnreachable"), Localizer.Get(detailKey));
    }

    /// <summary>
    /// El monitor perdió o recuperó el iPhone. Mientras no responde se sigue intentando solo; al volver se reactiva el
    /// proxy del sistema y se muestra de nuevo la IP pública.
    /// </summary>
    private async Task OnHealthChangedAsync(ConnectionHealth health)
    {
        if (!IsConnected)
        {
            return;
        }
        if (health == ConnectionHealth.Unreachable)
        {
            SetStatus(StatusKind.Busy, Localizer.Get("status.reconnecting"), Localizer.Get("status.reconnecting.detail"));
            return;
        }

        SetStatus(StatusKind.Busy, Localizer.Get("status.verifying"), null);
        try
        {
            var publicAddress = await _connection.RefreshAfterRecoveryAsync(_lifetime.Token);
            if (IsConnected && _connection.Health == ConnectionHealth.Healthy)
            {
                ShowConnectedStatus(publicAddress);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ShowIdleStatus() =>
        SetStatus(StatusKind.Idle, Localizer.Get("status.disconnected"), Localizer.Get("status.disconnected.detail"));

    private void ShowConnectedStatus(IPAddress? publicAddress)
    {
        if (publicAddress is null)
        {
            SetStatus(StatusKind.Warning, Localizer.Get("status.unverified"), Localizer.Get("status.unverified.detail"));
            return;
        }
        var detail = Localizer.Format("status.connected.detail", publicAddress);
        if (_systemProxyApplied)
        {
            detail += Environment.NewLine + Localizer.Get("status.systemProxyOn");
        }
        if (_environmentProxyApplied)
        {
            detail += Environment.NewLine + Localizer.Get("status.environmentProxyOn");
        }
        SetStatus(StatusKind.Ok, Localizer.Get("status.connected"), detail);
    }

    private void SetStatus(StatusKind kind, string title, string? detail)
    {
        _statusKind = kind;
        StatusTitle = title;
        StatusDetail = detail;
        OnPropertiesChanged(
            nameof(IsStatusBusy), nameof(IsStatusOk), nameof(IsStatusWarning), nameof(IsStatusError),
            nameof(ShowsPowerIcon), nameof(ShowsLinkIcon), nameof(ShowsAlertIcon));
    }

    private static string FailureMessage(ConnectionFailure failure, ushort port) => failure switch
    {
        ConnectionFailure.UsbServiceUnavailable => Localizer.Get(PlatformKey("failure.usbService")),
        ConnectionFailure.DeviceNotFound => Localizer.Get("failure.deviceNotFound"),
        ConnectionFailure.AndroidUnauthorized => Localizer.Get("failure.androidUnauthorized"),
        ConnectionFailure.PhoneNotFoundOnNetwork => Localizer.Get("failure.phoneNotOnNetwork"),
        ConnectionFailure.PortInUse => Localizer.Format("failure.portInUse", port),
        ConnectionFailure.SystemProxyFailed => Localizer.Get("failure.systemProxy"),
        ConnectionFailure.EnvironmentProxyFailed => Localizer.Get("failure.environmentProxy"),
        _ => Localizer.Get("failure.invalidOptions"),
    };

    private static string PlatformKey(string prefix)
    {
        if (OperatingSystem.IsWindows())
        {
            return prefix + ".windows";
        }
        return prefix + (OperatingSystem.IsMacOS() ? ".macos" : ".linux");
    }
}
