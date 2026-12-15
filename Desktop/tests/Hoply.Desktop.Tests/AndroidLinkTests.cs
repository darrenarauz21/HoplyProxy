using System.Net;
using System.Net.Sockets;
using System.Text;
using Hoply.Desktop.Core.Android;
using Hoply.Desktop.Core.Discovery;

namespace Hoply.Desktop.Tests;

/// <summary>Habla con un servidor adb simulado y con un Android simulado por anclaje USB.</summary>
public sealed class AndroidLinkTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public void ParsesAdbDeviceList()
    {
        var devices = AdbClient.ParseDevices("R58M123ABC\tdevice\n192.168.1.30:5555\tunauthorized\n\nmalformada\n");

        Assert.Equal(2, devices.Count);
        Assert.True(devices[0].IsReady);
        Assert.Equal("R58M123ABC", devices[0].Serial);
        Assert.True(devices[1].IsUnauthorized);
    }

    [Fact]
    public void EncodesRequestsWithHexLength()
    {
        Assert.Equal("000chost:devices", Encoding.ASCII.GetString(AdbClient.EncodeRequest("host:devices")));
    }

    [Theory]
    [InlineData("device unauthorized.\nThis adb server's $ADB_VENDOR_KEYS is not set", AdbError.Unauthorized)]
    [InlineData("device 'R58M' not found", AdbError.DeviceNotFound)]
    [InlineData("device offline", AdbError.DeviceNotFound)]
    [InlineData("closed", AdbError.ConnectionRefused)]
    public void ClassifiesFailures(string message, AdbError expected)
    {
        Assert.Equal(expected, AdbClient.ClassifyFailure(message, AdbError.ConnectionRefused));
    }

    [Fact]
    public async Task ListsDevicesFromAdbServer()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var requests = ServeAsync(server, async (stream, token) =>
        {
            var request = await ReadRequestAsync(stream, token);
            await WriteAsync(stream, "OKAY" + Prefixed("R58M123ABC\tdevice\n"), token);
            return [request];
        }, timeout.Token);

        var client = new AdbClient(server.LocalEndpoint);
        var devices = await client.ListDevicesAsync(timeout.Token);

        Assert.Equal(["host:devices"], await requests);
        Assert.Equal("R58M123ABC", Assert.Single(devices).Serial);
    }

    [Fact]
    public async Task OpensTunnelToDevicePort()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var requests = ServeAsync(server, async (stream, token) =>
        {
            var transport = await ReadRequestAsync(stream, token);
            await WriteAsync(stream, "OKAY", token);
            var service = await ReadRequestAsync(stream, token);
            await WriteAsync(stream, "OKAY", token);
            // A partir de aquí el socket es el túnel: el «Android» devuelve lo que recibe.
            var buffer = new byte[4];
            await stream.ReadExactlyAsync(buffer, token);
            await stream.WriteAsync(buffer, token);
            return [transport, service];
        }, timeout.Token);

        var client = new AdbClient(server.LocalEndpoint);
        await using var tunnel = await client.ConnectAsync("R58M123ABC", 1080, timeout.Token);
        await tunnel.WriteAsync("hola"u8.ToArray(), timeout.Token);
        var echoed = new byte[4];
        await tunnel.ReadExactlyAsync(echoed, timeout.Token);

        Assert.Equal("hola", Encoding.ASCII.GetString(echoed));
        Assert.Equal(["host:transport:R58M123ABC", "tcp:1080"], await requests);
    }

    [Fact]
    public async Task ReportsUnauthorizedDevice()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        _ = ServeAsync(server, async (stream, token) =>
        {
            await ReadRequestAsync(stream, token);
            await WriteAsync(stream, "FAIL" + Prefixed("device unauthorized."), token);
            return [];
        }, timeout.Token);

        var client = new AdbClient(server.LocalEndpoint);
        var error = await Assert.ThrowsAsync<AdbException>(() => client.ConnectAsync("R58M", 1080, timeout.Token));

        Assert.Equal(AdbError.Unauthorized, error.Error);
    }

    [Fact]
    public async Task ReportsMissingAdbServer()
    {
        var client = new AdbClient(new IPEndPoint(IPAddress.Loopback, FreePort()));

        var error = await Assert.ThrowsAsync<AdbException>(() => client.ListDevicesAsync(CancellationToken.None));

        Assert.Equal(AdbError.ServiceUnavailable, error.Error);
    }

    [Theory]
    [InlineData("192.168.42.129", true)]
    [InlineData("10.27.5.1", true)]
    [InlineData("172.20.10.1", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("127.0.0.1", false)]
    public void OnlyProbesPrivateGateways(string address, bool expected)
    {
        Assert.Equal(expected, GatewayPhoneLocator.IsPrivateIPv4(IPAddress.Parse(address)));
    }

    [Fact]
    public void RecognizesHoplyPac()
    {
        Assert.True(GatewayPhoneLocator.LooksLikeHoplyPac(
            "HTTP/1.1 200 OK\r\nContent-Type: application/x-ns-proxy-autoconfig\r\n\r\nfunction FindProxyForURL(url, host) {}"));
        Assert.False(GatewayPhoneLocator.LooksLikeHoplyPac("HTTP/1.1 404 Not Found\r\n\r\nFindProxyForURL"));
        Assert.False(GatewayPhoneLocator.LooksLikeHoplyPac("HTTP/1.1 200 OK\r\n\r\n<html>router</html>"));
    }

    [Fact]
    public async Task TetherForwarderFindsPhoneAgainWhenAddressChanges()
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        using var phone = new TcpListener(IPAddress.Loopback, 0);
        phone.Start();
        _ = EchoOnceAsync(phone, timeout.Token);
        var phonePort = (ushort)((IPEndPoint)phone.LocalEndpoint).Port;

        // La dirección conocida ya no responde (el anclaje se reactivó con otra red): hay que buscarlo de nuevo.
        var locator = new FixedLocator(IPAddress.Loopback);
        var localPort = FreePort();
        await using var forwarder = new TetherPortForwarder(locator, IPAddress.Parse("127.0.0.2"), localPort, phonePort);
        forwarder.Start();

        using var laptop = new TcpClient();
        await laptop.ConnectAsync(IPAddress.Loopback, localPort, timeout.Token);
        var stream = laptop.GetStream();
        await stream.WriteAsync("hola"u8.ToArray(), timeout.Token);
        var echoed = new byte[4];
        await stream.ReadExactlyAsync(echoed, timeout.Token);

        Assert.Equal("hola", Encoding.ASCII.GetString(echoed));
        Assert.Equal(IPAddress.Loopback, forwarder.Phone);
    }

    private sealed class FixedLocator(IPAddress address) : IPhoneLocator
    {
        public Task<IPAddress?> FindAsync(ushort port, CancellationToken cancellationToken) => Task.FromResult<IPAddress?>(address);
    }

    private static async Task<string[]> ServeAsync(
        TcpListener listener, Func<NetworkStream, CancellationToken, Task<string[]>> handler, CancellationToken cancellationToken)
    {
        using var socket = await listener.AcceptTcpClientAsync(cancellationToken);
        return await handler(socket.GetStream(), cancellationToken);
    }

    private static async Task<string> ReadRequestAsync(Stream stream, CancellationToken cancellationToken)
    {
        var length = new byte[4];
        await stream.ReadExactlyAsync(length, cancellationToken);
        var body = new byte[Convert.ToInt32(Encoding.ASCII.GetString(length), 16)];
        await stream.ReadExactlyAsync(body, cancellationToken);
        return Encoding.UTF8.GetString(body);
    }

    private static string Prefixed(string value) => Encoding.UTF8.GetByteCount(value).ToString("x4") + value;

    private static Task WriteAsync(Stream stream, string value, CancellationToken cancellationToken) =>
        stream.WriteAsync(Encoding.UTF8.GetBytes(value), cancellationToken).AsTask();

    private static async Task EchoOnceAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        using var socket = await listener.AcceptTcpClientAsync(cancellationToken);
        var stream = socket.GetStream();
        await stream.CopyToAsync(stream, cancellationToken);
    }

    private static ushort FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return (ushort)((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
