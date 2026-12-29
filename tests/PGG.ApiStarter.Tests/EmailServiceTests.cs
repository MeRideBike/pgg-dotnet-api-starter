using System.Net.Mail;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PGG.ApiStarter.Core.Email;
using Xunit;

namespace PGG.ApiStarter.Tests;

public sealed class EmailServiceTests
{
    [Fact]
    public void EmailSettingsValidator_EnforcesSmtpAndTlsRules()
    {
        var validator = new EmailSettingsValidator();

        Assert.True(validator.Validate(null, new EmailSettings { Mode = EmailMode.Console }).Succeeded);

        Assert.True(validator.Validate(null, new EmailSettings { Mode = EmailMode.Smtp }).Failed);
        Assert.True(validator.Validate(null, new EmailSettings
        {
            Mode = EmailMode.Smtp,
            FromAddress = "sender@example.com",
            SmtpHost = "smtp.example.com",
            SmtpPort = 587,
            EnableSsl = false,
            AllowInsecureSmtp = false
        }).Failed);

        Assert.True(validator.Validate(null, new EmailSettings
        {
            Mode = EmailMode.Smtp,
            FromAddress = "sender@example.com",
            SmtpHost = "smtp.example.com",
            SmtpPort = 587,
            EnableSsl = false,
            AllowInsecureSmtp = true
        }).Succeeded);

        Assert.True(validator.Validate(null, new EmailSettings
        {
            Mode = EmailMode.Smtp,
            FromAddress = "sender@example.com",
            SmtpHost = "smtp.example.com",
            Username = "user",
            Password = ""
        }).Failed);

        Assert.True(validator.Validate(null, new EmailSettings
        {
            Mode = EmailMode.Smtp,
            FromAddress = "sender@example.com",
            FromName = "Bad\r\nName",
            SmtpHost = "smtp.example.com"
        }).Failed);
    }

    [Fact]
    public async Task ConsoleEmailService_RedactsBodyByDefault_AndGuardsHeaderInjection()
    {
        var logger = new CapturingLogger<ConsoleEmailService>();
        var redacted = new ConsoleEmailService(Options.Create(new EmailSettings { LogBody = false }), logger);

        await redacted.SendAsync("user@example.com", "Reset password", "SECRET-TOKEN-123");
        Assert.Single(logger.Messages);
        Assert.Contains("body=[redacted]", logger.Messages[0]);
        Assert.DoesNotContain("SECRET-TOKEN-123", logger.Messages[0]);

        var verbose = new ConsoleEmailService(Options.Create(new EmailSettings { LogBody = true }), logger);
        await verbose.SendHtmlAsync("user@example.com", "Hello", "<b>Hi\r\nthere</b>");
        Assert.Equal(2, logger.Messages.Count);
        Assert.Contains("format=html", logger.Messages[1]);
        Assert.Contains("<b>Hi  there</b>", logger.Messages[1]);

        await Assert.ThrowsAsync<ArgumentException>(() => redacted.SendAsync("user@example.com\r\nBcc:evil@x.com", "Subj", "Body"));
        await Assert.ThrowsAsync<ArgumentException>(() => redacted.SendAsync("Display <user@example.com>", "Subj", "Body"));
        await Assert.ThrowsAsync<ArgumentException>(() => redacted.SendAsync("user@example.com", "Subj\r\nInjected", "Body"));
    }

    [Fact]
    public async Task SmtpEmailService_SendsViaTransport_AndHandlesErrors()
    {
        var transport = new RecordingSmtpTransport();
        var logger = new CapturingLogger<SmtpEmailService>();
        var settings = Options.Create(new EmailSettings
        {
            Mode = EmailMode.Smtp,
            FromAddress = "noreply@example.com",
            FromName = "Starter App",
            SmtpHost = "smtp.example.com"
        });

        var service = new SmtpEmailService(settings, transport, logger);
        await service.SendHtmlAsync("to@example.com", "Welcome", "<p>Hello</p>");

        Assert.NotNull(transport.LastMessage);
        Assert.Equal("noreply@example.com", transport.LastMessage.From!.Address);
        Assert.Equal("Starter App", transport.LastMessage.From.DisplayName);
        Assert.Equal("to@example.com", transport.LastMessage.To.Single().Address);
        Assert.True(transport.LastMessage.IsBodyHtml);
        Assert.Contains(logger.EventIds, id => id == 3211);

        await Assert.ThrowsAsync<ArgumentException>(() => service.SendAsync("to@example.com", "Bad\nSubject", "Body"));

        transport.NextException = new SmtpException("relay denied");
        await Assert.ThrowsAsync<SmtpException>(() => service.SendAsync("to@example.com", "Retry", "Body"));
        Assert.Contains(logger.EventIds, id => id == 3213);

        transport.NextException = new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => service.SendAsync("to@example.com", "Cancel", "Body"));
        Assert.Contains(logger.EventIds, id => id == 3212);
    }

    [Fact]
    public void AddPggEmail_ResolvesConfiguredTransport_AndFailsFastOnInvalidOptions()
    {
        var consoleServices = new ServiceCollection();
        consoleServices.AddLogging();
        consoleServices.AddPggEmail(opts => opts.Mode = EmailMode.Console);
        using ServiceProvider consoleProvider = consoleServices.BuildServiceProvider();
        Assert.IsType<ConsoleEmailService>(consoleProvider.GetRequiredService<IEmailService>());

        var smtpServices = new ServiceCollection();
        smtpServices.AddLogging();
        smtpServices.AddPggEmail(opts =>
        {
            opts.Mode = EmailMode.Smtp;
            opts.FromAddress = "noreply@example.com";
            opts.SmtpHost = "smtp.example.com";
        });
        using ServiceProvider smtpProvider = smtpServices.BuildServiceProvider();
        Assert.IsType<SmtpEmailService>(smtpProvider.GetRequiredService<IEmailService>());

        var badServices = new ServiceCollection();
        badServices.AddLogging();
        badServices.AddPggEmail(opts => opts.Mode = EmailMode.Smtp);
        using ServiceProvider badProvider = badServices.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => badProvider.GetRequiredService<IOptions<EmailSettings>>().Value);
    }

    private sealed class RecordingSmtpTransport : ISmtpTransport
    {
        public MailMessage? LastMessage { get; private set; }
        public Exception? NextException { get; set; }

        public Task SendAsync(MailMessage message, EmailSettings settings, CancellationToken cancellationToken)
        {
            if (NextException is not null)
            {
                Exception ex = NextException;
                NextException = null;
                throw ex;
            }

            // Copy metadata since SmtpEmailService disposes MailMessage right after SendAsync returns.
            var copy = new MailMessage
            {
                From = message.From!,
                Subject = message.Subject,
                Body = message.Body,
                IsBodyHtml = message.IsBodyHtml
            };
            foreach (MailAddress to in message.To)
                copy.To.Add(to);
            LastMessage = copy;
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public List<int> EventIds { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            EventIds.Add(eventId.Id);
            Messages.Add(formatter(state, exception));
        }
    }
}
