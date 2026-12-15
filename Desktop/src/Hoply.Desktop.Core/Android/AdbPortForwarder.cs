using Hoply.Desktop.Core.Forwarding;

namespace Hoply.Desktop.Core.Android;

/// <summary>
/// Reenvía un puerto local al mismo puerto del Android por el cable, a través del servidor adb. Busca el teléfono en cada
/// conexión, así que sigue funcionando si se desconecta y vuelve a conectar el cable.
/// </summary>
public sealed class AdbPortForwarder : LocalPortForwarder
{
    private readonly IAdbClient _adb;
    private readonly ushort _devicePort;

    public AdbPortForwarder(IAdbClient adb, ushort localPort, ushort devicePort)
        : base(localPort)
    {
        _adb = adb;
        _devicePort = devicePort;
    }

    protected override async Task<Stream> OpenRemoteAsync(CancellationToken cancellationToken)
    {
        var devices = await _adb.ListDevicesAsync(cancellationToken).ConfigureAwait(false);
        var device = devices.FirstOrDefault(device => device.IsReady)
            ?? throw new AdbException(devices.Any(device => device.IsUnauthorized) ? AdbError.Unauthorized : AdbError.DeviceNotFound);
        return await _adb.ConnectAsync(device.Serial, _devicePort, cancellationToken).ConfigureAwait(false);
    }

    protected override bool IsReportableFailure(Exception exception) => exception is AdbException;
}
