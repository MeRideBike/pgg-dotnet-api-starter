using Microsoft.Extensions.DependencyInjection.Extensions;
using PGG.ApiStarter.Core.Email;
using PGG.ApiStarter.Core.Web;

namespace PGG.ApiStarter.Api.Hosting;

public static partial class Bootstrap
{
    public static void ConfigureEmailAndServices(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddPggEmail(builder.Configuration.GetSection(EmailSettings.SectionName));
        builder.Services.AddAuthorization(Policies.AddStarterPolicies);
    }
}
