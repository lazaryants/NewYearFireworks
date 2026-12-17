using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Text.RegularExpressions;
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
    // Manual network troubleshooting. Only explicit user-initiated HTTPS tests.
    // No timers, process inspection, VPN classification or telemetry.
    internal sealed class NetworkLabWindow : Window
    {
        private readonly TextBox report;
        private readonly TextBox changes;
        private readonly TabControl tabs;
        private string previousSnapshot;
        private string previousTime;
        private readonly Button capture;
        private readonly Button export;
        private readonly TextBlock status;

        public NetworkLabWindow()
        {
            Title = "Arena76 Network Lab 0.3 — локальная диагностика";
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
                Text = "Network Lab 0.3",
                FontSize = 25,
                FontWeight = FontWeights.SemiBold
            });
            header.Children.Add(new TextBlock
            {
                Text = "Ручной снимок сетевого окружения этого компьютера. Данные остаются в окне до явного сохранения. Снимок не делает внешних запросов. HTTPS-тест запускается отдельно вручную.",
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
            changes = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(8),
                Text = "Сделайте два снимка для сравнения."
            };
            tabs = new TabControl();
            tabs.Items.Add(new TabItem { Header = "Полный снимок", Content = report });
            tabs.Items.Add(new TabItem { Header = "Изменения", Content = changes });
            tabs.Items.Add(new TabItem { Header = "HTTPS-тест", Content = CreateProbePanel() });
            root.Children.Add(tabs);
            Content = root;
        }


        private static UIElement CreateProbePanel()
        {
            var panel = new DockPanel { Margin = new Thickness(10), LastChildFill = true };
            var top = new StackPanel();
            top.Children.Add(new TextBlock
            {
                Text = "Введите URL собственного HTTPS-сервера, возвращающего IP адрес запроса обычным текстом. Сервер увидит адрес соединения. Никакие снимки сети, ключи или другие данные ему не отправляются.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
            });
            var url = new TextBox { Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(5) };
            top.Children.Add(new TextBlock { Text = "URL тестового сервера (HTTPS):" });
            top.Children.Add(url);
            top.Children.Add(new TextBlock
            {
                Text = "Используются системные настройки прокси .NET/Windows (возможна обработка PAC/WPAD). Семейство IP определяется по ответу, не принудительно. Редиректы запрещены.",
                TextWrapping = TextWrapping.Wrap
            });
            var run = new Button { Content = "Выполнить один HTTPS-тест", Margin = new Thickness(0, 8, 0, 8), Padding = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left };
            top.Children.Add(run);
            DockPanel.SetDock(top, Dock.Top);
            panel.Children.Add(top);
            var results = new TextBox
            {
                IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"), FontSize = 13,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(6)
            };
            var save = new Button { Content = "Сохранить HTTPS-тесты TXT…", Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = false };
            DockPanel.SetDock(save, Dock.Bottom);
            panel.Children.Add(save);
            panel.Children.Add(results);
            save.Click += (sender, args) =>
            {
                var dialog = new SaveFileDialog { Filter = "Текстовый файл (*.txt)|*.txt", DefaultExt = ".txt", AddExtension = true, FileName = "https-tests-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt" };
                if (dialog.ShowDialog() != true) return;
                try { File.WriteAllText(dialog.FileName, results.Text, new UTF8Encoding(true)); }
                catch (Exception ex) { MessageBox.Show("Не удалось сохранить: " + ex.Message); }
            };
            run.Click += async (sender, args) =>
            {
                Uri target;
                if (!Uri.TryCreate(url.Text.Trim(), UriKind.Absolute, out target)
                    || target.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(target.UserInfo)
                    || !string.IsNullOrEmpty(target.Query) || !string.IsNullOrEmpty(target.Fragment))
                {
                    MessageBox.Show("Укажите HTTPS URL без учётных данных, параметров запроса и фрагмента.");
                    return;
                }
                run.IsEnabled = false;
                url.IsEnabled = false;
                try
                {
                    string result = await Task.Run(() => ProbeAsync(target));
                    results.AppendText(result + Environment.NewLine + Environment.NewLine);
                    results.ScrollToEnd();
                    save.IsEnabled = true;
                }
                finally { run.IsEnabled = true; url.IsEnabled = true; }
            };
            return panel;
        }

        private static async Task<string> ProbeAsync(Uri target)
        {
            var output = new StringBuilder();
            output.AppendLine("Time: " + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
            output.AppendLine("Target: " + target.AbsoluteUri);
            output.AppendLine("Proxy policy: Windows system settings");
            var watch = Stopwatch.StartNew();
            try
            {
                using (var handler = new HttpClientHandler
                {
                    UseProxy = true, Proxy = WebRequest.GetSystemWebProxy(),
                    AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
                })
                using (var client = new HttpClient(handler))
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                {
                    client.Timeout = TimeSpan.FromSeconds(15);
                    using (var response = await client.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    {
                        output.AppendLine("HTTP: " + (int)response.StatusCode);
                        output.AppendLine("Headers elapsed: " + watch.ElapsedMilliseconds + " ms");
                        response.EnsureSuccessStatusCode();
                        using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        {
                            var buffer = new byte[129];
                            int total = 0;
                            while (total < buffer.Length)
                            {
                                int read = await stream.ReadAsync(buffer, total, buffer.Length - total, timeout.Token).ConfigureAwait(false);
                                if (read == 0) break;
                                total += read;
                            }
                            IPAddress address;
                            string value = Encoding.UTF8.GetString(buffer, 0, total).Trim();
                            if (total >= buffer.Length || !IPAddress.TryParse(value, out address))
                                output.AppendLine("Response is not a plain IP address (max 128 bytes).");
                            else
                            {
                                output.AppendLine("Server-reported IP: " + address);
                                output.AppendLine("Reported address family: " + address.AddressFamily);
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { output.AppendLine("Test failed: " + ex.GetBaseException().Message); }
            output.AppendLine("Total elapsed: " + watch.ElapsedMilliseconds + " ms");
            output.AppendLine("Only this request; not a VPN peer or other application's connection.");
            return output.ToString();
        }

        private async Task CaptureAsync()
        {
            capture.IsEnabled = false;
            export.IsEnabled = false;
            status.Text = "Чтение локальных параметров Windows…";
            try
            {
                string current = await Task.Run(() => ReadSnapshot());
                string time = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz");
                changes.Text = previousSnapshot == null
                    ? "Первый снимок. Сделайте следующий для сравнения."
                    : "Previous: " + previousTime + Environment.NewLine + "Current: " + time
                        + Environment.NewLine + CompareSnapshots(previousSnapshot, current);
                previousSnapshot = current;
                previousTime = time;
                report.Text = "Arena76 Network Lab 0.3 — manual local snapshot" + Environment.NewLine
                    + "Time: " + time + Environment.NewLine + current;
                report.ScrollToHome();
                changes.ScrollToHome();
                export.IsEnabled = true;
                status.Text = "Снимок готов. Вкладка «Изменения» сравнивает его с предыдущим. Сохранение — только вручную.";
            }
            catch (Exception ex)
            {
                export.IsEnabled = !string.IsNullOrEmpty(report.Text);
                status.Text = "Не удалось получить новый снимок: " + ex.Message;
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
            output.AppendLine("[Interfaces]");
            output.AppendLine("Interfaces: " + interfaces.Length);
            output.AppendLine("Types are reported by Windows, not a VPN detection result.");
            output.AppendLine();

            foreach (var nic in interfaces)
            {
                output.AppendLine(new string('=', 65));
                output.AppendLine("[Adapter: " + nic.Name + "]");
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
            output.AppendLine("[IPv4 routes]");
            output.AppendLine(ReadLocalCommand("route.exe", "PRINT -4"));
            output.AppendLine("[IPv6 routes]");
            output.AppendLine(ReadLocalCommand("route.exe", "PRINT -6"));
            output.AppendLine("[Current user proxy settings]");
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", false))
                {
                    if (key == null) output.AppendLine("Internet Settings key unavailable.");
                    else
                    {
                        output.AppendLine("ProxyEnable: " + RegistryValue(key, "ProxyEnable"));
                        output.AppendLine("ProxyServer: " + RegistryValue(key, "ProxyServer"));
                        output.AppendLine("ProxyOverride: " + RegistryValue(key, "ProxyOverride"));
                        // Do not display PAC URLs: they may contain private tokens or paths.
                        output.AppendLine("AutoConfigURL configured: " +
                            (!string.IsNullOrWhiteSpace(Convert.ToString(key.GetValue("AutoConfigURL"))) ? "yes" : "no"));
                        output.AppendLine("AutoDetect value (if present): " + RegistryValue(key, "AutoDetect"));
                    }
                }
            }
            catch (Exception ex) { output.AppendLine("Proxy settings unavailable: " + ex.Message); }
            output.AppendLine("Registry values are not proof of effective proxy use; PAC/WPAD not evaluated.");
            output.AppendLine("[WinHTTP proxy]");
            output.AppendLine(ReadLocalCommand("netsh.exe", "winhttp show proxy"));
            return output.ToString();
        }

        private static string RegistryValue(RegistryKey key, string name)
        {
            object value = key.GetValue(name);
            if (value == null) return "(not set)";
            // Mask URI user-info if present in a manually configured proxy string.
            return Regex.Replace(Convert.ToString(value, CultureInfo.InvariantCulture),
                @"(?i)(?:[^;\s=:/]+:[^;\s@/]+@)", "[redacted]@");
        }

        private static string ReadLocalCommand(string executable, string arguments)
        {
            try
            {
                // route.exe and netsh.exe do not necessarily use the same output encoding.
                // The Windows 11 test showed UTF-8 from netsh and OEM from route.
                var encoding = string.Equals(executable, "netsh.exe", StringComparison.OrdinalIgnoreCase)
                    ? Encoding.UTF8
                    : Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                var start = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, executable),
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = encoding,
                    StandardErrorEncoding = encoding
                };
                using (var process = Process.Start(start))
                {
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    var stderr = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(5000))
                    {
                        try { process.Kill(); } catch (InvalidOperationException) { }
                        return "Command timed out.";
                    }
                    if (!Task.WaitAll(new Task[] { stdout, stderr }, 2000))
                        return "Command output timed out.";
                    if (process.ExitCode != 0)
                        return "Command failed (" + process.ExitCode + "): " + stderr.Result.Trim();
                    return stdout.Result.TrimEnd();
                }
            }
            catch (Exception ex) { return "Command unavailable: " + ex.Message; }
        }

        private static SortedSet<string> ComparableLines(string snapshot)
        {
            var lines = new SortedSet<string>(StringComparer.Ordinal);
            string section = "";
            foreach (string raw in snapshot.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                string line = Regex.Replace(raw.Trim(), @"\s+", " ");
                if (line.Length == 0 || line.All(c => c == '=' || c == '-')) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line;
                    lines.Add(section);
                }
                else lines.Add(section + " " + line);
            }
            return lines;
        }

        private static string CompareSnapshots(string previous, string current)
        {
            var before = ComparableLines(previous);
            var after = ComparableLines(current);
            var removed = before.Except(after).ToArray();
            var added = after.Except(before).ToArray();
            var text = new StringBuilder();
            text.AppendLine("Line comparison; not a semantic route comparison.");
            text.AppendLine("Removed: " + removed.Length + "; Added: " + added.Length);
            if (removed.Length == 0 && added.Length == 0)
                text.AppendLine("No differences in displayed values.");
            foreach (string line in removed) text.AppendLine("- " + line);
            foreach (string line in added) text.AppendLine("+ " + line);
            return text.ToString();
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
                File.WriteAllText(dialog.FileName, report.Text + Environment.NewLine + "[Comparison]" + Environment.NewLine + changes.Text, new UTF8Encoding(true));
                status.Text = "Снимок сохранён. Перед передачей файла проверьте адреса и имена интерфейсов.";
            }
            catch (Exception ex)
            {
                status.Text = "Не удалось сохранить: " + ex.Message;
            }
        }
    }
}
