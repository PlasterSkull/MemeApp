using System.Net;
using System.Text.Json;
using MemeApp.Accounts;
using Microsoft.Extensions.Options;

var handler = new FakeHandler();
var options = Options.Create(new ResendAccountMailOptions
{
    ApiKey = "test-key",
    From = "sender@example.test",
    ConfirmationUrl = "https://example.test/confirm",
    PasswordResetUrl = "https://example.test/reset",
});
var sender = new ResendAccountMailSender(new HttpClient(handler), options);
await sender.SendConfirmation("recipient@example.test", "id +", "secret+/=", default);
Check(handler.Uri == "https://api.resend.com/emails", "provider URI");
Check(handler.Authorization == "Bearer test-key", "authorization");
using (var json = JsonDocument.Parse(handler.Body!))
{
    var text = json.RootElement.GetProperty("text").GetString()!;
    Check(text.Contains("https://example.test/confirm#userId=id%20%2B&token=secret%2B%2F%3D"), "escaped link");
    Check(json.RootElement.GetProperty("to")[0].GetString() == "recipient@example.test", "recipient");
}
await sender.SendPasswordReset("recipient@example.test", "id", "token", default);
Check(handler.Body!.Contains("https://example.test/reset#"), "reset endpoint");
handler.Status = HttpStatusCode.BadRequest;
try
{
    await sender.SendConfirmation("recipient@example.test", "id", "secret", default);
    throw new Exception("Expected provider failure");
}
catch (InvalidOperationException ex)
{
    Check(!ex.ToString().Contains("secret") && !ex.ToString().Contains("recipient"), "sanitized error");
}
options.Value.ConfirmationUrl = "http://example.test/confirm";
try
{
    _ = new ResendAccountMailSender(new HttpClient(handler), options);
    throw new Exception("Expected invalid configuration");
}
catch (InvalidOperationException) { }
Console.WriteLine("Account mail smoke tests passed.");

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

sealed class FakeHandler : HttpMessageHandler
{
    public string? Uri { get; private set; }
    public string? Authorization { get; private set; }
    public string? Body { get; private set; }
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Uri = request.RequestUri!.ToString();
        Authorization = request.Headers.Authorization?.ToString();
        Body = await request.Content!.ReadAsStringAsync(cancellationToken);
        return new HttpResponseMessage(Status) { Content = new StringContent("provider secret response") };
    }
}
