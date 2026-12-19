using System.IO;
using System.Windows;
using OasisManager.Infrastructure;

namespace OasisManager.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            try { File.AppendAllText(Path.Combine(AppPaths.Root, "manager-crash.log"), $"{DateTime.UtcNow:O} {args.Exception.GetType().Name}: {Secrets.Redact(args.Exception.Message)}{Environment.NewLine}{Secrets.Redact(args.Exception.StackTrace)}{Environment.NewLine}"); } catch { }
            MessageBox.Show("OasisManager encountered an unexpected error. A sanitized crash report was saved locally.", "OasisManager", MessageBoxButton.OK, MessageBoxImage.Error);
        };
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
