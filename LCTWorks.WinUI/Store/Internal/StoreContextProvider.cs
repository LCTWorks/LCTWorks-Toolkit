using LCTWorks.WinUI.Extensions;
using Microsoft.UI.Xaml;
using System;
using System.Threading;
using Windows.Services.Store;

namespace LCTWorks.WinUI.Store.Internal;

/// <summary>
/// Single <see cref="StoreContext"/> shared by <see cref="StoreService"/> and <see cref="Helpers.EngagementHelper"/>,
/// so license events, caches and the dialog parent window are consistent across the app.
/// </summary>
internal static class StoreContextProvider
{
    private static readonly Lock _lock = new();
    private static StoreContext? _context;
    private static bool _windowInitialized;

    /// <summary>
    /// Overrides how the parent window of Store dialogs is found. Defaults to the <see cref="IAppExtended"/> main window.
    /// </summary>
    public static Func<nint>? WindowHandleProvider
    {
        get; set;
    }

    /// <summary>
    /// The shared context, for queries that show no UI. Null if the Store isn't available.
    /// </summary>
    public static StoreContext? GetContext(out Exception? error)
    {
        error = null;
        lock (_lock)
        {
            try
            {
                return _context ??= StoreContext.GetDefault();
            }
            catch (Exception ex)
            {
                error = ex;
                return null;
            }
        }
    }

    /// <summary>
    /// The shared context, parented to the app window so it can show Store dialogs (purchase, rate and review).
    /// Desktop apps must do this before any dialog. Null if the Store or the window isn't available.
    /// </summary>
    public static StoreContext? GetContextForDialogs(out Exception? error)
    {
        var context = GetContext(out error);
        if (context == null)
        {
            return null;
        }

        lock (_lock)
        {
            if (_windowInitialized)
            {
                return context;
            }
            try
            {
                var hwnd = WindowHandleProvider?.Invoke() ?? GetMainWindowHandle();
                if (hwnd == 0)
                {
                    error = new InvalidOperationException(
                        "No window to parent Store dialogs. Implement IAppExtended in the App class, or set StoreServiceOptions.WindowHandleProvider.");
                    return null;
                }
                WinRT.Interop.InitializeWithWindow.Initialize(context, hwnd);
                _windowInitialized = true;
                return context;
            }
            catch (Exception ex)
            {
                error = ex;
                return null;
            }
        }
    }

    private static nint GetMainWindowHandle()
    {
        var window = Application.Current?.GetMainWindow();
        return window == null ? 0 : WinRT.Interop.WindowNative.GetWindowHandle(window);
    }
}
