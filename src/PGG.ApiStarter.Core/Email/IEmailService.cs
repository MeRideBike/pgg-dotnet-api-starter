namespace PGG.ApiStarter.Core.Email;

/// <summary>
/// Transport-agnostic asynchronous email abstraction.
/// </summary>
public interface IEmailService
{
    /// <summary>Sends a plain-text email message.</summary>
    /// <param name="recipient">Single recipient email address.</param>
    /// <param name="subject">Message subject (must not contain CR, LF, or null characters).</param>
    /// <param name="body">Plain-text message body.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default);

    /// <summary>Sends an HTML email message.</summary>
    /// <param name="recipient">Single recipient email address.</param>
    /// <param name="subject">Message subject (must not contain CR, LF, or null characters).</param>
    /// <param name="htmlBody">HTML message body.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SendHtmlAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default);
}
