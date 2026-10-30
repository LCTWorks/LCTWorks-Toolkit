using System;
using System.Collections.Generic;

namespace LCTWorks.WinUI.Store;

/// <summary>
/// App-specific configuration for <see cref="StoreService"/>.
/// </summary>
public sealed class StoreServiceOptions
{
    /// <summary>
    /// Store id of the durable add-on that unlocks Pro. This is the one offered by
    /// <see cref="IStoreService.PurchaseProAsync"/> and priced by <see cref="IStoreService.GetProPriceAsync"/>. Required.
    /// </summary>
    public string ProAddOnId { get; set; } = string.Empty;

    /// <summary>
    /// Other durable add-on ids that also grant Pro when owned (bundles, older SKUs). Not offered for purchase.
    /// </summary>
    public IList<string> AdditionalProAddOnIds { get; set; } = [];

    /// <summary>
    /// For apps that moved from paid (with trial) to free + pro add-on: the date the free model shipped.
    /// Paid (non-trial) acquisitions of the app before this date are considered Pro, and pending trials are honored.
    /// <list type="bullet">
    /// <item><c>null</c>: the app was never sold, only add-ons grant Pro.</item>
    /// <item><see cref="DateTimeOffset.MaxValue"/>: the app is still sold, buying it grants Pro.</item>
    /// </list>
    /// </summary>
    public DateTimeOffset? LegacyCutoverDate { get; set; }

    /// <summary>
    /// Enables <see cref="IStoreDebugTools"/> (simulated states, purchases and offline mode).
    /// Pass the app's own debug flag: <c>#if DEBUG</c> inside this library is always false in the NuGet package.
    /// </summary>
    public bool EnableDebugTools { get; set; }

    /// <summary>
    /// Local settings key where the license cache is persisted.
    /// Changing it on an app that already shipped loses the offline cache of existing users.
    /// </summary>
    public string LicenseCacheSettingsKey { get; set; } = "StoreLicenseCache";

    /// <summary>
    /// Local settings key where debug settings are persisted.
    /// </summary>
    public string DebugSettingsKey { get; set; } = "StoreDebugSettings";

    /// <summary>
    /// Window handle used to parent Store dialogs (purchase, rate and review).
    /// Defaults to the main window of the app, through <see cref="IAppExtended"/>.
    /// Shared with <see cref="Helpers.EngagementHelper"/>, since the Store context is app-wide.
    /// </summary>
    public Func<nint>? WindowHandleProvider { get; set; }

    /// <summary>
    /// Clock used for license decisions and the trial timer. Defaults to <see cref="TimeProvider.System"/>.
    /// </summary>
    public TimeProvider? TimeProvider { get; set; }

    internal IEnumerable<string> AllProAddOnIds
    {
        get
        {
            yield return ProAddOnId;
            foreach (var id in AdditionalProAddOnIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    yield return id;
                }
            }
        }
    }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(ProAddOnId))
        {
            throw new ArgumentException($"{nameof(StoreServiceOptions)}.{nameof(ProAddOnId)} is required.");
        }
        if (string.IsNullOrWhiteSpace(LicenseCacheSettingsKey) || string.IsNullOrWhiteSpace(DebugSettingsKey))
        {
            throw new ArgumentException($"{nameof(StoreServiceOptions)} settings keys can't be empty.");
        }
    }
}
