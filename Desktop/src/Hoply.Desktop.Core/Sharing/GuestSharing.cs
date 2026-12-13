using System.Net;
using System.Net.Sockets;

namespace Hoply.Desktop.Core.Sharing;

public enum GuestSharingState
{
    Off,
    /// <summary>La red está pedida pero todavía no tiene dirección (arrancando o reiniciándose).</summary>
    Starting,
    Running,
}

/// <summary>
/// Comparte la conexión de Hoply con otros equipos: enciende la red Wi-Fi propia de la laptop y recibe a los invitados
/// en la dirección de la laptop dentro de esa red. Windows a veces apaga la red sin avisar; aquí se vigila y se vuelve a
/// encender, y el reenvío se mueve si cambia la dirección.
/// </summary>
public sealed class GuestSharing : IAsyncDisposable
{
    public const ushort DefaultGuestPort = 8080;

    private readonly ILocalNetwork _network;
    private readonly TimeSpan _checkInterval;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _supervision;
    private Task? _supervisor;
    private GuestRelay? _relay;
    private LocalNetworkCredentials? _credentials;
    private string _targetHost = string.Empty;
    private ushort _targetPort;
    private ushort _guestPort;

    public GuestSharing(ILocalNetwork network, TimeSpan? checkInterval = null)
    {
        _network = network;
        _checkInterval = checkInterval ?? TimeSpan.FromSeconds(3);
    }

    public bool IsSupported => _network.IsSupported;

    /// <summary>Nombre y contraseña de la zona que el usuario ya usa en el sistema, para que sus equipos la reconozcan.</summary>
    public LocalNetworkCredentials? ReadSystemCredentials() => _network.ReadSystemCredentials();

    public GuestSharingState State { get; private set; } = GuestSharingState.Off;

    public LocalNetworkCredentials? Credentials => _credentials;

    /// <summary>Dirección que los invitados ponen como proxy, o null mientras la red no está lista.</summary>
    public IPEndPoint? GuestProxyEndPoint => _relay?.ListenEndPoint;

    public int ConnectedGuests => _relay?.ConnectedGuests ?? 0;

    /// <summary>Cambió el estado o la dirección. Puede invocarse fuera del hilo de la interfaz.</summary>
    public event EventHandler? Changed;

    /// <summary>Enciende la red y empieza a recibir invitados, que se reenvían a <paramref name="targetHost"/>.</summary>
    public async Task StartAsync(LocalNetworkCredentials credentials, string targetHost, ushort targetPort, ushort guestPort = DefaultGuestPort)
    {
        await StopAsync().ConfigureAwait(false);
        _credentials = credentials;
        _targetHost = targetHost;
        _targetPort = targetPort;
        _guestPort = guestPort;

        await _network.TurnOnAsync(credentials).ConfigureAwait(false);
        SetState(GuestSharingState.Starting);

        var supervision = new CancellationTokenSource();
        _supervision = supervision;
        _supervisor = SuperviseAsync(supervision.Token);
    }

    public async Task StopAsync()
    {
        if (_supervision is { } supervision)
        {
            await supervision.CancelAsync().ConfigureAwait(false);
            try
            {
                if (_supervisor is not null)
                {
                    await _supervisor.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            supervision.Dispose();
            _supervision = null;
            _supervisor = null;
        }
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopRelayAsync().ConfigureAwait(false);
            await _network.TurnOffAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
        SetState(GuestSharingState.Off);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _network.Dispose();
        _gate.Dispose();
    }

    /// <summary>Una vuelta de vigilancia. Pública para las pruebas.</summary>
    internal async Task CheckOnceAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_credentials is null)
            {
                return;
            }
            if (_network.NeedsRestart)
            {
                await StopRelayAsync().ConfigureAwait(false);
                try
                {
                    await _network.TurnOnAsync(_credentials).ConfigureAwait(false);
                }
                catch (LocalNetworkException)
                {
                    // Se reintenta en la siguiente vuelta.
                }
                SetState(GuestSharingState.Starting);
                return;
            }

            var gateway = _network.FindGatewayAddress();
            if (gateway is null)
            {
                await StopRelayAsync().ConfigureAwait(false);
                SetState(GuestSharingState.Starting);
                return;
            }
            if (_relay is not null && _relay.ListenEndPoint.Address.Equals(gateway))
            {
                SetState(GuestSharingState.Running);
                return;
            }

            await StopRelayAsync().ConfigureAwait(false);
            var relay = new GuestRelay(new IPEndPoint(gateway, _guestPort), _targetHost, _targetPort);
            try
            {
                relay.Start();
                _relay = relay;
                SetState(GuestSharingState.Running, force: true);
            }
            catch (SocketException)
            {
                await relay.DisposeAsync().ConfigureAwait(false);
                SetState(GuestSharingState.Starting);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SuperviseAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await CheckOnceAsync().ConfigureAwait(false);
            await Task.Delay(_checkInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task StopRelayAsync()
    {
        if (_relay is { } relay)
        {
            _relay = null;
            await relay.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void SetState(GuestSharingState state, bool force = false)
    {
        if (State == state && !force)
        {
            return;
        }
        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
