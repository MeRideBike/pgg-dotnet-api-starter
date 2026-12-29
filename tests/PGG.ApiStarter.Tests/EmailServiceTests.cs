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

        Assert.True(validator.Validate(null, new EmailSettings { Mode = EmailMode.Console, TimeoutMs = 50 }).Failed);
        Assert.True(validator.Validate(null, new EmailSettings { Mode = EmailMode.Console, FromName = "Bad\tName" }).Failed);
        Assert.True(validator.Validate(null, new EmailSettings { Mode = EmailMode.Smtp, FromAddress = "not-an-email", SmtpHost = "smtp.example.com" }).Failed);
        Assert.True(validator.Validate(null, new EmailSettings { Mode = EmailMode.Smtp, FromAddress = "sender@example.com", SmtpHost = "bad host" }).Failed);
        Assert.True(validator.Validate(null, new EmailSettings { Mode = EmailMode.Smtp, FromAddress = "sender@example.com", SmtpHost = "smtp.example.com", SmtpPort = 70000 }).Failed);
        Assert.True(validator.Validate(null, new EmailSettings { Mode = EmailMode.Smtp, FromAddress = "sender@example.com", SmtpHost = "smtp.example.com", Password = "pw-only" }).Failed);
    }

    [Fact]
    public async Task ConsoleEmailService_SanitizesUnicodeBidiAndTruncatesSurrogatePairsSafely()
    {
        var logger = new CapturingLogger<ConsoleEmailService>();
        var verbose = new ConsoleEmailService(Options.Create(new EmailSettings { LogBody = true }), logger);

        string payload = new string('a', 2047) + "😀";
        await verbose.SendAsync("user@example.com", "Hi\u2028\u202E\u061C", payload);

        Assert.DoesNotContain("\u2028", logger.Messages[0], StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", logger.Messages[0], StringComparison.Ordinal);
        Assert.DoesNotContain("\u061C", logger.Messages[0], StringComparison.Ordinal);
        Assert.DoesNotContain(logger.Messages[0], char.IsHighSurrogate);
    }

    [Fact]
    public async Task SmtpTransport_EnforcesFailClosedTls()
    {
        var transport = new SystemNetSmtpTransport();
        using var message = new MailMessage("a@example.com", "b@example.com", "Subj", "Body");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            transport.SendAsync(message, new EmailSettings { EnableSsl = false, AllowInsecureSmtp = false }, CancellationToken.None));
    }

    [Fact]
    public async Task SmtpTransport_EnforcesAsyncTimeoutAgainstStalledServer()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

        using var acceptCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Task serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync(acceptCts.Token);
            // Hold the socket open without replying to emulate a stalled/tarpitting SMTP relay.
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), acceptCts.Token);
            }
            catch (OperationCanceledException)
            {
            }
        });

        var transport = new SystemNetSmtpTransport();
        using var message = new MailMessage("a@example.com", "b@example.com", "Subj", "Body");
        var settings = new EmailSettings
        {
            Mode = EmailMode.Smtp,
            FromAddress = "a@example.com",
            SmtpHost = "127.0.0.1",
            SmtpPort = port,
            EnableSsl = false,
            AllowInsecureSmtp = true,
            TimeoutMs = 200
        };

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAsync<TimeoutException>(() => transport.SendAsync(message, settings, CancellationToken.None));
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"Expected async SMTP timeout near 200ms, got {sw.Elapsed}.");

        await acceptCts.CancelAsync();
        await serverTask;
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

        transport.NextException = new TimeoutException("timed out");
        await Assert.ThrowsAsync<TimeoutException>(() => service.SendAsync("to@example.com", "Timeout", "Body"));
        Assert.Contains(logger.EventIds, id => id == 3214);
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
