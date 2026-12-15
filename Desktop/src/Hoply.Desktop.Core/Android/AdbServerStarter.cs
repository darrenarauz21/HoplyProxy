using System.ComponentModel;
using System.Diagnostics;

namespace Hoply.Desktop.Core.Android;

public interface IAdbServerStarter
{
    /// <summary>Arranca el servidor adb. Devuelve false si no hay adb o no arrancó.</summary>
    Task<bool> TryStartAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Ejecuta «adb start-server» cuando nadie escucha en el puerto de adb. Tras un intento fallido espera un rato antes de
/// volver a probar, porque la interfaz consulta los dispositivos cada pocos segundos.
/// </summary>
public sealed class AdbServerStarter : IAdbServerStarter
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(15);

    private readonly AdbLocator _locator;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _nextAttempt = DateTime.MinValue;

    public AdbServerStarter(AdbLocator locator)
    {
        _locator = locator;
    }

    public async Task<bool> TryStartAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (DateTime.UtcNow < _nextAttempt || _locator.Find() is not { } adb)
            {
                return false;
            }
            var started = await RunStartServerAsync(adb, cancellationToken).ConfigureAwait(false);
            if (!started)
            {
                _nextAttempt = DateTime.UtcNow + RetryDelay;
            }
            return started;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Sin redirigir la salida: el servidor que deja en marcha heredaría las tuberías y la lectura no terminaría nunca.
    /// </summary>
    private static async Task<bool> RunStartServerAsync(string adb, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(adb)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("start-server");

        Process? process;
        try
        {
            process = Process.Start(startInfo);
        }
        catch (Win32Exception)
        {
            return false;
        }
        if (process is null)
        {
            return false;
        }

        using (process)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(StartTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
            return process.ExitCode == 0;
        }
    }
}
