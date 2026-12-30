using System;
using System.Globalization;
using System.Threading.Tasks;

using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Razvilka;

/// <summary>Экран «Трафик»: сколько прошло через VPN и сколько напрямую.</summary>
public partial class MainWindow
{
    private int trafficRun;
    private DateTime adsCopied;

    private async void ShowTraffic()
    {
        var run = ++trafficRun;
        SubContent.Children.Clear();
        // Пока экран открыт, цифры живые
        while (page == Page.Traffic && run == trafficRun)
        {
            if (IsVisible)
            {
                Traffic? traffic = null;
                string? error = null;
                try { traffic = await service.Get<Traffic>("traffic"); }
                catch (ServiceException e) { error = e.Message; }
                if (page != Page.Traffic || run != trafficRun) return;
                SubContent.Children.Clear();
                if (traffic == null) SubContent.Children.Add(Card(Line(error!, "Muted")));
                else
                {
                    SubContent.Children.Add(AdsCard(traffic));
                    var pair = Pair();
                    pair.Children.Add(UsageCard("Сегодня", traffic.today));
                    pair.Children.Add(UsageCard("За 30 дней", traffic.month));
                    SubContent.Children.Add(pair);
                    SubContent.Children.Add(new TextBlock
                    {
                        Text = "Считается, пока VPN включён: скачанное и отправленное вместе. Напрямую идут российские сайты, домашняя сеть и то, что вы сами пустили без VPN",
                        Classes = { "small" }
                    });
                }
            }
            await Task.Delay(2000);
        }
    }

    /// <summary>Сколько рекламы не показали. Выключено — предлагаем включить прямо здесь.</summary>
    private Border AdsCard(Traffic traffic)
    {
        var title = new TextBlock { Text = "Реклама и слежка", Classes = { "heading" }, FontSize = 20 };
        var button = new Button { Theme = ThemeOf("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 4, 0, -8) };
        if (status?.blockAds != true && traffic.month.ads == 0)
        {
            button.Content = "Включить блокировку";
            button.Click += async (_, _) => { await Try(() => service.Do("blockAds", new() { ["enabled"] = true })); if (page == Page.Traffic) ShowTraffic(); };
            return Card(title, new TextBlock { Text = "Сейчас не блокируется", Classes = { "small" }, Margin = new Thickness(0, 6, 0, 0) }, button);
        }
        var month = traffic.month.ads.ToString("N0", Ru);
        var text = $"Razvilka заблокировал рекламу и слежку на моём компьютере. Счётчик за месяц: {month}";
        button.Content = DateTime.UtcNow - adsCopied < TimeSpan.FromSeconds(6) ? "Скопировано, вставьте в любой чат" : "Похвастаться";
        button.Click += async (_, _) =>
        {
            if (Clipboard == null) return;
            await Clipboard.SetTextAsync(text);
            adsCopied = DateTime.UtcNow;
            button.Content = "Скопировано, вставьте в любой чат";
        };
        return Card(title, new TextBlock { Text = month, Classes = { "heading" }, FontSize = 44, Foreground = Paint("AccentLight"), Margin = new Thickness(0, 6, 0, 0) },
            new TextBlock { Text = "Столько раз заблокировано за 30 дней, сегодня: " + traffic.today.ads.ToString("N0", Ru), Classes = { "small" } }, button);
    }

    private Border UsageCard(string title, Usage usage)
    {
        var bar = new Grid { Height = 14, Margin = new Thickness(0, 16, 0, 16) };
        var total = usage.vpn + usage.direct;
        if (total <= 0) bar.Children.Add(Part(Paint("Outline")));
        else
        {
            // Даже крошечная доля видна, если она есть
            foreach (var (value, mark) in new[] { (usage.vpn, Paint("Accent")), (usage.direct, Paint("Direct")) })
            {
                if (value <= 0) continue;
                if (bar.Children.Count > 0) bar.ColumnDefinitions.Add(new ColumnDefinition(2, GridUnitType.Pixel));
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((double)value / total, GridUnitType.Star), MinWidth = 14 });
                var part = Part(mark);
                Grid.SetColumn(part, bar.ColumnDefinitions.Count - 1);
                bar.Children.Add(part);
            }
        }
        var values = new Avalonia.Controls.Primitives.UniformGrid { Rows = 1, Children = { Usage("Через VPN", usage.vpn, Paint("Accent")), Usage("Напрямую", usage.direct, Paint("Direct")) } };
        return Beside(Card(new TextBlock { Text = title, Classes = { "heading" }, FontSize = 20 }, bar, values));

        static Border Part(IBrush brush) => new() { Background = brush, CornerRadius = new CornerRadius(7) };
    }

    private StackPanel Usage(string title, long bytes, IBrush mark) => new()
    {
        Children =
        {
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = mark, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = title, Classes = { "small" } }
                }
            },
            new TextBlock { Text = Size(bytes), Classes = { "heading" }, FontSize = 26, Margin = new Thickness(0, 4, 0, 0) }
        }
    };

    private static string Size(long bytes)
    {
        string[] units = ["КБ", "МБ", "ГБ", "ТБ"];
        var value = bytes / 1024d;
        var unit = 0;
        // 999,96 МБ округлилось бы до «1 000 МБ»
        while (value >= 999.5 && unit < units.Length - 1) { value /= 1024; unit++; }
        return value.ToString(unit < 2 || value >= 100 ? "0" : "0.0", Ru) + " " + units[unit];
    }
}
