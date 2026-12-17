using System;
using System.IO;
using System.Collections.ObjectModel;
using System.Web.Script.Serialization;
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
            Title = "Arena76 Network Lab 0.5 — локальная диагностика";
            Width = 1160;
            Height = 780;
            MinWidth = 450;
            MinHeight = 340;
            MaxWidth = SystemParameters.WorkArea.Width;
            MaxHeight = SystemParameters.WorkArea.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            header.Children.Add(new TextBlock
            {
                Text = "Network Lab 0.5",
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


        private sealed class ProbeTarget
        {
            public string Name { get; set; }
            public Uri Url { get; set; }
            public string Format { get; set; }
        }

        public sealed class ProbeResult
        {
            public int Series { get; set; }
            public string Experiment { get; set; }
            public string Time { get; set; }
            public string TargetUrl { get; set; }
            public string GeoSource { get; set; }
            public long Milliseconds { get; set; }
            public string Resource { get; set; }
            public string IP { get; set; }
            public string Country { get; set; }
            public string ASN { get; set; }
            public string Organization { get; set; }
            public string HTTP { get; set; }
            public string Elapsed { get; set; }
            public string Status { get; set; }
            public string Detail { get; set; }
        }

        private static UIElement CreateProbePanel()
        {
            var panel = new DockPanel { Margin = new Thickness(10), LastChildFill = true };
            var top = new StackPanel();
            top.Children.Add(new TextBlock
            {
                Text = "Выберите ресурсы. Каждый выбранный сервер получит один обычный HTTPS GET и увидит адрес этого соединения. Снимки, ключи и файлы не отправляются.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6)
            });
            var targets = new[]
            {
                new ProbeTarget { Name = "ipify IPv4", Url = new Uri("https://api.ipify.org/"), Format = "text" },
                new ProbeTarget { Name = "ipify IPv6", Url = new Uri("https://api6.ipify.org/"), Format = "text" },
                new ProbeTarget { Name = "ipify dual-stack", Url = new Uri("https://api64.ipify.org/"), Format = "text" },
                new ProbeTarget { Name = "IPgeo", Url = new Uri("https://api.ipgeo.ru/"), Format = "ipgeo" },
                new ProbeTarget { Name = "WhatIsMyIP.ru", Url = new Uri("https://whatismyip.ru/api/json"), Format = "whatismyip" },
                new ProbeTarget { Name = "ipwho.is (Geo / ASN)", Url = new Uri("https://ipwho.is/?fields=ip,success,message,country,country_code,connection.asn,connection.org,connection.isp"), Format = "ipwho" }
            };
            var checks = new List<CheckBox>();
            var choices = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var target in targets)
            {
                var check = new CheckBox { Content = target.Name, IsChecked = target.Format != "ipwho", ToolTip = target.Url.AbsoluteUri, Margin = new Thickness(0, 0, 14, 4) };
                checks.Add(check);
                choices.Children.Add(check);
            }
            top.Children.Add(choices);
            var experiment = new TextBox { Padding = new Thickness(5), Margin = new Thickness(0, 0, 0, 6), MaxLength = 120 };
            top.Children.Add(new TextBlock { Text = "Название эксперимента (например, контрольное подключение):" });
            top.Children.Add(experiment);
            var custom = new CheckBox { Content = "Свой HTTPS-ресурс (ответ: IP обычным текстом)", Margin = new Thickness(0, 0, 0, 4) };
            var url = new TextBox { Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(5) };
            top.Children.Add(custom);
            top.Children.Add(url);
            top.Children.Add(new TextBlock
            {
                Text = "Системная политика прокси Windows/.NET; редиректы запрещены. Страна и ASN — сведения сервиса, не доказательство местоположения или VPN.",
                TextWrapping = TextWrapping.Wrap
            });
            var run = new Button { Content = "Проверить выбранные ресурсы", Margin = new Thickness(0, 6, 8, 6), Padding = new Thickness(8) };
            var save = new Button { Content = "Сохранить журнал TXT…", Margin = new Thickness(0, 6, 8, 6), Padding = new Thickness(8), IsEnabled = false };
            var controls = new WrapPanel();
            controls.Children.Add(run);
            controls.Children.Add(save);
            var csv = new Button { Content = "Экспорт истории CSV…", Margin = new Thickness(0, 6, 8, 6), Padding = new Thickness(8), IsEnabled = false };
            controls.Children.Add(csv);
            top.Children.Add(controls);
            var state = new TextBlock { Text = "Готово к ручной проверке.", Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
            top.Children.Add(state);
            DockPanel.SetDock(top, Dock.Top);
            panel.Children.Add(top);

            var rows = new ObservableCollection<ProbeResult>();
            var history = new ObservableCollection<ProbeResult>();
            int series = 0;
            var results = new TextBox
            {
                IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
                FontFamily = new FontFamily("Consolas"), FontSize = 12,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(6)
            };
            var views = new TabControl();
            views.Items.Add(new TabItem { Header = "Последняя серия", Content = CreateResultGrid(rows, false) });
            views.Items.Add(new TabItem { Header = "История всех серий", Content = CreateResultGrid(history, true) });
            views.Items.Add(new TabItem { Header = "Журнал", Content = results });
            panel.Children.Add(views);
            csv.Click += (sender, args) =>
            {
                var dialog = new SaveFileDialog { Filter = "CSV для Excel (*.csv)|*.csv", DefaultExt = ".csv", AddExtension = true, FileName = "network-history-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv" };
                if (dialog.ShowDialog() != true) return;
                try { SaveHistoryCsv(dialog.FileName, history); }
                catch (Exception ex) { MessageBox.Show("Не удалось сохранить CSV: " + ex.Message); }
            };
            save.Click += (sender, args) =>
            {
                var dialog = new SaveFileDialog { Filter = "Текстовый файл (*.txt)|*.txt", DefaultExt = ".txt", AddExtension = true, FileName = "https-tests-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt" };
                if (dialog.ShowDialog() != true) return;
                try { File.WriteAllText(dialog.FileName, results.Text, new UTF8Encoding(true)); }
                catch (Exception ex) { MessageBox.Show("Не удалось сохранить: " + ex.Message); }
            };
            run.Click += async (sender, args) =>
            {
                var selected = targets.Where((target, index) => checks[index].IsChecked == true).ToList();
                if (custom.IsChecked == true)
                {
                    Uri target;
                    if (!Uri.TryCreate(url.Text.Trim(), UriKind.Absolute, out target)
                        || target.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(target.UserInfo)
                        || !string.IsNullOrEmpty(target.Query) || !string.IsNullOrEmpty(target.Fragment))
                    {
                        MessageBox.Show("Укажите собственный HTTPS URL без учётных данных, параметров и фрагмента.");
                        return;
                    }
                    selected.Add(new ProbeTarget { Name = "Свой ресурс", Url = target, Format = "text" });
                }
                if (selected.Count == 0) { state.Text = "Выберите хотя бы один ресурс."; return; }
                run.IsEnabled = false;
                save.IsEnabled = false;
                csv.IsEnabled = false;
                experiment.IsEnabled = false;
                choices.IsEnabled = false;
                custom.IsEnabled = false;
                url.IsEnabled = false;
                rows.Clear();
                views.SelectedIndex = 0;
                int number = ++series;
                string name = experiment.Text.Trim();
                if (name.Length == 0) name = "Серия " + number;
                results.AppendText("=== Manual batch " + number + ": " + name + " | " + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz") + " ===" + Environment.NewLine);
                try
                {
                    for (int i = 0; i < selected.Count; i++)
                    {
                        var target = selected[i];
                        state.Text = (i + 1) + "/" + selected.Count + ": " + target.Name;
                        var result = await Task.Run(() => ProbeAsync(target));
                        result.Series = number;
                        result.Experiment = name;
                        rows.Add(result);
                        history.Add(result);
                        results.AppendText(result.Detail + Environment.NewLine + Environment.NewLine);
                        results.ScrollToEnd();
                    }
                    state.Text = "Серия " + number + " завершена. В истории " + history.Count + " результатов. Сохраните CSV или TXT до закрытия окна.";
                }
                catch (Exception ex) { state.Text = "Ошибка проверки: " + ex.Message; }
                finally
                {
                    run.IsEnabled = true; choices.IsEnabled = true; custom.IsEnabled = true; url.IsEnabled = true;
                    save.IsEnabled = results.Text.Length > 0;
                    csv.IsEnabled = history.Count > 0;
                    experiment.IsEnabled = true;
                }
            };
            return panel;
        }

        private static DataGrid CreateResultGrid(ObservableCollection<ProbeResult> rows, bool includeSeries)
        {
            var grid = new DataGrid
            {
                ItemsSource = rows, AutoGenerateColumns = false, IsReadOnly = true,
                CanUserAddRows = false, CanUserDeleteRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                EnableRowVirtualization = true, EnableColumnVirtualization = true,
                AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(245, 248, 252)),
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal
            };
            var columns = new List<string[]>();
            if (includeSeries)
            {
                columns.Add(new[] { "№", "Series" });
                columns.Add(new[] { "Эксперимент", "Experiment" });
                columns.Add(new[] { "Время теста", "Time" });
            }
            columns.AddRange(new[] {
                new[] { "Ресурс", "Resource" }, new[] { "IP", "IP" },
                new[] { "Страна", "Country" }, new[] { "ASN", "ASN" },
                new[] { "Организация", "Organization" }, new[] { "Источник гео", "GeoSource" },
                new[] { "HTTP", "HTTP" }, new[] { "мс", "Milliseconds" }, new[] { "Результат", "Status" }
            });
            foreach (var column in columns)
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = column[0], Binding = new System.Windows.Data.Binding(column[1]),
                    Width = DataGridLength.Auto, MaxWidth = 340
                });
            return grid;
        }

        // CSV: quote every field; keep arbitrary labels and server strings from
        // being interpreted as formulas when opened in spreadsheet software.
        private static string CsvField(string value)
        {
            value = (value ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            string trimmed = value.TrimStart();
            if (trimmed.Length > 0 && "=+-@".IndexOf(trimmed[0]) >= 0)
                value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static void SaveHistoryCsv(string path, IEnumerable<ProbeResult> history)
        {
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            {
                writer.WriteLine(string.Join(";", new[] { "Серия", "Эксперимент", "Время", "Ресурс", "URL", "IP", "Страна", "ASN", "Организация", "Источник гео", "HTTP", "Время, мс", "Результат" }.Select(CsvField)));
                foreach (var row in history)
                    writer.WriteLine(string.Join(";", new[] {
                        row.Series.ToString(CultureInfo.InvariantCulture), row.Experiment, row.Time,
                        row.Resource, row.TargetUrl, row.IP, row.Country, row.ASN, row.Organization,
                        row.GeoSource, row.HTTP, row.Milliseconds.ToString(CultureInfo.InvariantCulture), row.Status
                    }.Select(CsvField)));
            }
        }

        private static string JsonField(IDictionary<string, object> obj, string key)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value) || value == null) return "";
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static async Task<ProbeResult> ProbeAsync(ProbeTarget target)
        {
            var result = new ProbeResult { Resource = target.Name, TargetUrl = target.Url.AbsoluteUri, Time = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"), IP = "—", Country = "—", ASN = "—", Organization = "—", GeoSource = "—", HTTP = "—", Status = "Нет результата" };
            var output = new StringBuilder();
            output.AppendLine("Time: " + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
            output.AppendLine("Target: " + target.Url.AbsoluteUri);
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
                    using (var response = await client.GetAsync(target.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    {
                        result.HTTP = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
                        output.AppendLine("HTTP: " + result.HTTP);
                        output.AppendLine("Headers elapsed: " + watch.ElapsedMilliseconds + " ms");
                        response.EnsureSuccessStatusCode();
                        using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        {
                            var buffer = new byte[target.Format == "text" ? 129 : 16385];
                            int total = 0;
                            while (total < buffer.Length)
                            {
                                int read = await stream.ReadAsync(buffer, total, buffer.Length - total, timeout.Token).ConfigureAwait(false);
                                if (read == 0) break;
                                total += read;
                            }
                            if (total >= buffer.Length) throw new InvalidDataException("Response exceeds allowed size.");
                            string value = Encoding.UTF8.GetString(buffer, 0, total).Trim().TrimStart('\uFEFF');
                            string ip = value;
                            if (target.Format != "text")
                            {
                                var json = new JavaScriptSerializer { MaxJsonLength = 16384, RecursionLimit = 16 }.DeserializeObject(value) as IDictionary<string, object>;
                                if (json == null) throw new InvalidDataException("Expected a JSON object.");
                                ip = JsonField(json, "ip");
                                if (target.Format == "ipgeo")
                                {
                                    result.Country = JsonField(json, "country");
                                    result.GeoSource = string.IsNullOrWhiteSpace(result.Country) ? "Нет геоданных" : "IPgeo";
                                }
                                else if (target.Format == "ipwho")
                                {
                                    object success;
                                    if (!json.TryGetValue("success", out success) || !(success is bool) || !(bool)success)
                                        throw new InvalidDataException("API: " + JsonField(json, "message"));
                                    object connection;
                                    var details = json.TryGetValue("connection", out connection) ? connection as IDictionary<string, object> : null;
                                    result.Country = JsonField(json, "country_code");
                                    if (string.IsNullOrWhiteSpace(result.Country)) result.Country = JsonField(json, "country");
                                    result.ASN = JsonField(details, "asn");
                                    result.Organization = JsonField(details, "org");
                                    if (string.IsNullOrWhiteSpace(result.Organization)) result.Organization = JsonField(details, "isp");
                                    result.GeoSource = "ipwho.is";
                                }
                                else
                                {
                                    object geo;
                                    var details = json.TryGetValue("geo", out geo) ? geo as IDictionary<string, object> : null;
                                    result.Country = JsonField(details, "countryCode");
                                    if (string.IsNullOrWhiteSpace(result.Country)) result.Country = JsonField(details, "country");
                                    result.ASN = JsonField(details, "asn");
                                    result.Organization = JsonField(details, "org");
                                    if (string.IsNullOrWhiteSpace(result.Organization)) result.Organization = JsonField(details, "isp");
                                    string source = JsonField(details, "source");
                                    result.GeoSource = string.IsNullOrWhiteSpace(source) || source == "none" ? "Нет источника гео" : "WhatIsMyIP: " + source;
                                }
                            }
                            IPAddress address;
                            if (!IPAddress.TryParse(ip, out address)) throw new InvalidDataException("Response does not contain a valid IP address.");
                            result.IP = address.ToString();
                            output.AppendLine("Reported address family: " + address.AddressFamily);
                            result.Status = "OK";
                        }
                    }
                }
            }
            catch (OperationCanceledException) { result.Status = "Timeout / отмена"; }
            catch (Exception ex) { result.Status = ex.GetBaseException().Message; }
            if (string.IsNullOrWhiteSpace(result.Country)) result.Country = "—";
            if (string.IsNullOrWhiteSpace(result.ASN)) result.ASN = "—";
            if (string.IsNullOrWhiteSpace(result.Organization)) result.Organization = "—";
            if (result.ASN != "—" && result.ASN.All(char.IsDigit)) result.ASN = "AS" + result.ASN;
            if (result.Country == "—" && result.ASN == "—" && result.Organization == "—" && target.Format != "text") result.GeoSource = "Нет геоданных";
            result.Milliseconds = watch.ElapsedMilliseconds;
            result.Elapsed = result.Milliseconds + " ms";
            output.AppendLine("Server-reported IP: " + result.IP);
            output.AppendLine("Country (service data): " + result.Country);
            output.AppendLine("ASN (service data): " + result.ASN);
            output.AppendLine("Organization (service data): " + result.Organization);
            output.AppendLine("Geo source: " + result.GeoSource);
            output.AppendLine("Result: " + result.Status);
            output.AppendLine("Total elapsed: " + result.Elapsed);
            output.AppendLine("Only this request; not a VPN peer or other application's connection.");
            result.Detail = output.ToString();
            return result;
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
                report.Text = "Arena76 Network Lab 0.5 — manual local snapshot" + Environment.NewLine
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
