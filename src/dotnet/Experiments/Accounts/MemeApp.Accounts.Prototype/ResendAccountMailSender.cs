using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace MemeApp.Accounts;

// Links put credentials in the fragment so normal HTTP requests and access logs do not include them.
// The receiving UI must consume and clear the fragment before loading third-party resources.
public sealed class ResendAccountMailSender : IAccountMailSender
{
    private readonly HttpClient _client;
    private readonly ResendAccountMailOptions _options;

    public ResendAccountMailSender(HttpClient client, IOptions<ResendAccountMailOptions> options)
    {
        _client = client;
        var configured = options.Value;
        _options = new ResendAccountMailOptions
        {
            ApiKey = configured.ApiKey,
            From = configured.From,
            ConfirmationUrl = configured.ConfirmationUrl,
            PasswordResetUrl = configured.PasswordResetUrl,
        };
        if (string.IsNullOrWhiteSpace(_options.ApiKey) || _options.ApiKey.Any(char.IsWhiteSpace))
            throw new InvalidOperationException("Account mail API key is missing or invalid.");
        if (!MailAddress.TryCreate(_options.From, out _))
            throw new InvalidOperationException("Account mail sender address is invalid.");
        ValidateUrl(_options.ConfirmationUrl);
        ValidateUrl(_options.PasswordResetUrl);
    }

    public Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken)
        => Send(address, userId, token, _options.ConfirmationUrl, "Confirm your email", cancellationToken);

    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken)
        => Send(address, userId, token, _options.PasswordResetUrl, "Reset your password", cancellationToken);

    private async Task Send(string address, string userId, string token, string url, string subject, CancellationToken cancellationToken)
    {
        if (!MailAddress.TryCreate(address, out _) || string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token))
            throw new ArgumentException("Invalid account mail parameters.");
        var link = $"{url}#userId={Uri.EscapeDataString(userId)}&token={Uri.EscapeDataString(token)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        request.Content = JsonContent.Create(new { from = _options.From, to = new[] { address }, subject, text = $"{subject}:\n{link}\n\nIf you did not request this, ignore this message." });
        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Account mail provider rejected the request (HTTP {(int)response.StatusCode}).");
        }
        catch (HttpRequestException)
        {
            // Provider response and exception details can contain credentials or personal data.
            throw new InvalidOperationException("Account mail provider request failed.");
        }
    }

    private static void ValidateUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("Account mail links must be absolute HTTPS URLs without user info or fragments.");
    }
}
