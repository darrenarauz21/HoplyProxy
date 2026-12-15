namespace Hoply.Desktop.Core.Android;

/// <summary>
/// Busca un adb ya instalado: junto a la app, en el SDK de Android (Android Studio), en las platform-tools sueltas de
/// Google o en el PATH. Hoply no lo descarga: la laptop puede no tener internet hasta conectarse al teléfono.
/// </summary>
public sealed class AdbLocator
{
    private readonly IReadOnlyList<string> _candidateDirectories;
    private readonly Func<string, bool> _fileExists;

    internal AdbLocator(IReadOnlyList<string> candidateDirectories, Func<string, bool> fileExists)
    {
        _candidateDirectories = candidateDirectories;
        _fileExists = fileExists;
    }

    public static string ExecutableName => OperatingSystem.IsWindows() ? "adb.exe" : "adb";

    public static AdbLocator CreateDefault() => new(DefaultDirectories(), File.Exists);

    /// <summary>Ruta completa de adb, o null si no hay ninguno.</summary>
    public string? Find() => _candidateDirectories
        .Select(directory => Path.Combine(directory, ExecutableName))
        .FirstOrDefault(_fileExists);

    private static List<string> DefaultDirectories()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var directories = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "platform-tools"),
            AppContext.BaseDirectory,
        };
        foreach (var variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
        {
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } sdk)
            {
                directories.Add(Path.Combine(sdk, "platform-tools"));
            }
        }
        if (OperatingSystem.IsWindows())
        {
            directories.Add(Path.Combine(localData, "Android", "Sdk", "platform-tools"));
            directories.Add(Path.Combine(home, "platform-tools"));
            directories.Add(@"C:\platform-tools");
            directories.Add(@"C:\adb");
        }
        else if (OperatingSystem.IsMacOS())
        {
            directories.Add(Path.Combine(home, "Library", "Android", "sdk", "platform-tools"));
            directories.Add("/opt/homebrew/bin");
            directories.Add("/usr/local/bin");
        }
        else
        {
            directories.Add(Path.Combine(home, "Android", "Sdk", "platform-tools"));
            directories.Add("/usr/bin");
        }
        directories.Add(Path.Combine(home, "Downloads", "platform-tools"));

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        directories.AddRange(path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        return directories;
    }
}
