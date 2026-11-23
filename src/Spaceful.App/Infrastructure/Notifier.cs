using System.Runtime.InteropServices;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Spaceful.App.Licensing;
using Spaceful.Core.Diagnostics;

namespace Spaceful.App.Infrastructure;

/// <summary>
/// Tells the user a long scan has finished while Spaceful was in the background (if they allow it in
/// Settings). Packaged builds show a Windows notification; every build flashes the taskbar button.
/// Notifications contain only what the user scanned, never sent anywhere.
/// </summary>
public static partial class Notifier
{
    private static bool _registered;

    public static bool WindowIsActive { get; set; } = true;

    public static void Initialize()
    {
        if (!MicrosoftStoreGateway.HasPackageIdentity())
        {
            return; // unpackaged builds would need registry registration; flash only
        }

        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, _) =>
                App.MainWindow.DispatcherQueue.TryEnqueue(() => App.MainWindow.Activate());
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            Log.Error("notify-register", ex);
        }
    }

    public static void Shutdown()
    {
        if (_registered)
        {
            try
            {
                AppNotificationManager.Default.Unregister();
            }
            catch (COMException)
            {
            }
        }
    }

    public static void ScanFinished(string title, string message)
    {
        if (WindowIsActive || !App.Services.Settings.NotifyWhenScanCompletes)
        {
            return;
        }

        Flash();
        if (!_registered)
        {
            return;
        }

        try
        {
            var notification = new AppNotificationBuilder().AddText(title).AddText(message).BuildNotification();
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            Log.Error("notify-show", ex);
        }
    }

    private static void Flash()
    {
        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = App.Services.WindowHandle(),
            dwFlags = 0x00000002 | 0x0000000C, // FLASHW_TRAY | FLASHW_TIMERNOFG
            uCount = 3,
        };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(ref FLASHWINFO info);
}
