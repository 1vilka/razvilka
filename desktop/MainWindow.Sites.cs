using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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

/// <summary>Свои правила для сайтов: без VPN, через VPN или заблокировать.</summary>
public partial class MainWindow
{
    private static readonly (string Route, string Name, string Color)[] Routes =
        [("direct", "Без VPN", "Green"), ("proxy", "Через VPN", "AccentLight"), ("block", "Заблокирован", "Red")];

    private StackPanel siteList = new();
    private string? shownSites;

    private void AddSites()
    {
        var input = new TextBox { AcceptsReturn = false };
        AutomationProperties.SetName(input, "Адрес сайта");
        var hint = Line("Например, site.ru", "Muted");
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(16, 14, 0, 0);
        input.TextChanged += (_, _) => hint.IsVisible = string.IsNullOrEmpty(input.Text);
        // Список, скопированный столбиком, поле в одну строку обрезало бы до первого адреса
        input.PastingFromClipboard += async (_, e) =>
        {
            e.Handled = true;
            if (Clipboard == null || await Clipboard.TryGetTextAsync() is not { } text) return;
            input.SelectedText = string.Join(", ", text.Split('\r', '\n').Where(line => line.Trim().Length > 0));
        };
        var error = Line("", "Red");
        error.Margin = new Thickness(2, 8, 0, 0);
        error.IsVisible = false;

        var buttons = new UniformGrid { Rows = 1, Margin = new Thickness(-3, 10, -3, 0) };
        foreach (var (route, name, color) in Routes)
        {
            var button = new Button
            {
                Theme = ThemeOf("CardButton"), Margin = new Thickness(3, 0, 3, 0), Padding = new Thickness(4, 9, 4, 9),
                Content = new TextBlock { Text = route == "block" ? "Запретить" : name, Foreground = Paint(color), FontSize = 14, TextAlignment = TextAlignment.Center }
            };
            button.Click += async (_, _) => await Add(route);
            buttons.Children.Add(button);
        }
        input.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await Add("direct"); } };

        var via = new Button { Theme = ThemeOf("LinkButton"), Content = "Через определённый сервер…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-14, 4, 0, 0) };
        via.IsVisible = ManyServers;
        via.Click += (_, _) => OpenRoutes("Через какой сервер?", ServerRoutes(null), Add);

        siteList = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        shownSites = null;
        SubContent.Children.Add(Card(
            new TextBlock { Text = "Свои правила", Classes = { "heading" }, FontSize = 20 },
            new TextBlock
            {
                Text = "Введите сайт и выберите, как его открывать. Правило действует и на поддомены. Можно несколько через запятую",
                Classes = { "small" }, Margin = new Thickness(0, 4, 0, 10)
            },
            new Grid { Children = { input, hint } }, error, buttons, via, siteList));
        ShowSites();

        async Task Add(string route)
        {
            error.IsVisible = false;
            try
            {
                await service.Do("site", new JsonObject { ["address"] = input.Text, ["route"] = route });
                input.Clear();
            }
            catch (ServiceException e)
            {
                error.Text = e.Message;
                error.IsVisible = true;
            }
            input.Focus();
        }
    }

    private void ShowSites()
    {
        List<Site> sites = status?.sites ?? [];
        var key = string.Join("\n", sites.Select(s => s.route + s.address + RouteLook(s.route)));
        if (key == shownSites) return; // состояние приходит часто, а открытое меню строки закрываться не должно
        shownSites = key;
        siteList.Children.Clear();
        // Последние добавленные сверху
        foreach (var site in Enumerable.Reverse(sites)) siteList.Children.Add(SiteRow(site));
    }

    private Button SiteRow(Site site)
    {
        var (row, mark) = RouteRow(Readable(site.address));
        var (name, color) = RouteLook(site.route);
        mark(name, color);
        row.Click += (_, _) => OpenRoutes(site.address,
            Routes.Where(r => r.Route != site.route).Select(r => (r.Route == "block" ? "Запретить" : r.Name, "Text", r.Route))
                .Concat(ManyServers ? ServerRoutes(site.route) : []).Append(("Удалить правило", "Red", "")),
            route => service.Do("site", new JsonObject { ["address"] = site.address, ["route"] = route }));
        return row;
    }

    /// <summary>xn--… обратно в кириллицу.</summary>
    private static string Readable(string address)
    {
        try { return address.Contains("xn--") && !address.Contains(":") ? new IdnMapping().GetUnicode(address) : address; }
        catch (System.ArgumentException) { return address; }
    }
}
