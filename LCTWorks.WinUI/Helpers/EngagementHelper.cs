using LCTWorks.WinUI.Store.Internal;
using System;
using System.Threading.Tasks;
using Windows.Services.Store;

namespace LCTWorks.WinUI.Helpers;

public static class EngagementHelper
{
    /// <summary>
    /// Time left in the app's Store trial, or null if the app isn't in an active trial.
    /// For Free/Trial/Pro decisions use <see cref="Store.IStoreService"/> instead, which also works offline.
    /// </summary>
    public static async Task<TimeSpan?> GetRemainingTrialTimeAsync()
    {
        var context = StoreContextProvider.GetContext(out _);
        if (context != null)
        {
            try
            {
                var appLicense = await context.GetAppLicenseAsync();

                return appLicense is { IsActive: true, IsTrial: true }
                    ? appLicense.ExpirationDate - DateTimeOffset.Now
                    : null;
            }
            catch
            {
            }
        }
        return default;
    }

    public static async Task LaunchEmailAsync(string email, string subject, string body = "")
    {
        var scapedSubject = Uri.EscapeDataString(subject);
        var scapedBody = Uri.EscapeDataString(body);
        var content = $"mailto:?to={email}&subject={scapedSubject}&body={scapedBody}";
        await Windows.System.Launcher.LaunchUriAsync(new Uri(content));
    }

    public static async Task<StoreRateAndReviewStatus> LaunchRateAndReviewAsync()
    {
        var context = StoreContextProvider.GetContextForDialogs(out _);
        if (context != null)
        {
            try
            {
                var result = await context.RequestRateAndReviewAppAsync();
                return result?.Status ?? StoreRateAndReviewStatus.Error;
            }
            catch (Exception)
            {
            }
        }
        return StoreRateAndReviewStatus.Error;
    }
}
