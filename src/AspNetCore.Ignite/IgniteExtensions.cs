using AspNetCore.Ignite.Abstractions;
using AspNetCore.Ignite.HealthChecks;
using AspNetCore.Ignite.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AspNetCore.Ignite;

/// <summary>Registers the Ignite client (<see cref="IIgniteManager" />) and its health check.</summary>
public static class IgniteExtensions
{
    /// <summary>
    ///     Registers <see cref="IIgniteManager" />, configured by the flat <c>ASPNETCORE_IGNITE_*</c> keys of the
    ///     registered <see cref="IConfiguration" /> (if any), then by <paramref name="configure" />.
    /// </summary>
    public static IServiceCollection AddIgnite(
        this IServiceCollection services,
        Action<IgniteClientOptions>? configure = null
    )
    {
        services.AddOptions<IgniteClientOptions>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IConfigureOptions<IgniteClientOptions>, ConfigurationKeysSetup>()
        );
        if (configure != null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton(sp => new IgniteManager(
                sp.GetRequiredService<IOptions<IgniteClientOptions>>(),
                sp.GetService<ILoggerFactory>()
            )
        );
        services.TryAddSingleton<IIgniteManager>(sp => sp.GetRequiredService<IgniteManager>());

        return services;
    }

    /// <summary>
    ///     Registers <see cref="IIgniteManager" />, configured by a configuration section bound to
    ///     <see cref="IgniteClientOptions" /> (e.g., <c>"Ignite": { "Endpoints": [ "ignite:10800" ], ... }</c>). The
    ///     endpoints may also be one comma-separated value, which replaces a list.
    /// </summary>
    public static IServiceCollection AddIgnite(this IServiceCollection services, IConfiguration section)
    {
        services.AddIgnite();
        // The binder adds to a list that is already set: the endpoints of the section replace those of
        // ASPNETCORE_IGNITE_ENDPOINT instead of being appended to them.
        services.Configure<IgniteClientOptions>(options =>
            {
                if (section.GetSection(nameof(IgniteClientOptions.Endpoints)).GetChildren().Any())
                {
                    options.Endpoints = [];
                }
            }
        );
        services.Configure<IgniteClientOptions>(section);
        // The binder ignores a single value for a list (e.g., Ignite__Endpoints=a:10800,b:10800 in the environment), and
        // the client would connect to the default endpoint without a word.
        services.Configure<IgniteClientOptions>(options =>
            {
                if (section[nameof(IgniteClientOptions.Endpoints)] is { } endpoints &&
                    !string.IsNullOrWhiteSpace(endpoints))
                {
                    options.Endpoints = IgniteClientOptions.SplitEndpoints(endpoints);
                }
            }
        );

        return services;
    }

    /// <summary>Adds a health check that is healthy when the Ignite cluster is reachable and active.</summary>
    public static IHealthChecksBuilder AddIgnite(
        this IHealthChecksBuilder builder,
        string name = "ignite",
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null,
        TimeSpan? timeout = null
    ) => builder.Add(
        new HealthCheckRegistration(
            name,
            sp => new IgniteHealthCheck(
                sp.GetRequiredService<IIgniteManager>(),
                timeout ?? IgniteHealthCheck.DefaultTimeout
            ),
            failureStatus,
            tags
        )
    );

    private sealed class ConfigurationKeysSetup(IServiceProvider serviceProvider)
        : IConfigureOptions<IgniteClientOptions>
    {
        public void Configure(IgniteClientOptions options)
        {
            if (serviceProvider.GetService<IConfiguration>() is { } configuration)
            {
                options.ApplyConfigurationKeys(configuration);
            }
        }
    }
}
