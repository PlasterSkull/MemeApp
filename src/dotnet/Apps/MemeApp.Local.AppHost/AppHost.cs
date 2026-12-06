// Isolated development only; never use this for production accounts or files.
var root = Environment.GetEnvironmentVariable("MEMEAPP_ASPIRE_TEST_ROOT");
if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
    throw new InvalidOperationException("Set MEMEAPP_ASPIRE_TEST_ROOT to an absolute, dedicated disposable directory.");

var builder = DistributedApplication.CreateBuilder(args);
builder.AddProject<Projects.MemeApp_Local_Server>("disposable-local-server")
    .WithArgs("--tls-disposable-test-only", "--root", root);
builder.Build().Run();
