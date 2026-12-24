using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace BandHop;

public partial class App : Application
{
    private EventWaitHandle showRequest;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // A second launch brings the open window forward instead of starting another copy.
        showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\BandHop.Show", out bool first);
        if (!first)
        {
            showRequest.Set();
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(showRequest, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, Timeout.Infinite, false);
        SetCurrentProcessExplicitAppUserModelID("BandHop.Desktop");
        MainWindow = new BandWindow();
        MainWindow.Show();
    }

    private void ShowWindow()
    {
        if (MainWindow == null) return;
        if (MainWindow.WindowState == WindowState.Minimized) MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
}
