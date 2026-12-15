namespace Hoply.Desktop.Core.Android;

/// <summary>Un Android visto por el servidor adb.</summary>
/// <param name="Serial">Número de serie, o ip:puerto con la depuración inalámbrica.</param>
/// <param name="State">Estado tal como lo da adb: device, unauthorized, offline…</param>
public sealed record AdbDevice(string Serial, string State)
{
    /// <summary>Listo para abrir conexiones.</summary>
    public bool IsReady => State == "device";

    /// <summary>Falta aceptar la huella de esta laptop en el teléfono.</summary>
    public bool IsUnauthorized => State == "unauthorized";
}

public interface IAdbClient
{
    /// <summary>Lanza <see cref="AdbException"/> con <see cref="AdbError.ServiceUnavailable"/> si no hay adb.</summary>
    Task<IReadOnlyList<AdbDevice>> ListDevicesAsync(CancellationToken cancellationToken);

    /// <summary>Abre un túnel TCP hasta un puerto del Android. El flujo devuelto es del llamador.</summary>
    Task<Stream> ConnectAsync(string serial, ushort devicePort, CancellationToken cancellationToken);
}
