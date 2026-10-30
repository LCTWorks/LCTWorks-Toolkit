using LCTWorks.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace LCTWorks.WinUI.Store;

public static class StoreServiceExtensions
{
    /// <summary>
    /// Registers <see cref="StoreService"/> as a singleton, exposed as <see cref="IStoreService"/> and <see cref="IStoreDebugTools"/>.
    /// <see cref="ITelemetryService"/> is used for error reporting when registered.
    /// Call <see cref="IStoreService.InitializeAsync"/> once the main window is up.
    /// </summary>
    /// <example>
    /// <code>
    /// services.AddStoreService(o =>
    /// {
    ///     o.ProAddOnId = "9XXXXXXXXXXX";
    ///     o.EnableDebugTools = AppHelper.IsDebugBuild;
    /// });
    /// </code>
    /// </example>
    public static IServiceCollection AddStoreService(this IServiceCollection services, Action<StoreServiceOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        var options = new StoreServiceOptions();
        configure(options);
        options.Validate();

        services.AddSingleton(options);
        services.AddSingleton(sp => new StoreService(options, sp.GetService<ITelemetryService>()));
        services.AddSingleton<IStoreService>(sp => sp.GetRequiredService<StoreService>());
        services.AddSingleton<IStoreDebugTools>(sp => sp.GetRequiredService<StoreService>());
        return services;
    }
}
