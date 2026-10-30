using System;

namespace LCTWorks.WinUI.Store;

public enum ProPurchaseResult
{
    Succeeded,
    AlreadyOwned,
    Canceled,
    NetworkError,
    ServerError,
    NotAvailable,
}

/// <summary>
/// Debug tools: how <see cref="IStoreService.PurchaseProAsync"/> behaves.
/// Persisted as a number: don't reorder or renumber the members.
/// </summary>
public enum PurchaseSimulation
{
    /// <summary>
    /// No simulation, goes through the real Store purchase dialog.
    /// </summary>
    RealStore = 0,

    Succeeded = 1,
    AlreadyOwned = 2,
    Canceled = 3,
    NetworkError = 4,
    ServerError = 5,
}

/// <summary>
/// Debug tools settings. Persisted, but only honored when <see cref="StoreServiceOptions.EnableDebugTools"/> is true.
/// </summary>
public class StoreDebugSettings
{
    /// <summary>
    /// Forces this acquisition state. Null uses the real (Store/cache) state.
    /// </summary>
    public AcquisitionState? SimulatedState
    {
        get; set;
    }

    /// <summary>
    /// Trial expiration used when <see cref="SimulatedState"/> is <see cref="AcquisitionState.Trial"/>.
    /// </summary>
    public DateTimeOffset? SimulatedTrialExpiration
    {
        get; set;
    }

    public PurchaseSimulation PurchaseSimulation
    {
        get; set;
    }

    /// <summary>
    /// Skips Store queries so only cached data is used, as if the device had no connection.
    /// </summary>
    public bool SimulateOffline
    {
        get; set;
    }

    public StoreDebugSettings Clone() => (StoreDebugSettings)MemberwiseClone();
}
