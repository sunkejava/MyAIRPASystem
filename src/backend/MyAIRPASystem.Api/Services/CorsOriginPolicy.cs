using Microsoft.AspNetCore.Hosting;

namespace MyAIRPASystem.Api.Services;

/// <summary>
/// Validates browser CORS origins as exact serialized origins. This deliberately
/// rejects wildcard, path-bearing and credential-bearing values before the
/// application starts, rather than relying on permissive runtime matching.
/// </summary>
public static class CorsOriginPolicy
{
    public static string[] Validate(IEnumerable<string>? configuredOrigins, bool isDevelopment)
    {
        var origins = (configuredOrigins ?? [])
            .Select(x => x?.Trim() ?? string.Empty)
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (origins.Length == 0)
            throw new InvalidOperationException("Cors:Origins must contain at least one explicit origin.");

        foreach (var origin in origins)
        {
            if (origin == "*" ||
                !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps &&
                 !(isDevelopment && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) ||
                string.IsNullOrWhiteSpace(uri.Host) ||
                uri.UserInfo.Length != 0 ||
                uri.Query.Length != 0 ||
                uri.Fragment.Length != 0 ||
                uri.AbsolutePath != "/" ||
                origin.EndsWith("/", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Invalid Cors:Origins entry '{origin}'. Configure an exact HTTPS origin without path, credentials, query, fragment or trailing slash. HTTP loopback is allowed only in Development.");
            }
        }

        return origins;
    }
}
