using LCTWorks.Telemetry;
using LCTWorks.WinUI.Helpers;
using LCTWorks.WinUI.Store.Internal;
using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Networking.Connectivity;
using Windows.Services.Store;

namespace LCTWorks.WinUI.Store;

/// <summary>
/// Microsoft Store implementation of <see cref="IStoreService"/> and <see cref="IStoreDebugTools"/>.
/// Register it with <see cref="StoreServiceExtensions.AddStoreService"/>.
/// </summary>
public sealed partial class StoreService : IStoreService, IStoreDebugTools, IDisposable
{
    private static readonly string[] DurableKinds = ["Durable"];

    // Timers can't take very long delays; re-armed on wake-up if needed.
    private static readonly TimeSpan MaxTimerDelay = TimeSpan.FromDays(20);

    private readonly StoreServiceOptions _options;
    private readonly string[] _proAddOnIds;
    private readonly Lock _raiseLock = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly ITelemetryService? _telemetryService;
    private readonly TimeProvider _time;
    private StoreLicenseCache _cache;
    private StoreContext? _context;
    private bool _disposed;
    private int _initialized;
    private AcquisitionStatus _lastRaised;
    private bool _lastRefreshVerified;
    private bool _legacyByLicense;
    private ITimer? _trialTimer;

    public StoreService(StoreServiceOptions options, ITelemetryService? telemetryService = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        _options = options;
        _proAddOnIds = [.. options.AllProAddOnIds];
        _telemetryService = telemetryService;
        _time = options.TimeProvider ?? TimeProvider.System;
        if (options.WindowHandleProvider != null)
        {
            StoreContextProvider.WindowHandleProvider = options.WindowHandleProvider;
        }

        _cache = LocalSettingsHelper.ReadSetting<StoreLicenseCache>(options.LicenseCacheSettingsKey) ?? new StoreLicenseCache();
        _debugSettings = LoadDebugSettings();
        _lastRaised = Evaluate();
    }

    /// <inheritdoc/>
    public event EventHandler<AcquisitionStatus>? AcquisitionChanged;

    /// <inheritdoc/>
    public AcquisitionStatus Current => Evaluate();

    /// <inheritdoc/>
    public bool HasProAccess => Current.HasProAccess;

    private DateTimeOffset Now => _time.GetLocalNow();

    public void Dispose()
    {
        lock (_raiseLock)
        {
            // The DI container may dispose this instance once per registered interface.
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            _trialTimer?.Dispose();
            _trialTimer = null;
        }

        NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged;
        _context?.OfflineLicensesChanged -= OnOfflineLicensesChanged;
        // _refreshLock is intentionally not disposed: a refresh or purchase may still be in flight at shutdown,
        // and it never allocates a wait handle here.
    }

