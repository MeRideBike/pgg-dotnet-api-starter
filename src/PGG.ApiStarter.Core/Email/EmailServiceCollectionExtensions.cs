using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace PGG.ApiStarter.Core.Email;

/// <summary>DI registration helpers for the dual Console/SMTP email transport.</summary>
public static class EmailServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IEmailService"/> using an AOT/trim-safe configuration delegate and validates
    /// <see cref="EmailSettings"/> at host startup.
    /// </summary>
    public static IServiceCollection AddPggEmail(
        this IServiceCollection services,
        Action<EmailSettings>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        OptionsBuilder<EmailSettings> builder = services.AddOptions<EmailSettings>();
        if (configure is not null)
        {
            builder.Configure(configure);
        }

        builder.ValidateOnStart();
        RegisterCoreServices(services);
        return services;
    }

    /// <summary>
    /// Registers <see cref="IEmailService"/> bound from <paramref name="section"/> and validates
    /// <see cref="EmailSettings"/> at host startup.
    /// </summary>
    [RequiresUnreferencedCode("Configuration binding uses reflection. Prefer AddPggEmail(Action<EmailSettings>) for NativeAOT/trimmed apps.")]
    [RequiresDynamicCode("Configuration binding requires dynamic code generation. Prefer AddPggEmail(Action<EmailSettings>) for NativeAOT apps.")]
    public static IServiceCollection AddPggEmail(
        this IServiceCollection services,
        IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(section);

        services.AddOptions<EmailSettings>()
            .Bind(section)
            .ValidateOnStart();

        RegisterCoreServices(services);
        return services;
    }

    private static void RegisterCoreServices(IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<EmailSettings>, EmailSettingsValidator>());
        services.TryAddSingleton<ISmtpTransport, SystemNetSmtpTransport>();
        services.TryAddSingleton<ConsoleEmailService>();
        services.TryAddSingleton<SmtpEmailService>();
        services.TryAddSingleton<IEmailService>(sp =>
        {
            EmailSettings settings = sp.GetRequiredService<IOptions<EmailSettings>>().Value;
            return settings.Mode == EmailMode.Smtp
                ? sp.GetRequiredService<SmtpEmailService>()
                : sp.GetRequiredService<ConsoleEmailService>();
        });
    }
}
