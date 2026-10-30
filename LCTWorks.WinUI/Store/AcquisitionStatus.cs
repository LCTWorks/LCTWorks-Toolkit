using System;

namespace LCTWorks.WinUI.Store;

// Note: this file has no WinUI/WinRT dependencies on purpose. It is linked into LCTWorks.WinUI.Tests.

/// <summary>
/// Persisted as a number (debug settings): don't reorder or renumber the members.
/// </summary>
public enum AcquisitionState
{
    /// <summary>
    /// Free tier, limited usage.
    /// </summary>
    Free = 0,

    /// <summary>
    /// Trial started under the old paid model, still within its period. Has pro access until it expires.
    /// </summary>
    Trial = 1,

    /// <summary>
    /// Owns a pro add-on, or acquired the paid app before <see cref="StoreServiceOptions.LegacyCutoverDate"/>.
    /// </summary>
    Pro = 2,
}

public sealed record AcquisitionStatus(
    AcquisitionState State,
    DateTimeOffset? TrialExpiration,
    DateTimeOffset? LastVerified,
    bool IsFromCache)
{
    public static AcquisitionStatus Unknown { get; } = new(AcquisitionState.Free, null, null, true);

    public bool HasProAccess => State != AcquisitionState.Free;

    public bool IsPro => State == AcquisitionState.Pro;

    public bool IsTrial => State == AcquisitionState.Trial;

    /// <summary>
    /// Time left in the trial, against the local clock. Null if not in trial.
    /// </summary>
    public TimeSpan? TrialTimeLeft => GetTrialTimeLeft(DateTimeOffset.Now);

    /// <summary>
    /// Time left in the trial at <paramref name="now"/>. Null if not in trial.
    /// </summary>
    public TimeSpan? GetTrialTimeLeft(DateTimeOffset now)
        => State == AcquisitionState.Trial && TrialExpiration is { } exp
            ? exp - now
            : null;
}
