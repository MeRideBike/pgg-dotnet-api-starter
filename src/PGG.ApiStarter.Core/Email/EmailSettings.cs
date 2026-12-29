using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace PGG.ApiStarter.Core.Email;

/// <summary>Selects which <see cref="IEmailService"/> transport is active.</summary>
public enum EmailMode
{
    /// <summary>Logs email metadata (and optionally body) via <c>ILogger</c>; default for local dev and CI.</summary>
    Console = 0,

    /// <summary>Delivers email over SMTP using <see cref="EmailSettings"/>.</summary>
    Smtp = 1
}

/// <summary>Configuration options for the dual Console/SMTP email transport.</summary>
public sealed class EmailSettings
{
    /// <summary>Default configuration section name (<c>Email</c>).</summary>
    public const string SectionName = "Email";

    /// <summary>Gets or sets the active email transport mode. Defaults to <see cref="EmailMode.Console"/>.</summary>
    public EmailMode Mode { get; set; } = EmailMode.Console;

    /// <summary>Gets or sets the sender email address (required when <see cref="Mode"/> is <see cref="EmailMode.Smtp"/>).</summary>
    public string FromAddress { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional sender display name.</summary>
    public string FromName { get; set; } = string.Empty;

    /// <summary>Gets or sets the SMTP server host name (required in <see cref="EmailMode.Smtp"/> mode).</summary>
    public string SmtpHost { get; set; } = string.Empty;

    /// <summary>Gets or sets the SMTP server port (<c>1..65535</c>). Defaults to <c>587</c>.</summary>
    public int SmtpPort { get; set; } = 587;

    /// <summary>Gets or sets whether TLS/SSL is enabled for SMTP. Defaults to <see langword="true"/>.</summary>
    public bool EnableSsl { get; set; } = true;

    /// <summary>
    /// Gets or sets an explicit opt-in allowing <see cref="EnableSsl"/> to be <see langword="false"/>
    /// (for example against a local loopback test sink). Defaults to <see langword="false"/> (fail-closed).
    /// </summary>
    public bool AllowInsecureSmtp { get; set; }

    /// <summary>Gets or sets the optional SMTP username (must be paired with <see cref="Password"/>).</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional SMTP password (must be paired with <see cref="Username"/>).</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets the SMTP timeout in milliseconds (<c>100..120000</c>). Defaults to <c>10000</c>.</summary>
    public int TimeoutMs { get; set; } = 10_000;

    /// <summary>
    /// Gets or sets whether <see cref="ConsoleEmailService"/> logs message bodies.
    /// Defaults to <see langword="false"/> so tokens, verification links, and PII are not written to logs inadvertently.
    /// </summary>
    public bool LogBody { get; set; }
}

/// <summary>Validates <see cref="EmailSettings"/> at host startup (fail-closed).</summary>
public sealed class EmailSettingsValidator : IValidateOptions<EmailSettings>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, EmailSettings options)
    {
        if (options is null)
            return ValidateOptionsResult.Fail("EmailSettings cannot be null.");

        var errors = new List<string>();

        if (!Enum.IsDefined(options.Mode))
            errors.Add($"Email:Mode '{options.Mode}' is not valid.");

        if (options.TimeoutMs is < 100 or > 120_000)
            errors.Add("Email:TimeoutMs must be between 100 and 120000.");

        if (!string.IsNullOrEmpty(options.FromName) && EmailValidation.ContainsHeaderControlChars(options.FromName))
            errors.Add("Email:FromName must not contain CR, LF, or control characters.");

        if (!string.IsNullOrWhiteSpace(options.FromAddress) && !EmailValidation.IsValidAddress(options.FromAddress, out _))
            errors.Add("Email:FromAddress must be a valid single email address without control characters.");

        if (options.Mode == EmailMode.Smtp)
        {
            if (string.IsNullOrWhiteSpace(options.FromAddress))
                errors.Add("Email:FromAddress is required when Email:Mode is Smtp.");

            if (string.IsNullOrWhiteSpace(options.SmtpHost) ||
                EmailValidation.ContainsHeaderControlChars(options.SmtpHost) ||
                options.SmtpHost.Any(char.IsWhiteSpace))
            {
                errors.Add("Email:SmtpHost is required and must not contain whitespace or control characters.");
            }

            if (options.SmtpPort is < 1 or > 65535)
                errors.Add("Email:SmtpPort must be between 1 and 65535.");

            if (!options.EnableSsl && !options.AllowInsecureSmtp)
                errors.Add("Email:EnableSsl is false. Enable TLS or explicitly set Email:AllowInsecureSmtp=true for non-TLS test relays.");

            bool hasUser = !string.IsNullOrEmpty(options.Username);
            bool hasPass = !string.IsNullOrEmpty(options.Password);
            if (hasUser != hasPass)
                errors.Add("Email:Username and Email:Password must either both be set or both be empty.");
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }
}

internal static class EmailValidation
{
    public static bool ContainsHeaderControlChars(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c is '\r' or '\n' or '\0' || char.IsControl(c))
                return true;
        }

        return false;
    }

    public static bool IsValidAddress(string address, out MailAddress? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(address) || ContainsHeaderControlChars(address))
            return false;

        string trimmed = address.Trim();
        if (!MailAddress.TryCreate(trimmed, out MailAddress? candidate))
            return false;

        if (!string.Equals(candidate.Address, trimmed, StringComparison.OrdinalIgnoreCase))
            return false;

        parsed = candidate;
        return true;
    }

    public static MailAddress ValidateRecipient(string to)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(to);
        if (!IsValidAddress(to, out MailAddress? address) || address is null)
            throw new ArgumentException("Recipient must be a valid bare email address without display names or control characters.", nameof(to));
        return address;
    }

    public static void ValidateSubject(string subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (ContainsHeaderControlChars(subject))
            throw new ArgumentException("Email subject must not contain CR, LF, or control characters.", nameof(subject));
    }

    public static string SanitizeForLog(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        int len = Math.Min(value.Length, maxLength);
        char[] buffer = new char[len];
        for (int i = 0; i < len; i++)
        {
            char c = value[i];
            buffer[i] = char.IsControl(c) ? ' ' : c;
        }

        return value.Length > maxLength ? $"{new string(buffer)}…" : new string(buffer);
    }
}
