using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace PGG.ApiStarter.Core.Web;

/// <summary>
/// Centralized authorization policy names, rate-limit policy names, and claim/role evaluation helpers.
/// </summary>
public static class Policies
{
    /// <summary>Strict administrator role policy.</summary>
    public const string Admin = "Admin";

    /// <summary>Authenticated read access requiring role <c>Admin</c>, <c>Editor</c>, or <c>Reader</c>, or an explicit <c>api:read</c> permission/perm/scope claim.</summary>
    public const string ApiRead = "api:read";

    /// <summary>Write access for elevated roles or explicit <c>api:write</c> permission/scope claim.</summary>
    public const string ApiWrite = "api:write";

    /// <summary>Administrative write access for <c>Admin</c> role or explicit <c>api:admin</c> permission/scope claim.</summary>
    public const string ApiAdmin = "api:admin";

    /// <summary>Named rate-limiter policy constants.</summary>
    public static class RateLimits
    {
        /// <summary>Standard read limiter policy name.</summary>
        public const string ReadStandard = "read-standard";

        /// <summary>Tighter write limiter policy name.</summary>
        public const string WriteTight = "write-tight";

        /// <summary>Strict fixed-window limiter policy name for sensitive endpoints.</summary>
        public const string Strict = "strict";
    }

    /// <summary>Registers the default starter authorization policies.</summary>
    public static void AddStarterPolicies(AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AddPolicy(Admin, p => p.RequireAuthenticatedUser().RequireRole("Admin"));

        options.AddPolicy(ApiRead, p =>
            p.RequireAssertion(ctx =>
                ctx.User?.Identity?.IsAuthenticated == true &&
                (IsInAnyRole(ctx.User, "Admin", "Editor", "Reader") || HasPermission(ctx.User, ApiRead))));

        options.AddPolicy(ApiWrite, p =>
            p.RequireAssertion(ctx =>
                IsInAnyRole(ctx.User, "Admin", "Editor") || HasPermission(ctx.User, ApiWrite)));

        options.AddPolicy(ApiAdmin, p =>
            p.RequireAssertion(ctx =>
                IsInAnyRole(ctx.User, "Admin") || HasPermission(ctx.User, ApiAdmin)));
    }

    /// <summary>Returns <see langword="true"/> if an authenticated principal belongs to any listed role.</summary>
    public static bool IsInAnyRole(ClaimsPrincipal? user, params string[] roles)
    {
        if (user?.Identity?.IsAuthenticated != true)
            return false;

        foreach (string role in roles)
        {
            if (user.IsInRole(role))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when an authenticated principal carries <paramref name="permission"/>
    /// inside a <c>permission</c>, <c>perm</c>, or <c>scope</c> claim (space- or comma-delimited).
    /// </summary>
    public static bool HasPermission(ClaimsPrincipal? user, string permission)
    {
        if (user?.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(permission))
            return false;

        return ContainsClaimValue(user, "permission", permission)
            || ContainsClaimValue(user, "perm", permission)
            || ContainsClaimValue(user, "scope", permission);
    }

    private static bool ContainsClaimValue(ClaimsPrincipal user, string claimType, string expected)
    {
        foreach (Claim claim in user.FindAll(claimType))
        {
            string value = claim.Value;
            if (string.IsNullOrWhiteSpace(value))
                continue;

            string[] tokens = value.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (string.Equals(tokens[i], expected, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }
}
