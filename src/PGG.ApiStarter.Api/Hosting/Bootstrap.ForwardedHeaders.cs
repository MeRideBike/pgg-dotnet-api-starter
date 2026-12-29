using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace PGG.ApiStarter.Api.Hosting;

public static partial class Bootstrap
{
    public static void ConfigureForwardedHeaders(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IConfiguration>(static (options, config) =>
            {
                string[] proxies = config.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
                string[] networks = config.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
                int forwardLimit = Math.Clamp(config.GetValue("ForwardedHeaders:ForwardLimit", 1), 1, 16);
                bool trustForwardedHost = config.GetValue("ForwardedHeaders:TrustForwardedHost", false);

                options.KnownProxies.Clear();
                options.KnownIPNetworks.Clear();
                options.AllowedHosts.Clear();
                options.ForwardLimit = forwardLimit;

                foreach (string rawProxy in proxies)
                {
                    if (string.IsNullOrWhiteSpace(rawProxy))
                        continue;
                    if (!IPAddress.TryParse(rawProxy.Trim(), out IPAddress? ip))
                        throw new FormatException($"Invalid ForwardedHeaders:KnownProxies entry '{rawProxy}'.");
                    options.KnownProxies.Add(ip);
                }

                foreach (string rawNetwork in networks)
                {
                    if (string.IsNullOrWhiteSpace(rawNetwork))
                        continue;
                    if (!System.Net.IPNetwork.TryParse(rawNetwork.Trim(), out System.Net.IPNetwork ipNetwork))
                        throw new FormatException($"Invalid ForwardedHeaders:KnownNetworks entry '{rawNetwork}'.");
                    options.KnownIPNetworks.Add(ipNetwork);
                }

                bool hasTrustedProxy = options.KnownProxies.Count > 0 || options.KnownIPNetworks.Count > 0;
                if (!hasTrustedProxy)
                {
                    // Fail-closed: trust no forwarded headers until explicit proxies or CIDRs are configured.
                    options.ForwardedHeaders = ForwardedHeaders.None;
                    return;
                }

                ForwardedHeaders enabled = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                if (trustForwardedHost)
                {
                    string[] allowedHosts = (config["AllowedHosts"] ?? string.Empty)
                        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                    if (allowedHosts.Length == 0 || allowedHosts.Contains("*", StringComparer.Ordinal))
                    {
                        throw new InvalidOperationException(
                            "ForwardedHeaders:TrustForwardedHost requires explicit AllowedHosts (cannot be empty or '*').");
                    }

                    foreach (string host in allowedHosts)
                    {
                        options.AllowedHosts.Add(host);
                    }

                    enabled |= ForwardedHeaders.XForwardedHost;
                }

                options.ForwardedHeaders = enabled;
            });
    }
}
