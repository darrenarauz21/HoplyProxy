using Hoply.Desktop.Core.Forwarding;

namespace Hoply.Desktop.Core.Usbmux;

/// <summary>
/// Reenvía un puerto local de la laptop al mismo puerto del iPhone por el cable, como «ios forward» o «iproxy».
/// Busca el iPhone en cada conexión, así que sigue funcionando si se desconecta y vuelve a conectar el cable.
/// </summary>
public sealed class UsbPortForwarder : LocalPortForwarder
{
    private readonly IUsbmuxClient _usbmux;
    private readonly ushort _devicePort;

    public UsbPortForwarder(IUsbmuxClient usbmux, ushort localPort, ushort devicePort)
        : base(localPort)
    {
        _usbmux = usbmux;
        _devicePort = devicePort;
    }

    protected override async Task<Stream> OpenRemoteAsync(CancellationToken cancellationToken)
    {
        var devices = await _usbmux.ListDevicesAsync(cancellationToken).ConfigureAwait(false);
        var device = devices.FirstOrDefault(device => device.IsUsb) ?? throw new UsbmuxException(UsbmuxError.DeviceNotFound);
        return await _usbmux.ConnectAsync(device.Id, _devicePort, cancellationToken).ConfigureAwait(false);
    }

    protected override bool IsReportableFailure(Exception exception) => exception is UsbmuxException;
}
