using LCTWorks.Telemetry;
using LCTWorks.WinUI.Store.Internal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Services.Store;

namespace LCTWorks.WinUI.Store;

public sealed partial class StoreService
{
    private volatile StorePrice? _proPrice;
    private DateTimeOffset _purchaseGraceUntil = DateTimeOffset.MinValue;

    /// <inheritdoc/>
    public StorePrice? CachedProPrice => _proPrice;

    public async Task<StorePrice?> GetProPriceAsync(bool refresh = false)
    {
        if (!refresh && _proPrice != null)
        {
            return _proPrice;
        }

        var ctx = GetStoreContext();
        if (ctx == null || IsSimulatingOffline)
        {
            return _proPrice;
        }

        try
        {
            var result = await ctx.GetStoreProductsAsync(DurableKinds, new[] { _options.ProAddOnId });
            if (result.ExtendedError != null)
            {
                if (IsOnline())
                {
                    _telemetryService?.LogAndTrackError(GetType(), result.ExtendedError);
                }
                return _proPrice;
            }

            CacheProPrice(result.Products?.Values);
            return _proPrice;
        }
        catch (Exception ex)
        {
            _telemetryService?.LogAndTrackError(GetType(), ex);
            return _proPrice;
        }
    }

    /// <inheritdoc/>
    public async Task<string?> GetProPriceStringAsync(bool refresh = false)
    {
        var storePrice = await GetProPriceAsync(refresh);
        return StoreLicenseRules.FormatPriceWithCurrency(storePrice?.FormattedPrice, storePrice?.CurrencyCode);
    }

    /// <inheritdoc/>
    public async Task<ProPurchaseResult> PurchaseProAsync()
    {
        if (await TrySimulatePurchaseAsync() is { } simulated)
        {
            return simulated;
        }

        try
        {
            // Desktop apps must parent the Store dialog to a window.
            var ctx = StoreContextProvider.GetContextForDialogs(out var error);
            if (ctx == null)
            {
                if (error != null)
                {
                    _telemetryService?.LogAndTrackError(GetType(), error);
                }
                return ProPurchaseResult.NotAvailable;
            }

            var result = await ctx.RequestPurchaseAsync(_options.ProAddOnId);
            if (result.ExtendedError != null && result.Status is not (StorePurchaseStatus.Succeeded or StorePurchaseStatus.AlreadyPurchased or StorePurchaseStatus.NotPurchased))
            {
                _telemetryService?.LogAndTrackError(GetType(), result.ExtendedError);
            }

            var mapped = result.Status switch
            {
                StorePurchaseStatus.Succeeded => ProPurchaseResult.Succeeded,
                StorePurchaseStatus.AlreadyPurchased => ProPurchaseResult.AlreadyOwned,
                StorePurchaseStatus.NotPurchased => ProPurchaseResult.Canceled,
                StorePurchaseStatus.NetworkError => ProPurchaseResult.NetworkError,
                _ => ProPurchaseResult.ServerError,
            };

            if (mapped is ProPurchaseResult.Succeeded or ProPurchaseResult.AlreadyOwned)
            {
                await GrantProAddOnAsync();
            }
            return mapped;
        }
        catch (Exception ex)
        {
            _telemetryService?.LogAndTrackError(GetType(), ex);
            return ProPurchaseResult.ServerError;
        }
    }

    /// <summary>
    /// Stores the pro add-on price if it's among <paramref name="products"/>. Safe to call with any product list.
    /// </summary>
    private void CacheProPrice(IEnumerable<StoreProduct>? products)
    {
        var storePrice = products?
            .FirstOrDefault(p => string.Equals(p.StoreId, _options.ProAddOnId, StringComparison.OrdinalIgnoreCase))?
            .Price;
        _proPrice = storePrice;
    }

    /// <summary>
    /// Unlocks immediately after a purchase (the Store may take a moment to report it), then re-checks in the background.
    /// </summary>
    private async Task GrantProAddOnAsync()
    {
        await _refreshLock.WaitAsync();
        try
        {
            var cache = _cache.Clone();
            cache.HasProAddOn = true;
            _cache = cache;
            _purchaseGraceUntil = Now + StoreLicenseRules.PurchaseGracePeriod;
            SaveCache(cache);
        }
        finally
        {
            _refreshLock.Release();
        }
        RaiseIfChanged();

        _ = Task.Run(async () =>
        {
            try
            {
                // Give the Store time to register the new license before confirming it.
                await Task.Delay(TimeSpan.FromSeconds(5), _time);
                await RefreshAsync();
            }
            catch (Exception ex)
            {
                _telemetryService?.LogAndTrackError(GetType(), ex);
            }
        });
    }
}