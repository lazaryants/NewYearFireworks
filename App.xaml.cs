using System;
using System.Windows;

namespace NewYearFireworks
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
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
