using System;

namespace LCTWorks.WinUI.Store;

/// <summary>
/// Persisted in local settings so the acquisition state can be resolved offline.
/// </summary>
/// <remarks>
/// The serialized shape is a compatibility contract with caches already saved by apps:
/// don't rename, remove or change the type of these properties.
/// </remarks>
public class StoreLicenseCache
{
    /// <summary>
    /// A pro add-on was found in the user's licenses on the last successful check.
    /// </summary>
    public bool HasProAddOn
    {
        get; set;
    }

    /// <summary>
    /// The paid app was acquired before the cutover. Sticky: once verified, never revoked by a later failed/partial check.
    /// </summary>
    public bool IsLegacyOwner
    {
        get; set;
    }

    /// <summary>
    /// Last time the Store was successfully queried online.
    /// </summary>
    public DateTimeOffset? LastVerified
    {
        get; set;
    }

    /// <summary>
    /// Latest local time seen during a refresh. Used to detect the clock being set back
    /// (to avoid recording <see cref="LegacyLicenseSeenAt"/> with a fake pre-cutover date).
    /// </summary>
    public DateTimeOffset? LatestObservedTime
    {
        get; set;
    }

    /// <summary>
    /// When an active, non-trial app license was first seen before the cutover (local clock).
    /// Keeps Pro after the cutover for paid users the Store couldn't verify online (offline, or no acquisition date).
    /// Cleared if the Store later reports an acquisition on/after the cutover.
    /// </summary>
    public DateTimeOffset? LegacyLicenseSeenAt
    {
        get; set;
    }

    /// <summary>
    /// Last known trial expiration. Sticky so the promised trial is honored even if the Store
    /// changes how the license is reported once the app becomes free.
    /// </summary>
    public DateTimeOffset? TrialExpiration
    {
        get; set;
    }

    public StoreLicenseCache Clone() => (StoreLicenseCache)MemberwiseClone();
}