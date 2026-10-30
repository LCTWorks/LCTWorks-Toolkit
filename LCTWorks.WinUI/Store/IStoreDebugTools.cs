using System;
using System.Threading.Tasks;

namespace LCTWorks.WinUI.Store;

/// <summary>
/// Debug-only tools for <see cref="IStoreService"/>. Always registered, so view models can depend on it,
/// but every member is a no-op unless <see cref="StoreServiceOptions.EnableDebugTools"/> is true.
/// </summary>
public interface IStoreDebugTools
{
    /// <summary>
    /// A copy of the current debug settings. Use <see cref="ApplyDebugSettings"/> to change them.
    /// </summary>
    StoreDebugSettings DebugSettings { get; }

    bool IsEnabled { get; }

    /// <summary>
    /// <see cref="StoreServiceOptions.LegacyCutoverDate"/>, for display purposes.
    /// </summary>
    DateTimeOffset? LegacyCutoverDate { get; }

    void ApplyDebugSettings(StoreDebugSettings settings);

    /// <summary>
    /// Wipes the persisted license cache (as on a fresh install) and re-checks the Store.
    /// </summary>
    Task<AcquisitionStatus> ClearLicenseCacheAsync();

    /// <summary>
    /// Human-readable dump of the cache, app license, product, SKUs and add-ons, as reported by the Store.
    /// Works in any build.
    /// </summary>
    Task<string> GetDiagnosticsReportAsync();
}
