using System.Windows;
using System.Windows.Threading;
using Wpf.Ui.Appearance;

namespace CleanHS.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApplicationThemeManager.ApplySystemTheme();
        DispatcherUnhandledException += OnUnhandled;
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CleanHS", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.txt"), $"[{DateTime.Now:s}] {e.Exception}{Environment.NewLine}");
        }
        catch { }
        MessageBox.Show(e.Exception.Message, "CleanHS", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
