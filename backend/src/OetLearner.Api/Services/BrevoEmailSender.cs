using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services;

public static class EmailTemplateKeys
{
    public const string EmailVerificationOtp = "email_verification_otp";
    public const string PasswordResetOtp = "password_reset_otp";
    public const string Welcome = "welcome";
    public const string PasswordChanged = "password_changed";
    public const string MfaEnabled = "mfa_enabled";
    public const string AdminInvite = "admin_invite";
    public const string SecurityAlert = "security_alert";
    public const string ReviewCompleted = "review_completed";
}

public sealed class BrevoEmailSender(
    HttpClient httpClient,
    IOptions<BrevoOptions> options,
    IRuntimeSettingsProvider runtimeSettings,
    IWebHostEnvironment environment,
    ILogger<BrevoEmailSender> logger) : IEmailReceiptSender
{
    private readonly IOptions<BrevoOptions> _options = options;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        => await SendWithReceiptAsync(message, cancellationToken);

    public async Task<EmailSendReceipt> SendWithReceiptAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var effective = await runtimeSettings.GetAsync(cancellationToken);
        var emailSettings = effective.Email;

        if (!emailSettings.BrevoEnabled)
        {
            if (environment.IsDevelopment())
            {
                logger.LogInformation(
                    "Brevo disabled for development. To={To} Subject={Subject} Body={Body}",
                    message.To,
                    message.Subject,
                    message.TextBody);
                return new EmailSendReceipt("brevo-disabled", null);
            }

            throw new InvalidOperationException("Brevo is disabled and the application is not running in Development.");
        }

        if (string.IsNullOrWhiteSpace(emailSettings.BrevoApiKey))
        {
            throw new InvalidOperationException("Brevo:ApiKey must be configured when Brevo is enabled.");
        }

        var lane = EmailLanes.Resolve(message);
        var (fromAddress, fromName) = EmailLanes.ResolveSender(emailSettings.ToSnapshot(), lane);
        if (!string.IsNullOrWhiteSpace(message.FromName)) fromName = message.FromName.Trim();
        if (string.IsNullOrWhiteSpace(fromAddress))
        {
            throw new InvalidOperationException("Brevo:FromEmail must be configured when Brevo is enabled.");
        }

        var request = new BrevoSendRequest
        {
            Sender = new BrevoSender(fromAddress, fromName),
            To = [new BrevoRecipient(message.To)],
            Subject = string.IsNullOrWhiteSpace(message.Subject) ? "OET with Dr Ahmed Hesham" : message.Subject,
            Tags = EmailLanes.TagsFor(lane, message),
            Headers = new Dictionary<string, string>
            {
                ["X-OET-Email-Lane"] = lane.ToString().ToLowerInvariant()
            }
        };

        if (!string.IsNullOrWhiteSpace(message.CorrelationId))
        {
            request.Headers!["X-Mailin-custom"] = message.CorrelationId.Trim();
        }

        if (message.Headers is { Count: > 0 })
        {
            foreach (var (name, value) in message.Headers)
            {
                request.Headers![name] = value;
            }
        }

        if (!string.IsNullOrWhiteSpace(message.ReplyTo))
        {
            request.ReplyTo = new BrevoSender(message.ReplyTo.Trim(), fromName);
        }

        if (message.TemplateKey is not null)
        {
            request.TemplateId = ResolveTemplateId(message.TemplateKey, emailSettings);
            request.Params = message.TemplateParameters?.ToDictionary(pair => pair.Key, pair => pair.Value) ?? new Dictionary<string, object?>();
        }
        else
        {
            request.TextContent = message.TextBody;
            request.HtmlContent = message.HtmlBody;
        }

        if (message.Attachments is { Count: > 0 })
        {
            request.Attachment = message.Attachments
                .Select(attachment => new BrevoAttachment(
                    Name: attachment.FileName,
                    Content: Convert.ToBase64String(attachment.Content)))
                .ToArray();
        }

        using var outbound = new HttpRequestMessage(HttpMethod.Post, "/smtp/email")
        {
            Content = JsonContent.Create(request)
        };
        outbound.Headers.Add("api-key", emailSettings.BrevoApiKey);
        outbound.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await httpClient.SendAsync(outbound, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var payload = await response.Content.ReadAsStringAsync(cancellationToken);
            logger.LogError("Brevo send failed. Status={StatusCode} Response={Response}", (int)response.StatusCode, payload);
            throw new InvalidOperationException($"Brevo email send failed with status {(int)response.StatusCode}.");
        }

        return new EmailSendReceipt("brevo", await ReadMessageIdAsync(response, cancellationToken));
    }

    /// <summary>
    /// Brevo answers a transactional send with <c>{"messageId":"&lt;...@smtp-relay.mailin.fr&gt;"}</c>. A body that cannot be
    /// read never fails a send that Brevo already accepted: the receipt simply carries no id.
    /// </summary>
    private async Task<string?> ReadMessageIdAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<BrevoSendResponse>(cancellationToken: cancellationToken);
            return EmailSendReceipt.NormalizeMessageId(body?.MessageId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Brevo accepted a send but its response body could not be read.");
            return null;
        }
    }

    private static int ResolveTemplateId(string templateKey, EmailSettings emailSettings)
        => templateKey switch
        {
            EmailTemplateKeys.EmailVerificationOtp => emailSettings.BrevoEmailVerificationTemplateId ?? throw new InvalidOperationException("Brevo:EmailVerificationTemplateId must be configured."),
            EmailTemplateKeys.PasswordResetOtp => emailSettings.BrevoPasswordResetTemplateId ?? throw new InvalidOperationException("Brevo:PasswordResetTemplateId must be configured."),
            EmailTemplateKeys.Welcome => emailSettings.BrevoWelcomeTemplateId ?? throw new InvalidOperationException("Brevo:WelcomeTemplateId must be configured."),
            EmailTemplateKeys.PasswordChanged => emailSettings.BrevoPasswordChangedTemplateId ?? throw new InvalidOperationException("Brevo:PasswordChangedTemplateId must be configured."),
            EmailTemplateKeys.MfaEnabled => emailSettings.BrevoMfaEnabledTemplateId ?? throw new InvalidOperationException("Brevo:MfaEnabledTemplateId must be configured."),
            EmailTemplateKeys.AdminInvite => emailSettings.BrevoAdminInviteTemplateId ?? throw new InvalidOperationException("Brevo:AdminInviteTemplateId must be configured."),
            EmailTemplateKeys.SecurityAlert => emailSettings.BrevoSecurityAlertTemplateId ?? throw new InvalidOperationException("Brevo:SecurityAlertTemplateId must be configured."),
            EmailTemplateKeys.ReviewCompleted => emailSettings.BrevoReviewCompletedTemplateId ?? throw new InvalidOperationException("Brevo:ReviewCompletedTemplateId must be configured."),
            _ => throw new InvalidOperationException($"Unsupported Brevo template key '{templateKey}'.")
        };

    private sealed record BrevoSendRequest
    {
        public BrevoSender Sender { get; init; } = default!;
        public IReadOnlyCollection<BrevoRecipient> To { get; init; } = [];
        public string Subject { get; init; } = string.Empty;
        public string? TextContent { get; set; }
        public string? HtmlContent { get; set; }
        public int? TemplateId { get; set; }
        public Dictionary<string, object?>? Params { get; set; }
        public IReadOnlyCollection<BrevoAttachment>? Attachment { get; set; }
        public IReadOnlyCollection<string>? Tags { get; set; }
        public Dictionary<string, string>? Headers { get; set; }
        public BrevoSender? ReplyTo { get; set; }
    }

    private sealed record BrevoSendResponse(
        [property: System.Text.Json.Serialization.JsonPropertyName("messageId")] string? MessageId);

    private sealed record BrevoSender(string Email, string Name);

    private sealed record BrevoRecipient(string Email);

    private sealed record BrevoAttachment(string Name, string Content);
}
