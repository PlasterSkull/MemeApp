// Isolated development only; never use this for production accounts or files.
var root = Environment.GetEnvironmentVariable("MEMEAPP_ASPIRE_TEST_ROOT");
if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
    throw new InvalidOperationException("Set MEMEAPP_ASPIRE_TEST_ROOT to an absolute, dedicated disposable directory.");

var builder = DistributedApplication.CreateBuilder(args);
builder.AddDotnetProject("disposable-local-server", "../MemeApp.Local.Server/MemeApp.Local.Server.csproj")
    .WithArgs("--tls-disposable-test-only", "--root", root);
builder.Build().Run();
