using System;
using System.Windows;

namespace NewYearFireworks
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += (sender, args) =>
            {
                ProgramLog.Write("Unhandled UI exception: " + args.Exception);
                // Leave the exception unhandled so the process reports failure.
            };
            AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
                ProgramLog.Write("Unhandled exception: " + args.ExceptionObject);
            bool standalone = Array.Exists(e.Args, arg =>
                arg.StartsWith("--effect=", StringComparison.OrdinalIgnoreCase) ||
                arg.StartsWith("--brand=", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "--mute", StringComparison.OrdinalIgnoreCase));

            ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose;
            Window window = standalone
                ? (Window)new MainWindow(ProgramSettings.FromArguments(e.Args))
                : new SettingsWindow();
            MainWindow = window;
            window.Show();
        }
    }
}
