using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PGG.ApiStarter.Core.Email;

/// <summary>
/// Non-delivering email service for local development, CI, and smoke tests.
/// Redacts message bodies unless <see cref="EmailSettings.LogBody"/> is explicitly enabled.
/// </summary>
public sealed partial class ConsoleEmailService : IEmailService
{
    private const int MaxLoggedSubjectLength = 256;
    private const int MaxLoggedBodyLength = 2048;

    private readonly EmailSettings _settings;
    private readonly ILogger<ConsoleEmailService> _logger;

    /// <summary>Initializes a new instance of <see cref="ConsoleEmailService"/>.</summary>
    public ConsoleEmailService(IOptions<EmailSettings> options, ILogger<ConsoleEmailService> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _settings = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken = default)
        => LogEmailAsync(recipient, subject, body, isHtml: false, cancellationToken);

    /// <inheritdoc />
    public Task SendHtmlAsync(string recipient, string subject, string htmlBody, CancellationToken cancellationToken = default)
        => LogEmailAsync(recipient, subject, htmlBody, isHtml: true, cancellationToken);

    private Task LogEmailAsync(string recipient, string subject, string body, bool isHtml, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var validatedRecipient = EmailValidation.ValidateRecipient(recipient);
        EmailValidation.ValidateSubject(subject);
        ArgumentNullException.ThrowIfNull(body);

        string safeTo = EmailValidation.SanitizeForLog(validatedRecipient.Address, 254);
        string safeSubject = EmailValidation.SanitizeForLog(subject, MaxLoggedSubjectLength);

        if (_settings.LogBody)
        {
            string safeBody = EmailValidation.SanitizeForLog(body, MaxLoggedBodyLength);
            LogEmailWithBody(_logger, isHtml ? "html" : "text", safeTo, safeSubject, body.Length, safeBody);
        }
        else
        {
            LogEmailRedacted(_logger, isHtml ? "html" : "text", safeTo, safeSubject, body.Length);
        }

        return Task.CompletedTask;
    }

    [LoggerMessage(EventId = 3201, Level = LogLevel.Information, Message = "CONSOLE EMAIL format={Format} to={To} subject={Subject} bodyLen={BodyLength} body=[redacted]")]
    private static partial void LogEmailRedacted(ILogger logger, string format, string to, string subject, int bodyLength);

    [LoggerMessage(EventId = 3202, Level = LogLevel.Information, Message = "CONSOLE EMAIL format={Format} to={To} subject={Subject} bodyLen={BodyLength} body={Body}")]
    private static partial void LogEmailWithBody(ILogger logger, string format, string to, string subject, int bodyLength, string body);
}
