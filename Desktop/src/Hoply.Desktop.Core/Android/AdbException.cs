namespace Hoply.Desktop.Core.Android;

public enum AdbError
{
    /// <summary>No hay un servidor adb en marcha ni un adb instalado con el que arrancarlo.</summary>
    ServiceUnavailable,
    /// <summary>La respuesta no tiene el formato esperado.</summary>
    ProtocolError,
    /// <summary>No hay un Android con la depuración USB lista, o se desconectó.</summary>
    DeviceNotFound,
    /// <summary>El Android está conectado pero falta aceptar «¿Permitir depuración USB?».</summary>
    Unauthorized,
    /// <summary>El Android no acepta conexiones en ese puerto: el proxy no está iniciado.</summary>
    ConnectionRefused,
}

public sealed class AdbException : Exception
{
    public AdbException(AdbError error, string? detail = null, Exception? innerException = null)
        : base(detail is null ? error.ToString() : $"{error}: {detail}", innerException)
    {
        Error = error;
    }

    public AdbError Error { get; }
}
