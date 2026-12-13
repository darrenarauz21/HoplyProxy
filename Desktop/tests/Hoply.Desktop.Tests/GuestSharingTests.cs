using System.Net;
using System.Net.Sockets;
using Hoply.Desktop.Core.Sharing;

namespace Hoply.Desktop.Tests;

public sealed class GuestSharingTests
{
    private static readonly LocalNetworkCredentials Credentials = new("Hoply-TEST", "abcdefgh2345");

    [Fact]
    public void RelayRefusesToListenOnEveryInterface()
    {
        Assert.Throws<ArgumentException>(() => new GuestRelay(new IPEndPoint(IPAddress.Any, 0), "127.0.0.1", 1080));
    }

    [Fact]
    public async Task RelayForwardsBothWaysAndCountsGuests()
    {
        using var echo = EchoServer.Start(out var echoPort);
        await using var relay = new GuestRelay(new IPEndPoint(IPAddress.Loopback, 0), "127.0.0.1", echoPort);
        relay.Start();

        using var guest = new TcpClient();
        await guest.ConnectAsync(relay.ListenEndPoint);
        var stream = guest.GetStream();
        await stream.WriteAsync("hola"u8.ToArray());
        var buffer = new byte[4];
        await stream.ReadExactlyAsync(buffer);

        Assert.Equal("hola"u8.ToArray(), buffer);
        Assert.Equal(1, relay.ConnectedGuests);
    }

    [Fact]
    public async Task StartsRelayOnTheNetworkAddressOnceItAppears()
    {
        var network = new FakeNetwork();
        await using var sharing = new GuestSharing(network, TimeSpan.FromHours(1));
        await sharing.StartAsync(Credentials, "127.0.0.1", 1080, guestPort: 0);

        await sharing.CheckOnceAsync();
        Assert.Equal(GuestSharingState.Starting, sharing.State);
        Assert.Null(sharing.GuestProxyEndPoint);

        network.Gateway = IPAddress.Loopback;
        await sharing.CheckOnceAsync();
        Assert.Equal(GuestSharingState.Running, sharing.State);
        Assert.Equal(IPAddress.Loopback, sharing.GuestProxyEndPoint!.Address);
    }

    [Fact]
    public async Task TurnsTheNetworkBackOnWhenTheSystemDropsIt()
    {
        var network = new FakeNetwork { Gateway = IPAddress.Loopback };
        await using var sharing = new GuestSharing(network, TimeSpan.FromHours(1));
        await sharing.StartAsync(Credentials, "127.0.0.1", 1080, guestPort: 0);
        await sharing.CheckOnceAsync();
        Assert.Equal(GuestSharingState.Running, sharing.State);

        network.Dropped = true;
        await sharing.CheckOnceAsync();

        Assert.Equal(2, network.TurnOnCount);
        Assert.Equal(GuestSharingState.Starting, sharing.State);
        Assert.Null(sharing.GuestProxyEndPoint);

        await sharing.CheckOnceAsync();
        Assert.Equal(GuestSharingState.Running, sharing.State);
    }

    [Fact]
    public async Task StopTurnsTheNetworkOff()
    {
        var network = new FakeNetwork { Gateway = IPAddress.Loopback };
        var sharing = new GuestSharing(network, TimeSpan.FromHours(1));
        await sharing.StartAsync(Credentials, "127.0.0.1", 1080, guestPort: 0);
        await sharing.CheckOnceAsync();

        await sharing.StopAsync();

        Assert.False(network.IsOn);
        Assert.Equal(GuestSharingState.Off, sharing.State);
        await sharing.DisposeAsync();
    }

    [Fact]
    public void GeneratedCredentialsAreReadable()
    {
        var credentials = LocalNetworkFactory.GenerateCredentials();

        Assert.Matches("^Hoply-[A-Z2-9]{4}$", credentials.Ssid);
        Assert.Equal(12, credentials.Passphrase.Length);
        Assert.DoesNotContain(credentials.Passphrase, c => "01lio".Contains(c));
    }

    [Theory]
    [InlineData("Casa", "clave1234", true)]
    [InlineData("", "clave1234", false)]
    [InlineData("Casa", "corta", false)]
    [InlineData("Casa", "contraseña1", false)]
    [InlineData("UnNombreDeRedDemasiadoLargoParaWiFi", "clave1234", false)]
    public void ValidatesCustomCredentials(string ssid, string passphrase, bool valid)
    {
        Assert.Equal(valid, LocalNetworkFactory.IsValidSsid(ssid) && LocalNetworkFactory.IsValidPassphrase(passphrase));
    }

    private sealed class FakeNetwork : ILocalNetwork
    {
        public IPAddress? Gateway { get; set; }

        public bool Dropped { get; set; }

        public bool IsOn { get; private set; }

        public int TurnOnCount { get; private set; }

        public bool IsSupported => true;

        public bool NeedsRestart => IsOn && Dropped;

        public Task TurnOnAsync(LocalNetworkCredentials credentials)
        {
            IsOn = true;
            Dropped = false;
            TurnOnCount++;
            return Task.CompletedTask;
        }

        public Task TurnOffAsync()
        {
            IsOn = false;
            return Task.CompletedTask;
        }

        public IPAddress? FindGatewayAddress() => IsOn && !Dropped ? Gateway : null;

        public LocalNetworkCredentials? ReadSystemCredentials() => null;

        public void Dispose()
        {
        }
    }

    private sealed class EchoServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop = new();

        private EchoServer(TcpListener listener)
        {
            _listener = listener;
            _ = LoopAsync();
        }

        public static EchoServer Start(out ushort port)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
            return new EchoServer(listener);
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            _stop.Dispose();
        }

        private async Task LoopAsync()
        {
            try
            {
                while (true)
                {
                    var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    _ = Task.Run(async () =>
                    {
                        using (client)
                        {
                            await client.GetStream().CopyToAsync(client.GetStream());
                        }
                    });
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
            {
            }
        }
    }
}
