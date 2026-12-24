using System.Runtime.InteropServices;
using System.Windows;

namespace BandHop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        SetCurrentProcessExplicitAppUserModelID("BandHop.Desktop");
        MainWindow = new BandWindow();
        MainWindow.Show();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
}
