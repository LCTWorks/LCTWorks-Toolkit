using LCTWorks.WinUI.Helpers;
using LCTWorks.WinUI.Store.Internal;
using System;
using System.Threading.Tasks;

namespace LCTWorks.WinUI.Store;

/// <summary>
/// Debug tools support. Everything here is a no-op unless <see cref="StoreServiceOptions.EnableDebugTools"/> is true.
/// </summary>
public sealed partial class StoreService
{
    private StoreDebugSettings _debugSettings;

    /// <inheritdoc/>
    public StoreDebugSettings DebugSettings => _debugSettings.Clone();

    public bool IsDebugToolsEnabled => _options.EnableDebugTools;

    bool IStoreDebugTools.IsEnabled => IsDebugToolsEnabled;

    DateTimeOffset? IStoreDebugTools.LegacyCutoverDate => _options.LegacyCutoverDate;

    private bool IsSimulatingOffline => IsDebugToolsEnabled && _debugSettings.SimulateOffline;

    /// <inheritdoc/>
    public void ApplyDebugSettings(StoreDebugSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!IsDebugToolsEnabled)
        {
            return;
        }
        _debugSettings = settings.Clone();
        LocalSettingsHelper.SaveSetting(_options.DebugSettingsKey, _debugSettings);
        RaiseIfChanged();
    }

    /// <inheritdoc/>
    public async Task<AcquisitionStatus> ClearLicenseCacheAsync()
    {
        if (!IsDebugToolsEnabled)
        {
            return Current;
        }

        await _refreshLock.WaitAsync();
        try
        {
            _cache = new StoreLicenseCache();
            _legacyByLicense = false;
            _lastRefreshVerified = false;
            _purchaseGraceUntil = DateTimeOffset.MinValue;
            SaveCache(null);
        }
        finally
        {
            _refreshLock.Release();
        }
        return await RefreshAsync();
    }

    private StoreDebugSettings LoadDebugSettings()
        => IsDebugToolsEnabled
            ? LocalSettingsHelper.ReadSetting<StoreDebugSettings>(_options.DebugSettingsKey) ?? new StoreDebugSettings()
            : new StoreDebugSettings();

    private bool TryGetSimulatedStatus(out AcquisitionStatus status)
    {
        if (!IsDebugToolsEnabled)
        {
            status = AcquisitionStatus.Unknown;
            return false;
        }
        return StoreLicenseRules.TryGetSimulatedStatus(_debugSettings, IsSimulatingOffline, Now, out status);
    }

    private async Task<ProPurchaseResult?> TrySimulatePurchaseAsync()
    {
        if (!IsDebugToolsEnabled || _debugSettings.PurchaseSimulation == PurchaseSimulation.RealStore)
        {
            return null;
        }

        // Roughly mimic the Store dialog round-trip.
        await Task.Delay(TimeSpan.FromSeconds(1.5), _time);

        var result = _debugSettings.PurchaseSimulation switch
        {
            PurchaseSimulation.Succeeded => ProPurchaseResult.Succeeded,
            PurchaseSimulation.AlreadyOwned => ProPurchaseResult.AlreadyOwned,
            PurchaseSimulation.Canceled => ProPurchaseResult.Canceled,
            PurchaseSimulation.NetworkError => ProPurchaseResult.NetworkError,
            _ => ProPurchaseResult.ServerError,
        };

        if (result is ProPurchaseResult.Succeeded or ProPurchaseResult.AlreadyOwned)
        {
            // Reflect the purchase through the simulated state so the real cache stays untouched.
            var settings = _debugSettings.Clone();
            settings.SimulatedState = AcquisitionState.Pro;
            ApplyDebugSettings(settings);
        }
        return result;
    }
}
