using Lens.Abstractions;
using Microsoft.Extensions.Hosting;

namespace HttpLens.Core.Configuration;

/// <summary>Evaluates whether HttpLens may run in the current hosting environment.</summary>
public static class HttpLensEnvironment
{
    /// <summary>
    /// Returns <see langword="true"/> when <see cref="HttpLensOptions.AllowAllEnvironments"/> is set, or when
    /// <paramref name="environment"/> is in <see cref="HttpLensOptions.AllowedEnvironments"/> (falling back to
    /// <see cref="EnvironmentGuard.DefaultAllowedEnvironments"/> when that list is empty).
    /// A <see langword="null"/> environment is treated as not allowed.
    /// </summary>
    public static bool IsAllowed(HttpLensOptions options, IHostEnvironment? environment)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.AllowAllEnvironments)
            return true;

        return environment is not null && EnvironmentGuard.IsAllowed(environment, options.AllowedEnvironments);
    }
}
