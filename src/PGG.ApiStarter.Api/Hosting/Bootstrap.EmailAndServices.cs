using System.Net.Mail;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PGG.ApiStarter.Core.Email;
using PGG.ApiStarter.Core.Web;

namespace PGG.ApiStarter.Api.Hosting;

public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";
    public string NoteCreatedRecipient { get; set; } = string.Empty;
}

public sealed class NotificationOptionsValidator : IValidateOptions<NotificationOptions>
{
    public ValidateOptionsResult Validate(string? name, NotificationOptions options)
    {
        if (options is null)
            return ValidateOptionsResult.Fail("NotificationOptions cannot be null.");

        if (string.IsNullOrWhiteSpace(options.NoteCreatedRecipient))
            return ValidateOptionsResult.Success;

        string candidate = options.NoteCreatedRecipient.Trim();
        if (candidate.Any(char.IsControl) || !MailAddress.TryCreate(candidate, out MailAddress? parsed) ||
            !string.Equals(parsed.Address, candidate, StringComparison.OrdinalIgnoreCase))
        {
            return ValidateOptionsResult.Fail("Notifications:NoteCreatedRecipient must be a valid bare email address when specified.");
        }

        return ValidateOptionsResult.Success;
    }
}

public static partial class Bootstrap
{
    public static void ConfigureEmailAndServices(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddPggEmail(builder.Configuration.GetSection(EmailSettings.SectionName));
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<NotificationOptions>, NotificationOptionsValidator>());
        builder.Services.AddOptions<NotificationOptions>()
            .Configure<IConfiguration>(static (opts, config) =>
            {
                config.GetSection(NotificationOptions.SectionName).Bind(opts);
            })
            .ValidateOnStart();
        builder.Services.AddAuthorization(Policies.AddStarterPolicies);
    }
}
