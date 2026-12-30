using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Razvilka;

/// <summary>Экран «Трафик»: сколько прошло через VPN и сколько напрямую.</summary>
public partial class MainWindow
{
    private const double ChartHeight = 120;
    private int trafficRun;
    private string? dayShown; // день под указателем: экран перерисовывается каждые две секунды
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
                    if (traffic.days.Count(d => d.vpn + d.direct > 0) > 1) SubContent.Children.Add(DaysCard(traffic));
                    if (traffic.servers.Count > 1) SubContent.Children.Add(ServersCard(traffic));
                    SubContent.Children.Add(new TextBlock
                    {
                        Text = "Считается, пока VPN включён. Напрямую идут российские сайты, домашняя сеть и то, что вы сами пустили без VPN",
                        Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap
                    });
                }
            }
            await Task.Delay(2000);
        }
    }

    /// <summary>Сколько рекламы не показали. Выключено — предлагаем включить прямо здесь.</summary>
    private Border AdsCard(Traffic traffic)
    {
        var title = new TextBlock { Text = "Реклама и слежка", Style = (Style)FindResource("Heading"), FontSize = 20 };
        var button = new Button { Style = (Style)FindResource("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 4, 0, -8) };
        if (status?.blockAds != true && traffic.month.ads == 0)
        {
            button.Content = "Включить блокировку";
            button.Click += async (_, _) => { await Try(() => service.Do("blockAds", new { enabled = true })); if (page == Page.Traffic) ShowTraffic(); };
            return Card(title, new TextBlock { Text = "Сейчас не блокируется", Style = (Style)FindResource("Small"), Margin = new Thickness(0, 6, 0, 0) }, button);
        }
        var month = traffic.month.ads.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"));
        var text = $"Razvilka заблокировал рекламу и слежку на моём компьютере. Счётчик за месяц: {month}";
        button.Content = DateTime.UtcNow - adsCopied < TimeSpan.FromSeconds(6) ? "Скопировано, вставьте в любой чат" : "Похвастаться";
        button.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(text);
                adsCopied = DateTime.UtcNow;
                button.Content = "Скопировано, вставьте в любой чат";
            }
            catch (System.Runtime.InteropServices.ExternalException) { button.Content = "Не получилось, попробуйте ещё раз"; } // буфер занят другой программой
        };
        return Card(title, new TextBlock { Text = month, Style = (Style)FindResource("Heading"), FontSize = 44, Foreground = Paint("AccentLight"), Margin = new Thickness(0, 6, 0, 0) },
            new TextBlock { Text = "Столько раз заблокировано за 30 дней, сегодня: " + traffic.today.ads.ToString("N0", CultureInfo.GetCultureInfo("ru-RU")), Style = (Style)FindResource("Small") }, button);
    }

    private Border UsageCard(string title, Usage usage)
    {
        var bar = new Grid { Height = 14, Margin = new Thickness(0, 16, 0, 16) };
        var total = usage.vpn + usage.direct;
        if (total == 0) bar.Children.Add(Part(Paint("Outline")));
        else
        {
            // Даже крошечная доля видна, если она есть
            foreach (var (value, mark) in new[] { (usage.vpn, Paint("Accent")), (usage.direct, Paint("Direct")) })
            {
                if (value == 0) continue;
                if (bar.Children.Count > 0) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((double)value / total, GridUnitType.Star), MinWidth = 14 });
                var part = Part(mark);
                Grid.SetColumn(part, bar.ColumnDefinitions.Count - 1);
                bar.Children.Add(part);
            }
        }
        var values = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Children = { Usage("Через VPN", usage.vpn, Paint("Accent")), Usage("Напрямую", usage.direct, Paint("Direct")) } };
        var card = new StackPanel { Children = { new TextBlock { Text = title, Style = (Style)FindResource("Heading"), FontSize = 20 }, bar, values } };
        // В записях прошлых версий этого деления нет: неполные цифры только запутали бы
        if (usage.down + usage.up >= total * 0.95 && total > 0)
            card.Children.Add(new TextBlock { Text = $"Скачано {Size(usage.down)}, отправлено {Size(usage.up)}", Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
        return Beside(Card(card));

        static Border Part(Brush brush) => new() { Background = brush, CornerRadius = new CornerRadius(7) };
    }

    /// <summary>Расход по дням столбиками. Наведите на день — внизу его цифры, иначе среднее.</summary>
    private Border DaysCard(Traffic traffic)
    {
        var used = traffic.days.Where(d => d.vpn + d.direct > 0).ToList();
        var max = used.Max(d => d.vpn + d.direct);
        var caption = new TextBlock { Style = (Style)FindResource("Small") };
        var peak = new TextBlock { Text = "Больше всего " + Size(max), Style = (Style)FindResource("Small"), HorizontalAlignment = HorizontalAlignment.Right };
        var values = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        var chart = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = ChartHeight, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var day in traffic.days)
        {
            // Прозрачный фон: наводить можно на весь столбец, а не только на закрашенное
            var column = new Grid { Background = Brushes.Transparent, Tag = day.date };
            var bar = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 24, Margin = new Thickness(1, 0, 1, 0) };
            if (day.direct > 0) bar.Children.Add(Piece(day.direct, Paint("Direct"), true));
            if (day.vpn > 0)
            {
                var piece = Piece(day.vpn, Paint("Accent"), day.direct == 0);
                if (day.direct > 0) piece.Margin = new Thickness(0, 2, 0, 0);
                bar.Children.Add(piece);
            }
            column.Children.Add(bar);
            column.MouseEnter += (_, _) => Show(day.date);
            chart.Children.Add(column);
        }
        chart.MouseLeave += (_, _) => Show(null);
        var axis = new Grid
        {
            Margin = new Thickness(0, 6, 0, 16),
            Children =
            {
                new TextBlock { Text = DayName(traffic.days[0].date), Style = (Style)FindResource("Small") },
                new TextBlock { Text = "Сегодня", Style = (Style)FindResource("Small"), HorizontalAlignment = HorizontalAlignment.Right }
            }
        };
        Show(dayShown);
        return Card(new TextBlock { Text = "По дням", Style = (Style)FindResource("Heading"), FontSize = 20 }, new Grid { Margin = new Thickness(0, 6, 0, 0), Children = { caption, peak } },
            chart, new Border { Height = 1, Background = Paint("Outline") }, axis, values);

        Border Piece(long bytes, Brush brush, bool top) => new()
        {
            Height = Math.Max(2, (ChartHeight - 2) * bytes / max), Background = brush, CornerRadius = top ? new CornerRadius(4, 4, 0, 0) : new CornerRadius(0)
        };

        void Show(string? date)
        {
            dayShown = date;
            var day = traffic.days.Find(d => d.date == date);
            caption.Text = day == null ? "В среднем за день" : DayName(day.date);
            values.Children.Clear();
            values.Children.Add(Usage("Через VPN", day?.vpn ?? used.Sum(d => d.vpn) / used.Count, Paint("Accent")));
            values.Children.Add(Usage("Напрямую", day?.direct ?? used.Sum(d => d.direct) / used.Count, Paint("Direct")));
            foreach (var column in chart.Children.OfType<Grid>()) column.Opacity = day == null || (string?)column.Tag == date ? 1 : 0.4;
        }
    }

    /// <summary>Сколько прошло через каждый сервер. Без имени — то, что к нынешним серверам не отнести.</summary>
    private Border ServersCard(Traffic traffic)
    {
        var card = new StackPanel { Children = { new TextBlock { Text = "По серверам", Style = (Style)FindResource("Heading"), FontSize = 20 }, new TextBlock { Text = "Через VPN за 30 дней", Style = (Style)FindResource("Small"), Margin = new Thickness(0, 6, 0, 0) } } };
        var max = traffic.servers.Max(s => s.vpn);
        foreach (var server in traffic.servers)
        {
            var known = server.name != "";
            var size = new TextBlock { Text = Size(server.vpn), Foreground = Paint("Text") };
            var name = new TextBlock { Text = known ? server.name : "Остальное", Foreground = Paint("Text"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 12, 0) };
            Grid.SetColumn(size, 1);
            var line = new Grid { Margin = new Thickness(0, 14, 0, 6), Children = { name, size } };
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var bar = new Grid { Height = 8, Children = { new Border { Background = Paint(known ? "Accent" : "Muted"), CornerRadius = new CornerRadius(4) } } };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(server.vpn, GridUnitType.Star), MinWidth = 8 });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(max - server.vpn, GridUnitType.Star) });
            card.Children.Add(line);
            card.Children.Add(bar);
        }
        if (traffic.servers.Any(s => s.name == ""))
            card.Children.Add(new TextBlock { Text = "Остальное — удалённые серверы и дни до обновления программы", Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) });
        return Card(card);
    }

    private static string DayName(string date)
    {
        string[] months = ["января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября", "ноября", "декабря"];
        var day = DateTime.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return day.Day + " " + months[day.Month - 1];
    }

    private StackPanel Usage(string title, long bytes, Brush mark) => new()
    {
        Children =
        {
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = mark, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = title, Style = (Style)FindResource("Small") }
                }
            },
            new TextBlock { Text = Size(bytes), Style = (Style)FindResource("Heading"), FontSize = 26, Margin = new Thickness(0, 4, 0, 0) }
        }
    };

    private static string Size(long bytes)
    {
        string[] units = ["КБ", "МБ", "ГБ", "ТБ"];
        var value = bytes / 1024d;
        var unit = 0;
        // 999,96 МБ округлилось бы до «1 000 МБ»
        while (value >= 999.5 && unit < units.Length - 1) { value /= 1024; unit++; }
        return value.ToString(unit < 2 || value >= 100 ? "0" : "0.0", CultureInfo.GetCultureInfo("ru-RU")) + " " + units[unit];
    }
}
