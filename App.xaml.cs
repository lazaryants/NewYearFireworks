using System;
using System.Windows;

namespace NewYearFireworks
{
    public partial class App : Application
    {
        private System.Threading.Mutex controllerMutex;
        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            // Explicit diagnostic mode only; no startup registration or background collection.
            if (Array.Exists(e.Args, arg => string.Equals(arg, "--network-lab", StringComparison.OrdinalIgnoreCase)))
            {
                ShutdownMode = ShutdownMode.OnMainWindowClose;
                var lab = new NetworkLabWindow();
                MainWindow = lab;
                lab.Show();
                return;
            }
            if (Array.Exists(e.Args, arg => string.Equals(arg,
                "--remove-autostart", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    StartupTask.RemoveIfPresent();
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    ProgramLog.Write("Uninstall startup cleanup: " + ex);
                    MessageBox.Show("Не удалось удалить задачу автозагрузки. Удалите её в планировщике Windows вручную.\n" + ex.Message,
                        "NewYearFireworks", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown(1);
                }
                return;
            }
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

            bool atLogon = Array.Exists(e.Args, arg => string.Equals(arg, "--autostart", StringComparison.OrdinalIgnoreCase));
            if (!standalone)
            {
                SetCurrentProcessExplicitAppUserModelID("Arena76.NewYearFireworks");
                bool created;
                controllerMutex = new System.Threading.Mutex(false,
                    @"Local\NewYearFireworks-controller", out created);
                if (!created)
                {
                    controllerMutex.Dispose();
                    controllerMutex = null;
                    if (!atLogon) MessageBox.Show("Программа уже запущена. Проверьте значок NewYearFireworks в системном трее.",
                        "NewYearFireworks", MessageBoxButton.OK, MessageBoxImage.Information);
                    Shutdown();
                    return;
                }
            }

            if (standalone)
            {
                ShutdownMode = System.Windows.ShutdownMode.OnLastWindowClose;
                ProgramSettings settings = ProgramSettings.FromArguments(e.Args);
                if (settings.Effect == "Random")
                {
                    int choice = new Random().Next(settings.Brand == "None" ? 9 : 11);
                    settings.Effect = choice < 4 ? "Fireworks" :
                        choice >= 9 ? "Sports" :
                        new[] { "Snow", "Confetti", "GoldenRain", "Santa", "Greeting" }[choice - 4];
                }

                var primary = System.Windows.Forms.Screen.PrimaryScreen;
                var displays = new System.Collections.Generic.List<System.Windows.Forms.Screen>();
                if (settings.Monitor == "All")
                {
                    displays.Add(primary);
                    foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                        if (!screen.Primary) displays.Add(screen);
                }
                else
                {
                    var screen = Array.Find(System.Windows.Forms.Screen.AllScreens,
                        display => display.DeviceName == settings.Monitor);
                    displays.Add(screen ?? primary);
                }
                for (int index = 0; index < displays.Count; index++)
                {
                    var overlay = new MainWindow(settings, displays[index], index == 0);
                    if (index == 0) MainWindow = overlay;
                    overlay.Show();
                }
                return;
            }
            ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose;
            var window = new SettingsWindow();
            MainWindow = window;
            if (atLogon) window.StartAtLogon();
            else window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (controllerMutex != null) controllerMutex.Dispose();
            base.OnExit(e);
        }
    }
}
