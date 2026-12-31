using System.Windows;
using System.Windows.Threading;

namespace WEXGuard.EfiDownloader;

public static class Program
{
    public static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WEXGuardManager", "ui_error.log");

    public static void WriteError(string where, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, "[" + DateTime.Now.ToString("O") + "] " + where + "\r\n" + ex + "\r\n\r\n");
        }
        catch { }
    }

    [STAThread]
    public static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (s, e) =>
        {
            WriteError("DispatcherUnhandledException", e.Exception);
            e.Handled = true;
            MessageBox.Show("界面遇到一个小错误（已记录到日志），主流程不受影响。\n" + e.Exception.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        };
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            WriteError("UnhandledException", (Exception)e.ExceptionObject);
        app.Run(new MainWindow());
    }
}
