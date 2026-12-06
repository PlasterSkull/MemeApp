using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

if (args.Length != 1 || !File.Exists(args[0]))
    throw new ArgumentException("Supply the absolute path to the built candidate server DLL.");
var server = Path.GetFullPath(args[0]);
var root = Path.Combine(Path.GetTempPath(), "memeapp-candidate-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var data = Path.Combine(root, "data");
    Directory.CreateDirectory(data);
    using var rsa = RSA.Create(2048);
    var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var san = new SubjectAlternativeNameBuilder();
    san.AddIpAddress(IPAddress.Loopback);
    request.CertificateExtensions.Add(san.Build());
    using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
    var pfx = Path.Combine(root, "synthetic.pfx");
    File.WriteAllBytes(pfx, cert.Export(X509ContentType.Pfx, "test-only"));
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();

    Process Start(string bind, string certificate, bool acknowledge = true, string? dataDirectory = null, string? protectionCertificate = null)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(server);
        if (acknowledge) start.ArgumentList.Add("--acknowledge-experimental-host");
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("MEMEAPP_CANDIDATE_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        start.Environment["MEMEAPP_CANDIDATE_DATA_DIR"] = dataDirectory ?? data;
        start.Environment["MEMEAPP_CANDIDATE_BIND_ADDRESS"] = bind;
        start.Environment["MEMEAPP_CANDIDATE_PORT"] = port.ToString();
        start.Environment["MEMEAPP_CANDIDATE_TLS_PFX"] = certificate;
        start.Environment["MEMEAPP_CANDIDATE_TLS_PASSWORD"] = "test-only";
        start.Environment["MEMEAPP_CANDIDATE_DATA_PROTECTION_PFX"] = protectionCertificate ?? pfx;
        start.Environment["MEMEAPP_CANDIDATE_DATA_PROTECTION_PASSWORD"] = "test-only";
        return Process.Start(start)!;
    }

    async Task MustFail(Process process)
    {
        using (process)
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            if (process.ExitCode == 0) throw new Exception("Invalid configuration unexpectedly succeeded.");
        }
    }

    await MustFail(Start("127.0.0.1", pfx, acknowledge: false));
    await MustFail(Start("0.0.0.0", pfx));
    await MustFail(Start("127.0.0.1", Path.Combine(root, "missing.pfx")));
    var occupied = Path.Combine(root, "occupied");
    Directory.CreateDirectory(occupied);
    File.WriteAllText(Path.Combine(occupied, "sentinel"), "unchanged");
    await MustFail(Start("127.0.0.1", pfx, dataDirectory: occupied));
    if (File.ReadAllText(Path.Combine(occupied, "sentinel")) != "unchanged" || Directory.GetFiles(occupied).Length != 1)
        throw new Exception("Nonempty unmarked directory was modified.");

    using var handler = new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (_, peer, _, _) =>
            peer is not null && peer.GetCertHash(HashAlgorithmName.SHA256).SequenceEqual(cert.GetCertHash(HashAlgorithmName.SHA256)),
    };
    using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(2) };
    async Task Exercise()
    {
        using var process = Start("127.0.0.1", pfx);
        try
        {
            var ready = false;
            for (var i = 0; i < 80 && !ready; i++)
            {
                if (process.HasExited)
                    throw new Exception("Host exited: " + await process.StandardError.ReadToEndAsync());
                try
                {
                    using var response = await client.GetAsync($"https://127.0.0.1:{port}/");
                    ready = true; // A 404 is expected; TLS itself is the assertion.
                }
                catch (HttpRequestException) { await Task.Delay(100); }
            }
            if (!ready) throw new Exception("HTTPS endpoint did not become ready.");
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
    }
    await Exercise();
    var keyFiles = Directory.GetFiles(Path.Combine(data, "keys"), "*.xml");
    if (keyFiles.Length != 1) throw new Exception("Expected a persisted key.");
    var keyBefore = File.ReadAllText(keyFiles[0]);
    if (!keyBefore.Contains("encryptedSecret", StringComparison.Ordinal))
        throw new Exception("Persisted key was not encrypted.");
    await Exercise();
    if (Directory.GetFiles(Path.Combine(data, "keys"), "*.xml").Length != 1 || File.ReadAllText(keyFiles[0]) != keyBefore)
        throw new Exception("Key ring did not persist across restart.");
    using var otherRsa = RSA.Create(2048);
    var otherRequest = new CertificateRequest("CN=other", otherRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    using var otherCert = otherRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
    var otherPfx = Path.Combine(root, "other-synthetic.pfx");
    File.WriteAllBytes(otherPfx, otherCert.Export(X509ContentType.Pfx, "test-only"));
    await MustFail(Start("127.0.0.1", pfx, protectionCertificate: otherPfx));
    Console.WriteLine("Candidate HTTPS, startup rejection and key persistence smoke checks passed.");
}
finally
{
    Directory.Delete(root, recursive: true);
}
