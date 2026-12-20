using System;
using System.Threading.Tasks;
using Windows.Services.Store;

namespace LCTWorks.WinUI.Store;

/// <summary>
/// Free / Trial / Pro acquisition state from the Microsoft Store, with an offline cache, and the Pro add-on purchase.
/// Register it with <see cref="StoreServiceExtensions.AddStoreService"/>.
/// </summary>
public interface IStoreService
{
    /// <summary>
    /// Raised when the effective acquisition state changes (refresh, license change, trial expiration).
    /// Not guaranteed to be raised on the UI thread.
    /// </summary>
    event EventHandler<AcquisitionStatus>? AcquisitionChanged;

    /// <summary>
    /// Last known formatted price of the pro add-on (in-memory only), or null if not retrieved yet.
    /// </summary>
    StorePrice? CachedProPrice
    {
        get;
    }

    /// <summary>
    /// Effective acquisition status, evaluated against the current time. Works offline (cached data).
    /// </summary>
    AcquisitionStatus Current
    {
        get;
    }

    bool HasProAccess
    {
        get;
    }

    /// <summary>
    /// Formatted price of the pro add-on in the user's market, with its currency code (e.g. "$4.99 USD").
    /// Served from the in-memory cache when available, unless <paramref name="refresh"/> is true.
    /// Returns the cached value (or null) if the Store can't be reached or the add-on isn't found.
    /// </summary>
    Task<StorePrice?> GetProPriceAsync(bool refresh = false);

    /// <summary>
    /// Gets the formatted Pro subscription price asynchronously.
    /// </summary>
    /// <param name="refresh">Whether to refresh the cached price.</param>
    /// <returns>The formatted Pro subscription price, or <see langword="null"/> if it is unavailable.</returns>
    Task<string?> GetProPriceStringAsync(bool refresh = false);

    /// <summary>
    /// Hooks up license/network change notifications and performs the first refresh.
    /// Safe to call more than once.
    /// </summary>
    Task InitializeAsync();

    /// <summary>
    /// Shows the Store purchase dialog for the pro add-on. Must be called from the UI thread.
    /// </summary>
    Task<ProPurchaseResult> PurchaseProAsync();

    /// <summary>
    /// Queries the Store and updates the cache. Falls back to cached data when offline or on failure.
    /// </summary>
    Task<AcquisitionStatus> RefreshAsync();
}