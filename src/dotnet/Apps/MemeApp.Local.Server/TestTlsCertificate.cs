using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

// Windows-only disposable development identity; not a production certificate manager.
static class TestTlsCertificate
{
    public static X509Certificate2 LoadOrCreate(string root)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The disposable TLS host currently requires Windows DPAPI.");
        var path = Path.Combine(root, "tls-test-key.dpapi");
        byte[] raw;
        if (File.Exists(path))
            raw = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        else
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=127.0.0.1", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(90));
            raw = certificate.Export(X509ContentType.Pfx);
            byte[] encrypted;
            try { encrypted = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser); }
            catch { CryptographicOperations.ZeroMemory(raw); throw; }
            var temp = Path.Combine(root, $".tls-{Guid.NewGuid():N}.tmp");
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(encrypted);
                    file.Flush(flushToDisk: true);
                }
                File.Move(temp, path);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encrypted);
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }
        try { return X509CertificateLoader.LoadPkcs12(raw, null); }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }
}