    /// <inheritdoc/>
    public async Task<string> GetDiagnosticsReportAsync()
    {
        var builder = new StringBuilder();

        var current = Current;
        var cache = _cache;
        builder.AppendLine("ACQUISITION");
        builder.AppendLine($"State: {current.State} | FromCache: {current.IsFromCache} | LastVerified: {current.LastVerified}");
        builder.AppendLine($"Trial expiration: {current.TrialExpiration} | Cutover: {_options.LegacyCutoverDate?.ToString() ?? "none"}");
        builder.AppendLine($"Pro add-ons: {string.Join(", ", _proAddOnIds)}");
        builder.AppendLine($"Cache: AddOn={cache.HasProAddOn} Legacy={cache.IsLegacyOwner} LegacyLicenseSeen={cache.LegacyLicenseSeenAt} Trial={cache.TrialExpiration} LatestObserved={cache.LatestObservedTime}");
        builder.AppendLine();

        var ctx = GetStoreContext();
        if (ctx == null)
        {
            builder.AppendLine("StoreContext is null");
            return builder.ToString();
        }

        var license = await ctx.GetAppLicenseAsync();
        builder.AppendLine("LICENSE");
        builder.AppendLine($"Active: {license.IsActive} | Trial: {license.IsTrial} | Expires: {license.ExpirationDate} | Sku: {license.SkuStoreId}");
        foreach (var addOn in license.AddOnLicenses.Values)
        {
            builder.AppendLine($"AddOn: {addOn.SkuStoreId} | Active: {addOn.IsActive}");
        }
        builder.AppendLine();

        var app = await ctx.GetStoreProductForCurrentAppAsync();
        if (app.ExtendedError != null || app.Product == null)
        {
            builder.AppendLine($"Product query failed: {app.ExtendedError?.Message}");
            return builder.ToString();
        }

        var prod = app.Product;
        builder.AppendLine("PRODUCT");
        builder.AppendLine($"{prod.Title} | {prod.ProductKind} | {prod.Language} | {prod.Price.FormattedPrice}");
        builder.AppendLine($"In user collection: {prod.IsInUserCollection}");
        builder.AppendLine();

        builder.AppendLine("SKUS");
        foreach (var item in prod.Skus)
        {
            builder.AppendLine($"{item.Title} | IsTrial: {item.IsTrial} | {item.Price.FormattedPrice}");
            builder.AppendLine($"In user collection: {item.IsInUserCollection} | Acquired: {item.CollectionData?.AcquiredDate} | End: {item.CollectionData?.EndDate}");
            builder.AppendLine();
        }

        builder.AppendLine("ADDONS");
        var addons = await ctx.GetAssociatedStoreProductsAsync(DurableKinds);
        if (addons?.Products != null)
        {
            CacheProPrice(addons.Products.Values);
            foreach (var addOn in addons.Products.Values)
            {
                builder.AppendLine($"{addOn.StoreId} | {addOn.Title} | In user collection: {addOn.IsInUserCollection}");
            }
        }

        return builder.ToString();
    }

    /// <inheritdoc/>
    public async Task InitializeAsync()
    {
        if (Interlocked.Exchange(ref _initialized, 1) == 0)
        {
            var ctx = GetStoreContext();
            if (ctx != null)
            {
                _context = ctx;
                ctx.OfflineLicensesChanged += OnOfflineLicensesChanged;
            }
            NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
        }

        await RefreshAsync();
    }

    /// <inheritdoc/>
    public async Task<AcquisitionStatus> RefreshAsync()
    {
        await _refreshLock.WaitAsync();
        try
        {
            var ctx = GetStoreContext();
            if (IsSimulatingOffline)
            {
                // Debug tools: behave as if the Store can't be reached, cached data only.
                _lastRefreshVerified = false;
            }
            else if (ctx != null)
            {
                _lastRefreshVerified = await QueryStoreAsync(ctx);
            }
        }
        catch (Exception ex)
        {
            _lastRefreshVerified = false;
            _telemetryService?.LogAndTrackError(GetType(), ex);
        }
        finally
        {
            _refreshLock.Release();
        }

        return RaiseIfChanged();
    }

    private static bool IsOnline()
    {
        try
        {
            var level = NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel();
            return level == NetworkConnectivityLevel.InternetAccess;
        }
        catch
        {
            return false;
        }
    }

    private AcquisitionStatus Evaluate()
    {
        if (TryGetSimulatedStatus(out var simulated))
        {
            return simulated;
        }
        return StoreLicenseRules.Evaluate(_cache, _legacyByLicense, !_lastRefreshVerified, Now, _options.LegacyCutoverDate);
    }

    private StoreContext? GetStoreContext()
    {
        var context = StoreContextProvider.GetContext(out var error);
        if (error != null)
        {
            _telemetryService?.LogAndTrackError(GetType(), error);
        }
        return context;
    }

    private async void OnNetworkStatusChanged(object sender)
    {
        try
        {
            // Only re-check if the last attempt couldn't reach the Store.
            if (_disposed || _lastRefreshVerified || !IsOnline())
            {
                return;
            }
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            _telemetryService?.LogAndTrackError(GetType(), ex);
        }
    }

    private async void OnOfflineLicensesChanged(StoreContext sender, object args)
    {
        try
        {
            if (!_disposed)
            {
                await RefreshAsync();
            }
        }
        catch (Exception ex)
        {
            _telemetryService?.LogAndTrackError(GetType(), ex);
        }
    }

