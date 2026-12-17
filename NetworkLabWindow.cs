using System;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace NewYearFireworks
{
    // Manual, local-only network troubleshooting. No remote requests, timers,
    // process inspection, VPN classification, endpoint discovery or telemetry.
    internal sealed class NetworkLabWindow : Window
    {
        private readonly TextBox report;
        private readonly Button capture;
        private readonly Button export;
        private readonly TextBlock status;

        public NetworkLabWindow()
        {
            Title = "Arena76 Network Lab 0.1 — локальная диагностика";
            Width = 900;
            Height = 650;
            MinWidth = 450;
            MinHeight = 340;
            MaxWidth = SystemParameters.WorkArea.Width;
            MaxHeight = SystemParameters.WorkArea.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            header.Children.Add(new TextBlock
            {
                Text = "Network Lab 0.1",
                FontSize = 25,
                FontWeight = FontWeights.SemiBold
            });
            header.Children.Add(new TextBlock
            {
                Text = "Ручной снимок сетевого окружения этого компьютера. Данные остаются в окне до явного сохранения. Внешних запросов и фонового сбора нет.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            });
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            status = new TextBlock
            {
                Text = "Нажмите «Снимок сети».",
                TextWrapping = TextWrapping.Wrap
            };
            footer.Children.Add(status);
            var controls = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            capture = new Button { Content = "Снимок сети", Padding = new Thickness(15, 7, 15, 7), Margin = new Thickness(0, 0, 8, 5) };
            export = new Button { Content = "Сохранить TXT…", Padding = new Thickness(15, 7, 15, 7), Margin = new Thickness(0, 0, 8, 5), IsEnabled = false };
            var close = new Button { Content = "Закрыть", Padding = new Thickness(15, 7, 15, 7), Margin = new Thickness(0, 0, 0, 5) };
            capture.Click += async (sender, args) => await CaptureAsync();
            export.Click += (sender, args) => SaveReport();
            close.Click += (sender, args) => Close();
            controls.Children.Add(capture);
            controls.Children.Add(export);
            controls.Children.Add(close);
            footer.Children.Add(controls);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            report = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(8)
            };
            root.Children.Add(report);
            Content = root;
        }

        private async Task CaptureAsync()
        {
            capture.IsEnabled = false;
            export.IsEnabled = false;
            status.Text = "Чтение локальных параметров Windows…";
            try
            {
                report.Text = await Task.Run(() => ReadSnapshot());
                report.ScrollToHome();
                export.IsEnabled = true;
                status.Text = "Снимок готов. Новый снимок заменит предыдущий в окне; сохраните его при необходимости.";
            }
            catch (Exception ex)
            {
                report.Text = "";
                status.Text = "Не удалось получить снимок: " + ex.Message;
            }
            finally
            {
                capture.IsEnabled = true;
            }
        }

        private static string JoinValues(System.Collections.Generic.IEnumerable<string> items)
        {
            var values = items.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
            return values.Length == 0 ? "—" : string.Join(", ", values);
        }

        private static string ReadSnapshot()
        {
            var output = new StringBuilder();
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            output.AppendLine("Arena76 Network Lab 0.1 — manual local snapshot");
            output.AppendLine("Time: " + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
            output.AppendLine("Interfaces: " + interfaces.Length);
            output.AppendLine("Types are reported by Windows, not a VPN detection result.");
            output.AppendLine();

            foreach (var nic in interfaces)
            {
                output.AppendLine(new string('=', 65));
                output.AppendLine("Name: " + nic.Name);
                output.AppendLine("Description: " + nic.Description);
                output.AppendLine("Type: " + nic.NetworkInterfaceType);
                output.AppendLine("Status: " + nic.OperationalStatus);
                try
                {
                    var properties = nic.GetIPProperties();
                    output.AppendLine("IPv4: " + JoinValues(properties.UnicastAddresses
                        .Where(x => x.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                        .Select(x => x.Address.ToString())));
                    output.AppendLine("IPv6: " + JoinValues(properties.UnicastAddresses
                        .Where(x => x.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
                        .Select(x => x.Address.ToString())));
                    output.AppendLine("Gateways: " + JoinValues(properties.GatewayAddresses.Select(x => x.Address.ToString())));
                    output.AppendLine("DNS: " + JoinValues(properties.DnsAddresses.Select(x => x.ToString())));
                }
                catch (Exception ex)
                {
                    output.AppendLine("Adapter properties unavailable: " + ex.Message);
                }
                output.AppendLine();
            }
            return output.ToString();
        }

        private void SaveReport()
        {
            var dialog = new SaveFileDialog
            {
                Title = "Сохранить локальный снимок сети",
                Filter = "Текстовый файл (*.txt)|*.txt",
                DefaultExt = ".txt",
                AddExtension = true,
                FileName = "network-snapshot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt",
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                File.WriteAllText(dialog.FileName, report.Text, new UTF8Encoding(true));
                status.Text = "Снимок сохранён. Перед передачей файла проверьте адреса и имена интерфейсов.";
            }
            catch (Exception ex)
            {
                status.Text = "Не удалось сохранить: " + ex.Message;
            }
        }
    }
}
