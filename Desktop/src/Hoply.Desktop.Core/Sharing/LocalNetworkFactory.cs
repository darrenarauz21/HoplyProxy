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

    /// <summary>Nombre «Hoply-XXXX» y una contraseña de 12 caracteres sin letras que se confundan (0/O, 1/l).</summary>
    public static LocalNetworkCredentials GenerateCredentials()
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
        var suffix = System.Security.Cryptography.RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 4);
        var passphrase = System.Security.Cryptography.RandomNumberGenerator.GetString(alphabet, 12);
        return new LocalNetworkCredentials($"Hoply-{suffix}", passphrase);
    }
}
