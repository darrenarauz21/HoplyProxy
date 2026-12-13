namespace Hoply.Desktop.Core.Sharing;

public static class LocalNetworkFactory
{
    public static ILocalNetwork CreateForCurrentPlatform()
    {
#if WINDOWS
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            return new WindowsLocalNetwork();
        }
#endif
        return new UnsupportedLocalNetwork();
    }

    /// <summary>Nombre de 1 a 32 caracteres y contraseña WPA2 de 8 a 63 caracteres ASCII imprimibles.</summary>
    public static bool IsValidSsid(string ssid) =>
        !string.IsNullOrWhiteSpace(ssid) && System.Text.Encoding.UTF8.GetByteCount(ssid) <= 32;

    public static bool IsValidPassphrase(string passphrase) =>
        passphrase.Length is >= 8 and <= 63 && passphrase.All(c => c is >= ' ' and <= '~');

    /// <summary>Nombre «Hoply-XXXX» y una contraseña de 12 caracteres sin letras que se confundan (0/O, 1/l).</summary>
    public static LocalNetworkCredentials GenerateCredentials()
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
        var suffix = System.Security.Cryptography.RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 4);
        var passphrase = System.Security.Cryptography.RandomNumberGenerator.GetString(alphabet, 12);
        return new LocalNetworkCredentials($"Hoply-{suffix}", passphrase);
    }
}
