namespace OetLearner.Api.Services;

/// <summary>
/// What the e-mail provider answered when it accepted a message. "Accepted" is not "delivered": the message id is what
/// lets the later provider webhook (delivered, bounced, blocked ...) be tied back to the exact delivery attempt.
/// </summary>
/// <param name="ProviderResponse">The provider's own acceptance text (the SMTP server reply), kept as delivery evidence.</param>
public sealed record EmailSendReceipt(string Provider, string? MessageId, string? ProviderResponse = null)
{
    /// <summary>
    /// One spelling for a provider message id on both sides (the send response and the webhook), so the two always compare
    /// equal: no angle brackets, no surrounding whitespace, lower case.
    /// </summary>
    public static string? NormalizeMessageId(string? messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId))
        {
            return null;
        }

        var trimmed = messageId.Trim().Trim('<', '>').Trim();
        return trimmed.Length == 0 ? null : trimmed.ToLowerInvariant();
    }
}

/// <summary>An e-mail sender that reports the provider's message id for a message it accepted.</summary>
public interface IEmailReceiptSender : IEmailSender
{
    Task<EmailSendReceipt> SendWithReceiptAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
