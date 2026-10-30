using System;
using System.Collections.Generic;
using System.Linq;

namespace LCTWorks.WinUI.Store.Internal;

// Note: this file has no WinUI/WinRT dependencies on purpose. It is linked into LCTWorks.WinUI.Tests.
// StoreService maps the Windows.Services.Store results into these snapshots and lets these rules decide.

/// <summary>
/// The app license, as reported by <c>StoreContext.GetAppLicenseAsync</c> (served offline from the local license cache).
/// </summary>
internal readonly record struct AppLicenseSnapshot(bool IsActive, bool IsTrial, DateTimeOffset? ExpirationDate, bool HasProAddOn);

/// <summary>
/// A SKU of the app product, as reported by <c>StoreContext.GetStoreProductForCurrentAppAsync</c> (online only).
/// </summary>
internal readonly record struct AppSkuSnapshot(bool IsInUserCollection, bool IsTrial, bool IsCollectionTrial, DateTimeOffset? AcquiredDate, DateTimeOffset? EndDate);

internal static class StoreLicenseRules
{
    /// <summary>
    /// Allows small clock corrections (NTP sync, time zone/DST changes) without treating them as a rollback.
    /// </summary>
    public static readonly TimeSpan ClockRollbackTolerance = TimeSpan.FromDays(2);

    /// <summary>
    /// Right after a purchase the Store may lag: don't revoke the add-on during this period.
    /// </summary>
    public static readonly TimeSpan PurchaseGracePeriod = TimeSpan.FromHours(24);

