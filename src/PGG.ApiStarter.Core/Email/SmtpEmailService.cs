using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PGG.ApiStarter.Core.Email;

/// <summary>
/// Internal seam abstracting SMTP wire transmission so <see cref="SmtpEmailService"/> can be tested deterministically.
/// </summary>
public interface ISmtpTransport
{
    /// <summary>Transmits <paramref name="message"/> using <paramref name="settings"/>.</summary>
    Task SendAsync(MailMessage message, EmailSettings settings, CancellationToken cancellationToken);
}

internal sealed class SystemNetSmtpTransport : ISmtpTransport
{
    public async Task SendAsync(MailMessage message, EmailSettings settings, CancellationToken cancellationToken)
    {
        using var client = new SmtpClient(settings.SmtpHost, settings.SmtpPort)
        {
            EnableSsl = settings.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Timeout = Math.Clamp(settings.TimeoutMs, 100, 120_000)
        };

        if (!string.IsNullOrEmpty(settings.Username))
        {
            client.Credentials = new NetworkCredential(settings.Username, settings.Password);
        }

        await client.SendMailAsync(message, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// SMTP-backed <see cref="IEmailService"/> with strict header-injection guards,
/// startup validation, cooperative cancellation, and redacted structured logging.
/// </summary>
/// <remarks>
/// Uses <see cref="SmtpClient"/> to remain zero-external-dependency. For advanced MIME,
/// OAuth2 SMTP auth, or high-throughput connection pooling, supply a MailKit-backed <see cref="ISmtpTransport"/>.
/// </remarks>
public sealed partial class SmtpEmailService : IEmailService
{
    private const int MaxLoggedSubjectLength = 256;

    private readonly EmailSettings _settings;
    private readonly ISmtpTransport _transport;
    private readonly ILogger<SmtpEmailService> _logger;

    /// <summary>Initializes a new instance of <see cref="SmtpEmailService"/>.</summary>
    public SmtpEmailService(
        IOptions<EmailSettings> options,
        ISmtpTransport transport,
        ILogger<SmtpEmailService> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(logger);

        _settings = options.Value;
        _transport = transport;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        => SendCoreAsync(recipient, subject, body, isHtml: false, cancellationToken);

    /// <inheritdoc />
    public Task SendHtmlAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default)
        => SendCoreAsync(recipient, subject, htmlBody, isHtml: true, cancellationToken);

    private async Task SendCoreAsync(string recipient, string subject, string body, bool isHtml, CancellationToken cancellationToken)
    {
        MailAddress validatedRecipient = EmailValidation.ValidateRecipient(recipient);
        EmailValidation.ValidateSubject(subject);
        ArgumentNullException.ThrowIfNull(body);

        if (!EmailValidation.IsValidAddress(_settings.FromAddress, out MailAddress? fromAddress) || fromAddress is null)
            throw new InvalidOperationException("Email:FromAddress must be configured as a valid email address before sending via SMTP.");

        if (!string.IsNullOrEmpty(_settings.FromName) && EmailValidation.ContainsHeaderControlChars(_settings.FromName))
            throw new InvalidOperationException("Email:FromName must not contain CR, LF, or control characters.");

        using var message = new MailMessage
        {
            From = string.IsNullOrEmpty(_settings.FromName)
                ? fromAddress
                : new MailAddress(fromAddress.Address, _settings.FromName),
            Subject = subject,
            Body = body,
            IsBodyHtml = isHtml
        };
        message.To.Add(validatedRecipient);

        string safeTo = EmailValidation.SanitizeForLog(validatedRecipient.Address, 254);
        string safeSubject = EmailValidation.SanitizeForLog(subject, MaxLoggedSubjectLength);

        try
        {
            await _transport.SendAsync(message, _settings, cancellationToken).ConfigureAwait(false);
            LogEmailSent(_logger, safeTo, safeSubject, isHtml ? "html" : "text");
        }
        catch (OperationCanceledException)
        {
            LogEmailCanceled(_logger, safeTo, safeSubject);
            throw;
        }
        catch (SmtpException ex)
        {
            LogEmailSmtpFailure(_logger, ex, safeTo, safeSubject);
            throw;
        }
        catch (Exception ex)
        {
            LogEmailUnexpectedFailure(_logger, ex, safeTo, safeSubject);
            throw;
        }
    }

    [LoggerMessage(EventId = 3211, Level = LogLevel.Information, Message = "SMTP email sent format={Format} to={To} subject={Subject}")]
    private static partial void LogEmailSent(ILogger logger, string to, string subject, string format);

    [LoggerMessage(EventId = 3212, Level = LogLevel.Warning, Message = "SMTP email send canceled to={To} subject={Subject}")]
    private static partial void LogEmailCanceled(ILogger logger, string to, string subject);

    [LoggerMessage(EventId = 3213, Level = LogLevel.Error, Message = "SMTP failure sending to={To} subject={Subject}")]
    private static partial void LogEmailSmtpFailure(ILogger logger, Exception ex, string to, string subject);

    [LoggerMessage(EventId = 3214, Level = LogLevel.Error, Message = "Unexpected failure sending email to={To} subject={Subject}")]
    private static partial void LogEmailUnexpectedFailure(ILogger logger, Exception ex, string to, string subject);
}
