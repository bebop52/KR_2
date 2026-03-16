using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace KR_2;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<NetworkInterfaceInfo> _networkInterfaces = new();
    private readonly ObservableCollection<UrlHistoryItem> _urlHistory = new();
    private readonly string _historyFilePath = Path.Combine(AppContext.BaseDirectory, "url_history.json");

    public MainWindow()
    {
        InitializeComponent();

        InterfacesListBox.ItemsSource = _networkInterfaces;
        HistoryListBox.ItemsSource = _urlHistory;

        LoadInterfaces();
        LoadHistory();
    }

    private void RefreshInterfaces_Click(object sender, RoutedEventArgs e)
    {
        LoadInterfaces();
    }

    private void InterfacesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (InterfacesListBox.SelectedItem is not NetworkInterfaceInfo selected)
        {
            InterfaceDetailsTextBox.Text = "Выберите интерфейс для отображения деталей.";
            return;
        }

        var details = new StringBuilder();
        details.AppendLine($"Имя: {selected.Name}");
        details.AppendLine($"Описание: {selected.Description}");
        details.AppendLine($"Тип интерфейса: {selected.InterfaceType}");
        details.AppendLine($"Состояние: {selected.OperationalStatus}");
        details.AppendLine($"Скорость: {FormatSpeed(selected.Speed)}");
        details.AppendLine($"MAC-адрес: {selected.MacAddress}");
        details.AppendLine();
        details.AppendLine("IP-адреса:");

        if (selected.IpAddresses.Count == 0)
        {
            details.AppendLine("  (нет адресов)");
        }
        else
        {
            foreach (var ip in selected.IpAddresses)
            {
                details.AppendLine($"  - {ip}");
            }
        }

        details.AppendLine();
        details.AppendLine($"Маска подсети (IPv4): {selected.SubnetMask ?? "н/д"}");

        InterfaceDetailsTextBox.Text = details.ToString();
    }

    private async void AnalyzeUrl_Click(object sender, RoutedEventArgs e)
    {
        await AnalyzeUrlAsync();
    }

    private async void UrlTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        await AnalyzeUrlAsync();
    }

    private void HistoryListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (HistoryListBox.SelectedItem is not UrlHistoryItem item)
        {
            return;
        }

        UrlTextBox.Text = item.Url;
        _ = AnalyzeUrlAsync();
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        _urlHistory.Clear();
        SaveHistory();
    }

    private async Task AnalyzeUrlAsync()
    {
        var input = UrlTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(input))
        {
            ResultsTextBox.Text = "Введите URL/URI для анализа.";
            return;
        }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri))
        {
            ResultsTextBox.Text = "Некорректный URL. Пример: https://example.com:8080/path?a=1#part";
            return;
        }

        var result = new StringBuilder();
        result.AppendLine("Компоненты URL:");
        result.AppendLine($"Схема (протокол): {uri.Scheme}");
        result.AppendLine($"Хост: {uri.Host}");
        result.AppendLine($"Порт: {uri.Port}");
        result.AppendLine($"Путь: {uri.AbsolutePath}");
        result.AppendLine($"Параметры запроса: {(string.IsNullOrEmpty(uri.Query) ? "(нет)" : uri.Query)}");
        result.AppendLine($"Фрагмент: {(string.IsNullOrEmpty(uri.Fragment) ? "(нет)" : uri.Fragment)}");
        result.AppendLine();

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(uri.Host);
            result.AppendLine("DNS-информация (IP хоста):");

            if (addresses.Length == 0)
            {
                result.AppendLine("  (не найдено адресов)");
            }
            else
            {
                foreach (var address in addresses)
                {
                    result.AppendLine($"  - {address} [{GetAddressType(address)}]");
                }
            }
        }
        catch (Exception ex)
        {
            addresses = Array.Empty<IPAddress>();
            result.AppendLine($"DNS ошибка: {ex.Message}");
        }

        result.AppendLine();

        try
        {
            using var ping = new Ping();
            var target = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();

            if (target is null)
            {
                result.AppendLine("Ping: невозможно выполнить (IP не найден). ");
            }
            else
            {
                var reply = await ping.SendPingAsync(target, 2500);
                if (reply.Status == IPStatus.Success)
                {
                    result.AppendLine($"Ping: доступен ({reply.RoundtripTime} ms)");
                }
                else
                {
                    result.AppendLine($"Ping: недоступен ({reply.Status})");
                }
            }
        }
        catch (Exception ex)
        {
            result.AppendLine($"Ping ошибка: {ex.Message}");
        }

        ResultsTextBox.Text = result.ToString();
        AddHistory(uri.ToString());
    }

    private void LoadInterfaces()
    {
        _networkInterfaces.Clear();

        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            var properties = networkInterface.GetIPProperties();
            var ipAddresses = properties.UnicastAddresses
                .Select(a => a.Address)
                .Where(a => a.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                .Select(a => a.ToString())
                .ToList();

            var ipv4Address = properties.UnicastAddresses
                .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);

            _networkInterfaces.Add(new NetworkInterfaceInfo
            {
                Name = networkInterface.Name,
                Description = networkInterface.Description,
                DisplayName = $"{networkInterface.Name} ({networkInterface.NetworkInterfaceType})",
                InterfaceType = networkInterface.NetworkInterfaceType.ToString(),
                OperationalStatus = networkInterface.OperationalStatus.ToString(),
                Speed = networkInterface.Speed,
                MacAddress = FormatMacAddress(networkInterface.GetPhysicalAddress()),
                IpAddresses = ipAddresses,
                SubnetMask = ipv4Address?.IPv4Mask?.ToString()
            });
        }

        if (_networkInterfaces.Count > 0)
        {
            InterfacesListBox.SelectedIndex = 0;
        }
        else
        {
            InterfaceDetailsTextBox.Text = "Сетевые интерфейсы не найдены.";
        }
    }

    private static string GetAddressType(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return "loopback";
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();

            if (bytes[0] == 10 ||
                (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
                (bytes[0] == 192 && bytes[1] == 168) ||
                (bytes[0] == 169 && bytes[1] == 254))
            {
                return "локальный";
            }

            return "публичный";
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal)
            {
                return "локальный";
            }

            var bytes = address.GetAddressBytes();
            if ((bytes[0] & 0xFE) == 0xFC)
            {
                return "локальный";
            }

            return "публичный";
        }

        return "неизвестно";
    }

    private static string FormatMacAddress(PhysicalAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 0
            ? "н/д"
            : string.Join(":", bytes.Select(b => b.ToString("X2")));
    }

    private static string FormatSpeed(long speed)
    {
        if (speed <= 0)
        {
            return "н/д";
        }

        const double oneMegabit = 1_000_000d;
        const double oneGigabit = 1_000_000_000d;

        if (speed >= oneGigabit)
        {
            return $"{speed / oneGigabit:0.##} Гбит/с";
        }

        return $"{speed / oneMegabit:0.##} Мбит/с";
    }

    private void AddHistory(string url)
    {
        var existing = _urlHistory.FirstOrDefault(item => item.Url.Equals(url, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            _urlHistory.Remove(existing);
        }

        _urlHistory.Insert(0, new UrlHistoryItem
        {
            Url = url,
            CheckedAt = DateTime.Now
        });

        while (_urlHistory.Count > 50)
        {
            _urlHistory.RemoveAt(_urlHistory.Count - 1);
        }

        SaveHistory();
    }

    private void LoadHistory()
    {
        if (!File.Exists(_historyFilePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_historyFilePath);
            var items = JsonSerializer.Deserialize<List<UrlHistoryItem>>(json) ?? new List<UrlHistoryItem>();
            foreach (var item in items.OrderByDescending(i => i.CheckedAt))
            {
                _urlHistory.Add(item);
            }
        }
        catch
        {
            // Игнорируем проблемы чтения истории, чтобы не блокировать запуск приложения.
        }
    }

    private void SaveHistory()
    {
        try
        {
            var json = JsonSerializer.Serialize(_urlHistory, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_historyFilePath, json);
        }
        catch
        {
            // Игнорируем ошибки сохранения истории в демонстрационном приложении.
        }
    }
}

public class NetworkInterfaceInfo
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string InterfaceType { get; set; } = string.Empty;
    public string OperationalStatus { get; set; } = string.Empty;
    public long Speed { get; set; }
    public string MacAddress { get; set; } = string.Empty;
    public string? SubnetMask { get; set; }
    public List<string> IpAddresses { get; set; } = new();
}

public class UrlHistoryItem
{
    public string Url { get; set; } = string.Empty;
    public DateTime CheckedAt { get; set; }
    public string DisplayValue => $"[{CheckedAt:dd.MM.yyyy HH:mm:ss}] {Url}";
}