    /// <summary>
    /// Store may return default/min dates when it doesn't know the acquisition date.
    /// </summary>
    private static readonly DateTimeOffset MinValidDate = new(2015, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Step 1 of a refresh: applies the local clock and the app license to <paramref name="cache"/>.
    /// Returns true if the license says the app was bought before the cutover ("legacy by license", not persisted as such).
    /// </summary>
    public static bool ApplyAppLicense(StoreLicenseCache cache, AppLicenseSnapshot? license, DateTimeOffset now, DateTimeOffset? cutover)
    {
        // Clock set back since a previous refresh: don't trust the local date for license decisions.
        var clockRolledBack = cache.LatestObservedTime is { } latest && now < latest - ClockRollbackTolerance;
        if (cache.LatestObservedTime is not { } previous || now > previous)
        {
            cache.LatestObservedTime = now;
        }

        if (license is not { } appLicense)
        {
            return false;
        }

        if (appLicense is { IsActive: true, IsTrial: true } && IsValidDate(appLicense.ExpirationDate))
        {
            cache.TrialExpiration = appLicense.ExpirationDate;
        }

        // Before the cutover the app is still paid: an active, non-trial license means it was bought.
        // Persisted so paid users keep Pro after the cutover even if the Store never confirmed the
        // acquisition date online (always offline, or CollectionData missing).
        var legacyByLicense = !clockRolledBack
            && appLicense is { IsActive: true, IsTrial: false }
            && cutover is { } c
            && now < c;
        if (legacyByLicense)
        {
            cache.LegacyLicenseSeenAt ??= now;
        }

        if (appLicense.HasProAddOn)
        {
            cache.HasProAddOn = true;
        }

        return legacyByLicense;
    }

    /// <summary>
    /// Step 2 of a refresh (online): applies acquisition dates and trial periods of the app SKUs in the user's collection.
    /// </summary>
    public static void ApplyAppSkus(StoreLicenseCache cache, IEnumerable<AppSkuSnapshot> skus, DateTimeOffset now, DateTimeOffset? cutover)
    {
        foreach (var sku in skus.Where(s => s.IsInUserCollection))
        {
            if (sku.IsTrial || sku.IsCollectionTrial)
            {
                if (IsValidDate(sku.EndDate) && sku.EndDate > now)
                {
                    cache.TrialExpiration = sku.EndDate;
                }
                continue;
            }
            if (cutover is { } c && IsValidDate(sku.AcquiredDate))
            {
                if (sku.AcquiredDate < c)
                {
                    cache.IsLegacyOwner = true;
                }
                else if (!cache.IsLegacyOwner)
                {
                    // The Store says the app was acquired after the cutover (free app):
                    // a locally recorded pre-cutover license is not valid (e.g. clock was set back).
                    cache.LegacyLicenseSeenAt = null;
                }
            }
        }
    }

    /// <summary>
    /// Step 3 of a refresh (online): the user's add-on collection is authoritative,
    /// so this also handles refunds/revocations, except during the post-purchase grace period.
    /// </summary>
    public static void ApplyAddOnCollection(StoreLicenseCache cache, bool addOnFromLicense, bool addOnInCollection, DateTimeOffset purchaseGraceUntil, DateTimeOffset now)
    {
        cache.HasProAddOn = addOnFromLicense
            || addOnInCollection
            || (cache.HasProAddOn && now < purchaseGraceUntil);
        cache.LastVerified = now;
    }

    public static AcquisitionStatus Evaluate(StoreLicenseCache cache, bool legacyByLicense, bool fromCache, DateTimeOffset now, DateTimeOffset? cutover)
    {
        var legacy = cutover is { } c
            && ((cache.LegacyLicenseSeenAt is { } seen && seen < c)
                || (legacyByLicense && now < c));

        if (cache.HasProAddOn || cache.IsLegacyOwner || legacy)
        {
            return new AcquisitionStatus(AcquisitionState.Pro, null, cache.LastVerified, fromCache);
        }
        if (cache.TrialExpiration is { } exp && exp > now)
        {
            return new AcquisitionStatus(AcquisitionState.Trial, exp, cache.LastVerified, fromCache);
        }
        return new AcquisitionStatus(AcquisitionState.Free, null, cache.LastVerified, fromCache);
    }

    /// <summary>
    /// Debug tools: the forced state, if any. A simulated trial that ran out behaves like a real expired trial.
    /// </summary>
    public static bool TryGetSimulatedStatus(StoreDebugSettings settings, bool simulatingOffline, DateTimeOffset now, out AcquisitionStatus status)
    {
        status = AcquisitionStatus.Unknown;
        if (settings.SimulatedState is not { } state)
        {
            return false;
        }

        DateTimeOffset? expiration = null;
        if (state == AcquisitionState.Trial)
        {
            expiration = settings.SimulatedTrialExpiration;
            if (expiration == null || expiration <= now)
            {
                status = new AcquisitionStatus(AcquisitionState.Free, null, now, false);
                return true;
            }
        }

        status = new AcquisitionStatus(state, expiration, now, simulatingOffline);
        return true;
    }

    /// <summary>
    /// Store's formatted price plus the ISO currency code (e.g. "$4.99 USD", "4,99 € EUR"),
    /// since symbols like "$" are shared by several currencies. The code isn't repeated if already present.
    /// </summary>
    public static string? FormatPriceWithCurrency(string? formattedPrice, string? currencyCode)
    {
        var formatted = formattedPrice?.Trim();
        if (string.IsNullOrEmpty(formatted))
        {
            return null;
        }

        var code = currencyCode?.Trim();
        if (string.IsNullOrEmpty(code) || formatted.Contains(code, StringComparison.OrdinalIgnoreCase))
        {
            return formatted;
        }
        return $"{formatted} {code.ToUpperInvariant()}";
    }

    /// <summary>
    /// Product ids match exactly (case-insensitive).
    /// </summary>
    public static bool IsAddOnProduct(string? storeId, IEnumerable<string> addOnIds)
        => storeId != null && addOnIds.Any(id => string.Equals(storeId, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// License SKU ids look like "{ProductId}/{SkuId}", so they match by prefix.
    /// </summary>
    public static bool IsAddOnSku(string? skuStoreId, IEnumerable<string> addOnIds)
        => skuStoreId != null && addOnIds.Any(id => skuStoreId.StartsWith(id, StringComparison.OrdinalIgnoreCase));

    public static bool IsValidDate(DateTimeOffset? date)
        => date is { } d && d > MinValidDate && d < DateTimeOffset.MaxValue.AddYears(-1);
}