    /// <summary>
    /// Returns true if the Store was reached and the result is authoritative.
    /// </summary>
    private async Task<bool> QueryStoreAsync(StoreContext ctx)
    {
        var cache = _cache.Clone();
        var cutover = _options.LegacyCutoverDate;

        // 1. App license: served from the local license cache, works offline.
        var license = await ctx.GetAppLicenseAsync();
        var addOnFromLicense = license?.AddOnLicenses?.Values
            .Any(l => l.IsActive && StoreLicenseRules.IsAddOnSku(l.SkuStoreId, _proAddOnIds)) == true;
        AppLicenseSnapshot? licenseSnapshot = license == null
            ? null
            : new AppLicenseSnapshot(license.IsActive, license.IsTrial, license.ExpirationDate, addOnFromLicense);
        _legacyByLicense = StoreLicenseRules.ApplyAppLicense(cache, licenseSnapshot, Now, cutover);

        // 2. Online queries: acquisition dates and the user's add-on collection.
        var verified = false;
        var product = await ctx.GetStoreProductForCurrentAppAsync();
        if (product?.ExtendedError == null && product?.Product != null)
        {
            var skus = product.Product.Skus
                .Where(s => s.IsInUserCollection)
                .Select(s => new AppSkuSnapshot(
                    IsInUserCollection: true,
                    IsTrial: s.IsTrial,
                    IsCollectionTrial: s.CollectionData?.IsTrial == true,
                    AcquiredDate: s.CollectionData?.AcquiredDate,
                    EndDate: s.CollectionData?.EndDate))
                .ToList();
            StoreLicenseRules.ApplyAppSkus(cache, skus, Now, cutover);

            var collection = await ctx.GetUserCollectionAsync(DurableKinds);
            if (collection?.ExtendedError == null && collection?.Products != null)
            {
                CacheProPrice(collection.Products.Values);

                var addOnInCollection = collection.Products.Values
                    .Any(p => p.IsInUserCollection && StoreLicenseRules.IsAddOnProduct(p.StoreId, _proAddOnIds));
                StoreLicenseRules.ApplyAddOnCollection(cache, addOnFromLicense, addOnInCollection, _purchaseGraceUntil, Now);
                verified = true;
            }
            else if (collection?.ExtendedError != null)
            {
                _telemetryService?.LogAndTrackError(GetType(), collection.ExtendedError);
            }
        }
        else if (product?.ExtendedError != null && IsOnline())
        {
            // Offline errors are expected; only report errors while online.
            _telemetryService?.LogAndTrackError(GetType(), product.ExtendedError);
        }

        _cache = cache;
        SaveCache(cache);
        return verified;
    }

    private AcquisitionStatus RaiseIfChanged()
    {
        AcquisitionStatus current;
        bool changed;
        lock (_raiseLock)
        {
            current = Evaluate();
            ScheduleTrialExpirationCheck(current);

            changed = current.State != _lastRaised.State
                || current.TrialExpiration != _lastRaised.TrialExpiration
                || current.IsFromCache != _lastRaised.IsFromCache;
            if (changed)
            {
                _lastRaised = current;
            }
        }
        if (changed)
        {
            AcquisitionChanged?.Invoke(this, current);
        }
        return current;
    }

    private void SaveCache(StoreLicenseCache? cache)
        => LocalSettingsHelper.SaveSetting(_options.LicenseCacheSettingsKey, cache);

    private void ScheduleTrialExpirationCheck(AcquisitionStatus status)
    {
        _trialTimer?.Dispose();
        _trialTimer = null;

        if (_disposed || status.GetTrialTimeLeft(Now) is not { } left || left <= TimeSpan.Zero)
        {
            return;
        }

        var due = left < MaxTimerDelay ? left + TimeSpan.FromSeconds(1) : MaxTimerDelay;
        _trialTimer = _time.CreateTimer(_ => RaiseIfChanged(), null, due, Timeout.InfiniteTimeSpan);
    }
}