using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Razvilka;

/// <summary>Разные подключения для разного трафика: сайт, программа или весь UDP могут идти через свой сервер.</summary>
public partial class MainWindow
{
    private readonly List<Action> programMarks = []; // обновить подписи у программ, не перестраивая список
    private StackPanel restList = new();
    private string? shownRest;

    /// <summary>Выбирать не из чего — не показываем и выбор.</summary>
    private bool ManyServers => status?.servers.Count > 1 || status?.apps.Count > 0 || status?.tcp != null || status?.udp != null;

    private (string Name, string Color) RouteLook(string route)
    {
        var known = Routes.FirstOrDefault(r => r.Route == route);
        if (known.Route != null) return (known.Name, known.Color);
        var server = status?.servers.Find(s => s.id == route);
        if (server == null) return ("Через VPN", "AccentLight"); // сервера больше нет, правило работает через основной
        return server.replaced ? ($"«{server.name}» не отвечает", "Amber") : ($"Через «{server.name}»", "AccentLight");
    }

    private IEnumerable<(string Text, string Paint, string Route)> ServerRoutes(string? except) =>
        (status?.servers ?? []).Where(s => s.id != except)
            .Select(s => ($"Через «{s.name}»" + (s.details.Length > 0 && s.details != s.name ? " · " + s.details : ""), "Text", s.id));

    private void OpenRoutes(FrameworkElement at, IEnumerable<(string Text, string Paint, string Route)> items, Func<string, Task> choose)
    {
        var menu = new StackPanel();
        var popup = new Popup
        {
            PlacementTarget = at, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, PopupAnimation = PopupAnimation.Fade,
            Child = new Border
            {
                Background = Paint("Solid"), BorderBrush = Paint("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(6),
                Child = new ScrollViewer { MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = menu }
            }
        };
        System.Windows.Documents.TextElement.SetFontFamily(menu, FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(menu, 15);
        foreach (var (text, paint, route) in items)
        {
            var item = new Button { Style = (Style)FindResource("Plain"), Foreground = Paint(paint), Content = new TextBlock { Text = text, MaxWidth = 380, TextTrimming = TextTrimming.CharacterEllipsis } };
            AutomationProperties.SetName(item, text);
            item.Click += async (_, _) =>
            {
                popup.IsOpen = false;
                await Try(() => choose(route));
            };
            menu.Children.Add(item);
        }
        popup.IsOpen = true;
    }

    /// <summary>Строка с подписью справа. Возвращает её и то, чем подпись менять.</summary>
    private (Button Row, Action<string, string> Mark) RouteRow(string title)
    {
        var mark = new TextBlock
        {
            FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis
        };
        DockPanel.SetDock(mark, Dock.Right);
        var row = new Button
        {
            Style = (Style)FindResource("Plain"), HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(-10, 0, -10, 0), Padding = new Thickness(10, 9, 10, 9), ToolTip = title,
            Content = new DockPanel { Children = { mark, new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis } } }
        };
        return (row, (text, color) =>
        {
            mark.Text = text;
            mark.Foreground = Paint(color);
            AutomationProperties.SetName(row, title + ", " + text);
        });
    }

    private void AddRest()
    {
        restList = new StackPanel();
        shownRest = null;
        if (!ManyServers) return;
        SubContent.Children.Add(Card(
            new TextBlock { Text = "Остальной трафик", Style = (Style)FindResource("Heading"), FontSize = 16 },
            new TextBlock
            {
                Text = "Всё, для чего нет своих правил. Если выбранный сервер не ответит, трафик временно пойдёт через основной",
                Style = (Style)FindResource("Small"), Margin = new Thickness(0, 4, 0, 6)
            }, restList));
        ShowRest();
    }

    private void ShowRest()
    {
        var rows = new[] { ("tcp", "Сайты и программы (TCP)", status?.tcp), ("udp", "Звонки, игры, часть видео (UDP)", status?.udp) };
        var key = string.Join("\n", rows.Select(r => r.Item3 + RouteLook(r.Item3 ?? "")));
        if (key == shownRest) return;
        shownRest = key;
        restList.Children.Clear();
        foreach (var (method, title, route) in rows)
        {
            var (row, mark) = RouteRow(title);
            var (name, color) = route == null ? ("Основной сервер", "Muted") : RouteLook(route);
            mark(name, color);
            row.Click += (_, _) => OpenRoutes(row, (route == null ? [] : new[] { ("Основной сервер", "Text", "") }).Concat(ServerRoutes(route)),
                next => service.Do("rest", new { method, route = next }));
            restList.Children.Add(row);
        }
    }

    private string AppRoute(string path) =>
        status?.directApps.Contains(path, StringComparer.OrdinalIgnoreCase) == true ? "direct"
        : status?.apps.Find(a => a.path.Equals(path, StringComparison.OrdinalIgnoreCase))?.route ?? "";

    private Button ProgramRow(InstalledProgram program)
    {
        var (row, mark) = RouteRow(program.Name);
        row.ToolTip = program.Path;
        row.Margin = new Thickness(-6, 0, -6, 0);
        Update();
        programMarks.Add(Update);
        row.Click += (_, _) =>
        {
            var now = AppRoute(program.Path);
            var items = new List<(string, string, string)>();
            if (now != "") items.Add(("Через VPN, как все", "Text", ""));
            if (now != "direct") items.Add(("Без VPN", "Text", "direct"));
            OpenRoutes(row, items.Concat(ServerRoutes(now)), route => service.Do("app", new { address = program.Path, route }));
        };
        return row;

        void Update()
        {
            var route = AppRoute(program.Path);
            var (name, color) = route == "" ? ("Через VPN", "Muted") : RouteLook(route);
            mark(name, color);
        }
    }

    /// <summary>Пришло новое состояние: меняем подписи, а открытые меню и прокрутку не трогаем.</summary>
    private void ShowRoutes()
    {
        ShowSites();
        if (ManyServers) ShowRest();
        foreach (var update in programMarks) update();
    }
}
