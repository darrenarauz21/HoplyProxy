using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Hoply.Desktop.Core.Android;

/// <summary>
/// Cliente del servidor adb (el mismo que usan Android Studio y scrcpy) en 127.0.0.1:5037. Cada petición usa su propio
/// socket; tras «host:transport» y «tcp:PUERTO» aceptados, ese socket queda como túnel directo al puerto del Android,
/// igual que hace «adb forward» por dentro, pero sin dejar reenvíos registrados en el servidor.
/// </summary>
public sealed class AdbClient : IAdbClient
{
    public const int DefaultPort = 5037;

    private readonly EndPoint _endpoint;
    private readonly IAdbServerStarter? _starter;

    public AdbClient(EndPoint endpoint, IAdbServerStarter? starter = null)
    {
        _endpoint = endpoint;
        _starter = starter;
    }

    public static AdbClient CreateDefault() =>
        new(new IPEndPoint(IPAddress.Loopback, DefaultPort), new AdbServerStarter(AdbLocator.CreateDefault()));

    public async Task<IReadOnlyList<AdbDevice>> ListDevicesAsync(CancellationToken cancellationToken)
    {
        await using var stream = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(stream, "host:devices", AdbError.ProtocolError, cancellationToken).ConfigureAwait(false);
        var payload = await ReadLengthPrefixedAsync(stream, cancellationToken).ConfigureAwait(false);
        return ParseDevices(payload);
    }

    public async Task<Stream> ConnectAsync(string serial, ushort devicePort, CancellationToken cancellationToken)
    {
        var stream = await OpenAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ExecuteAsync(stream, $"host:transport:{serial}", AdbError.DeviceNotFound, cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(
                stream, $"tcp:{devicePort.ToString(CultureInfo.InvariantCulture)}", AdbError.ConnectionRefused, cancellationToken)
                .ConfigureAwait(false);
            return stream;
        }
        catch
        {
            await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Interpreta la respuesta de «host:devices»: una línea «serie\testado» por dispositivo.</summary>
    internal static IReadOnlyList<AdbDevice> ParseDevices(string payload) => payload
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(line => line.Split('\t'))
        .Where(fields => fields.Length >= 2 && fields[0].Length > 0)
        .Select(fields => new AdbDevice(fields[0], fields[1]))
        .ToList();

    /// <summary>Petición del protocolo de adb: la longitud en cuatro cifras hexadecimales y el texto.</summary>
    internal static byte[] EncodeRequest(string request)
    {
        var body = Encoding.UTF8.GetBytes(request);
        if (body.Length > 0xFFFF)
        {
            throw new ArgumentException("Petición demasiado larga.", nameof(request));
        }
        return [.. Encoding.ASCII.GetBytes(body.Length.ToString("x4", CultureInfo.InvariantCulture)), .. body];
    }

    /// <summary>Traduce el texto de un «FAIL» al motivo que entiende la interfaz.</summary>
    internal static AdbError ClassifyFailure(string message, AdbError fallback)
    {
        if (message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
        {
            return AdbError.Unauthorized;
        }
        if (message.Contains("not found", StringComparison.OrdinalIgnoreCase)
            || message.Contains("no devices", StringComparison.OrdinalIgnoreCase)
            || message.Contains("offline", StringComparison.OrdinalIgnoreCase))
        {
            return AdbError.DeviceNotFound;
        }
        return fallback;
    }

    private async Task<NetworkStream> OpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await ConnectSocketAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException exception)
        {
            if (_starter is null || !await _starter.TryStartAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new AdbException(AdbError.ServiceUnavailable, innerException: exception);
            }
        }

        try
        {
            return await ConnectSocketAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException exception)
        {
            throw new AdbException(AdbError.ServiceUnavailable, innerException: exception);
        }
    }

    private async Task<NetworkStream> ConnectSocketAsync(CancellationToken cancellationToken)
    {
        var socket = new Socket(_endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(_endpoint, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task ExecuteAsync(Stream stream, string request, AdbError failure, CancellationToken cancellationToken)
    {
        try
        {
            await stream.WriteAsync(EncodeRequest(request), cancellationToken).ConfigureAwait(false);
            var status = new byte[4];
            await stream.ReadExactlyAsync(status, cancellationToken).ConfigureAwait(false);
            switch (Encoding.ASCII.GetString(status))
            {
                case "OKAY":
                    return;
                case "FAIL":
                    var message = await ReadLengthPrefixedAsync(stream, cancellationToken).ConfigureAwait(false);
                    throw new AdbException(ClassifyFailure(message, failure), message);
                default:
                    throw new AdbException(AdbError.ProtocolError);
            }
        }
        catch (Exception exception) when (exception is IOException or EndOfStreamException or SocketException)
        {
            // El servidor corta sin «FAIL» cuando el teléfono se desconecta en mitad de la petición.
            throw new AdbException(failure == AdbError.ProtocolError ? AdbError.ServiceUnavailable : failure, innerException: exception);
        }
    }

    private static async Task<string> ReadLengthPrefixedAsync(Stream stream, CancellationToken cancellationToken)
    {
        var lengthBytes = new byte[4];
        await stream.ReadExactlyAsync(lengthBytes, cancellationToken).ConfigureAwait(false);
        if (!int.TryParse(Encoding.ASCII.GetString(lengthBytes), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var length))
        {
            throw new AdbException(AdbError.ProtocolError);
        }
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(body);
    }
}
