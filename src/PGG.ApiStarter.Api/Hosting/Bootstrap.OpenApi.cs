namespace PGG.ApiStarter.Api.Hosting;

public static partial class Bootstrap
{
    public static void ConfigureOpenApi(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOpenApi();
    }

    public static void MapConfiguredOpenApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        bool enabled = app.Configuration.GetValue("OpenApi:Enabled", app.Environment.IsDevelopment());
        if (enabled)
        {
            app.MapOpenApi();
        }
    }
}
