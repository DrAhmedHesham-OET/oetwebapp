using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using System.Diagnostics;
using OetLearner.Api.Configuration;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services;

public sealed record EmailAttachment(
    string FileName,
    string ContentType,
    byte[] Content);

public sealed record EmailMessage(
    string To,
    string Subject,
    string TextBody,
    string? HtmlBody = null,
    string? TemplateKey = null,
    IReadOnlyDictionary<string, object?>? TemplateParameters = null,
    IReadOnlyCollection<EmailAttachment>? Attachments = null,
    EmailLane? Lane = null,
    string? Category = null,
    string? EventKey = null,
    // Sent to the provider as "X-Mailin-custom": the provider's delivery webhook echoes it back, so a delivered / bounced /
    // blocked event is tied to the exact delivery attempt that sent the message.
    string? CorrelationId = null,
    // Extra message headers (the campaign tool's List-Unsubscribe pair). Names are fixed by our own code, never by user input.
    IReadOnlyDictionary<string, string>? Headers = null,
    // Where a reply goes, when it should not go to the sending address.
    string? ReplyTo = null,
    // Display name shown on the sending address (the verified address itself never changes). Null = the lane default.
    string? FromName = null);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

public sealed class SmtpEmailSender(
    IOptions<SmtpOptions> options,
    IRuntimeSettingsProvider runtimeSettings,
    IWebHostEnvironment environment,
    ILogger<SmtpEmailSender> logger) : IEmailReceiptSender
{
    private readonly IOptions<SmtpOptions> _options = options;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        => await SendWithReceiptAsync(message, cancellationToken);

    public async Task<EmailSendReceipt> SendWithReceiptAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var emailSettings = (await runtimeSettings.GetAsync(cancellationToken)).Email;
        if (!emailSettings.SmtpEnabled)
        {
            if (environment.IsDevelopment())
            {
                logger.LogInformation(
                    "SMTP disabled for development. To={To} Subject={Subject} Body={Body}",
                    message.To,
                    message.Subject,
                    message.TextBody);
                return new EmailSendReceipt("smtp-disabled", null);
            }

            throw new InvalidOperationException("SMTP is disabled and the application is not running in Development.");
        }

        if (string.IsNullOrWhiteSpace(emailSettings.SmtpHost))
        {
            throw new InvalidOperationException("SMTP:Host must be configured when SMTP is enabled.");
        }

        var lane = EmailLanes.Resolve(message);
        var (fromAddress, fromName) = EmailLanes.ResolveSender(emailSettings.ToSnapshot(), lane);
        if (!string.IsNullOrWhiteSpace(message.FromName)) fromName = message.FromName.Trim();
        if (string.IsNullOrWhiteSpace(fromAddress))
        {
            throw new InvalidOperationException("SMTP:FromEmail must be configured when SMTP is enabled.");
        }

        var port = emailSettings.SmtpPort ?? 587;

        logger.LogInformation(
            "SMTP sending email: To={To} Subject={Subject} Host={Host}:{Port} From={From} Lane={Lane} SSL={Ssl}",
            message.To, message.Subject, emailSettings.SmtpHost, emailSettings.SmtpPort, fromAddress, lane, emailSettings.SmtpEnableSsl);

        var sw = Stopwatch.StartNew();

        // MimeKit owns UTF-8 encoding by default; the BodyBuilder assembles a
        // multipart/alternative (text + html) when both bodies are present.
        var mimeMessage = new MimeMessage();
        mimeMessage.From.Add(new MailboxAddress(fromName, fromAddress));
        mimeMessage.To.Add(MailboxAddress.Parse(message.To));
        mimeMessage.Subject = message.Subject ?? string.Empty;
        mimeMessage.Headers.Add("X-OET-Email-Lane", lane.ToString().ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(message.CorrelationId))
        {
            mimeMessage.Headers.Add("X-Mailin-custom", message.CorrelationId.Trim());
        }

        if (message.Headers is { Count: > 0 })
        {
            foreach (var (name, value) in message.Headers)
            {
                mimeMessage.Headers.Add(name, value);
            }
        }

        if (!string.IsNullOrWhiteSpace(message.ReplyTo) && MailboxAddress.TryParse(message.ReplyTo.Trim(), out var replyTo))
        {
            mimeMessage.ReplyTo.Add(replyTo);
        }

        var bodyBuilder = new BodyBuilder { TextBody = message.TextBody };
        if (!string.IsNullOrWhiteSpace(message.HtmlBody))
        {
            bodyBuilder.HtmlBody = message.HtmlBody;
        }

        if (message.Attachments is { Count: > 0 })
        {
            foreach (var attachment in message.Attachments)
            {
                bodyBuilder.Attachments.Add(
                    attachment.FileName,
                    attachment.Content,
                    ContentType.Parse(attachment.ContentType));
            }
        }

        mimeMessage.Body = bodyBuilder.ToMessageBody();

        // Brevo's relay listens on 587 (STARTTLS). Use implicit TLS only on the
        // classic SMTPS port 465; otherwise upgrade in-band via STARTTLS. Unlike
        // System.Net.Mail.SmtpClient, MailKit implements SASL LOGIN/PLAIN in
        // managed code, so it actually authenticates against Brevo on Linux.
        var secureSocketOptions = emailSettings.SmtpEnableSsl
            ? (port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls)
            : SecureSocketOptions.StartTlsWhenAvailable;

        using var smtpClient = new SmtpClient { Timeout = 30_000 };
        string? smtpResponse = null;
        smtpClient.MessageSent += (_, sent) => smtpResponse = sent.Response;

        try
        {
            await smtpClient.ConnectAsync(emailSettings.SmtpHost, port, secureSocketOptions, cancellationToken);

            if (!string.IsNullOrWhiteSpace(emailSettings.SmtpUsername))
            {
                await smtpClient.AuthenticateAsync(
                    emailSettings.SmtpUsername,
                    emailSettings.SmtpPassword ?? string.Empty,
                    cancellationToken);
            }

            await smtpClient.SendAsync(mimeMessage, cancellationToken);
            await smtpClient.DisconnectAsync(quit: true, cancellationToken);

            sw.Stop();
            logger.LogInformation(
                "SMTP email sent successfully: To={To} Subject={Subject} ElapsedMs={ElapsedMs}",
                message.To, message.Subject, sw.ElapsedMilliseconds);

            // The relay's reply may carry its queue / message id (e.g. "250 OK queued as <...@smtp-relay...>"): it is kept as
            // evidence, and used to match the provider's delivery event when it is in the reply.
            return new EmailSendReceipt("smtp", ExtractMessageId(smtpResponse), Truncate(smtpResponse, 500));
        }
        catch (Exception ex)
        {
            sw.Stop();
            logger.LogError(ex,
                "SMTP send failed: To={To} Subject={Subject} Error={Error} ElapsedMs={ElapsedMs}",
                message.To, message.Subject, ex.Message, sw.ElapsedMilliseconds);
            throw;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex AngleBracketId =
        new(@"<([^<>\s]+@[^<>\s]+)>", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string? ExtractMessageId(string? smtpResponse)
    {
        if (string.IsNullOrWhiteSpace(smtpResponse))
        {
            return null;
        }

        var match = AngleBracketId.Match(smtpResponse);
        return match.Success ? EmailSendReceipt.NormalizeMessageId(match.Groups[1].Value) : null;
    }

    private static string? Truncate(string? value, int max)
        => string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value.Trim() : value[..max].Trim();
}
