using System.IO;
using System.Windows;
using OasisManager.Infrastructure;

namespace OasisManager.App;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Directory.CreateDirectory(AppPaths.Root);
        DispatcherUnhandledException += (_, args) =>
        {
            try { File.AppendAllText(Path.Combine(AppPaths.Root, "manager-crash.log"), $"{DateTime.UtcNow:O} {args.Exception.GetType().Name}: {Secrets.Redact(args.Exception.Message)}{Environment.NewLine}{Secrets.Redact(args.Exception.StackTrace)}{Environment.NewLine}"); } catch { }
            args.Handled = true;
            try { MessageBox.Show("OasisManager encountered an unexpected error. A sanitized crash report was saved locally.", "OasisManager", MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
        };
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
