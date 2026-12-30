using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Razvilka;

/// <summary>Панель внизу, меню «Ещё» и компактный режим: узкое окно, в панели только значки.</summary>
public partial class MainWindow
{
    private readonly Dictionary<Page, Button> tabs = [];
    private readonly List<TextBlock> labels = [];
    private readonly List<Button> menuItems = [];
    private Button more = null!, refreshItem = null!, modeItem = null!;
    private bool? shownFilled;
    private Color shownBar;
    private bool compact = File.Exists(CompactMark);

    // Как и цвет, у каждого пользователя свой. Есть файл — режим компактный
    private static string CompactMark => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Razvilka", "compact");

    private void BuildNav()
    {
        PowerPill.CornerRadius = new CornerRadius(32);
        AddTab(Page.Home, "Главная", "Power");
        AddTab(Page.Servers, "Серверы", "Globe");
        AddTab(Page.Direct, "Правила", "Fork");
        AddTab(Page.Traffic, "Трафик", "Bars");
        more = Item("Ещё", "More", "Tab", out var text);
        labels.Add(text);
        Tabs.Children.Add(more);
        more.Click += (_, _) => ShowSheet("Ещё", menuItems, true);

        AddItem("Проверка связи", "Pulse", (_, _) => Open(Page.Check));
        AddItem("Не работает?", "Question", (_, _) => Open(Page.Help));
        AddItem("Раздать VPN", "Share", (_, _) => Open(Page.Share));
        AddItem("ИИ-агенты", "Terminal", (_, _) => Open(Page.Agent));
        AddItem("Цвет программы", "Drop", (_, _) => Open(Page.Color));
        AddItem("Обновления", "Download", (_, _) => Open(Page.Update));
        refreshItem = AddItem("Проверить серверы", "Again", OnRefresh);
        modeItem = AddItem("Компактный режим", "Narrow", OnSwitchMode);

        void AddTab(Page target, string title, string icon)
        {
            var tab = tabs[target] = Item(title, icon, "Tab", out var label);
            labels.Add(label);
            tab.Click += (_, _) => Open(target);
            Tabs.Children.Add(tab);
        }

        Button AddItem(string title, string icon, EventHandler<RoutedEventArgs> click)
        {
            var item = Item(title, icon, "Plain", out _);
            item.Click += (_, _) => CloseSheet();
            item.Click += click;
            menuItems.Add(item);
            return item;
        }
    }

    private Button Item(string title, string icon, string style, out TextBlock label)
    {
        var path = new Avalonia.Controls.Shapes.Path { Classes = { "icon" }, Data = (Geometry)this.FindResource(icon)! };
        label = new TextBlock { Text = title, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var item = new Button
        {
            Theme = ThemeOf(style), HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { new Viewbox { Width = 20, Height = 20, Child = path }, label }
            }
        };
        path.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, item.GetObservable(ForegroundProperty));
        AutomationProperties.SetName(item, title);
        return item;
    }

    /// <summary>Цвет расходится от кнопки включения. На других экранах её нет, тогда от «Главной» в панели.</summary>
    private void Spread(bool on, TimeSpan time)
    {
        Control from = page != Page.Home ? tabs[Page.Home] : compact ? PowerPill : PowerButton;
        Fill.Turn(on, new Rect(from.TranslatePoint(default, Fill) ?? default, from.Bounds.Size), time);
    }

    /// <summary>С включённым VPN цвет заливает всё окно.</summary>
    private void RenderNav(bool on)
    {
        var time = TimeSpan.FromMilliseconds(shownFilled != null && on != shownFilled && IsVisible && Motion.On ? 800 : 0);
        if (on != shownFilled)
        {
            Spread(on, time);
            shownFilled = on;
            Scheme.Current.Apply(on);
        }
        // Панель непрозрачная: без этого она посветлела бы раньше фона
        if (Scheme.Live["Bar"].Color is var color && color != shownBar)
        {
            shownBar = color;
            NavBar.Transitions = [new Avalonia.Animation.BrushTransition { Property = Border.BackgroundProperty, Duration = time, Easing = new Avalonia.Animation.Easings.CubicEaseInOut() }];
            NavBar.Background = new SolidColorBrush(color);
        }
        BackButton.IsVisible = page is Page.Link or Page.Code; // остальные экраны есть в панели
        refreshItem.IsVisible = status?.Ready() == true;
        Tabs.IsEnabled = status != null;
        var current = page is Page.Link or Page.Code ? Page.Servers : page;
        foreach (var item in tabs) Mark(item.Value, item.Key == current);
        Mark(more, !tabs.ContainsKey(current));

        void Mark(Button tab, bool selected)
        {
            tab.Background = selected ? Brushes.White : Brushes.Transparent;
            tab.Foreground = Paint(selected ? "PickText" : "Text");
        }
    }

    private void ApplyMode()
    {
        MinWidth = compact ? 380 : 760;
        Width = compact ? 420 : 960;
        MinHeight = 600;
        Place();
    }

    private void Place()
    {
        foreach (var label in labels) label.IsVisible = !compact;
        foreach (var tab in Tabs.Children) ToolTip.SetTip((Control)tab, compact ? AutomationProperties.GetName((Control)tab) : null);
        AutomationProperties.SetName(modeItem, compact ? "Широкое окно" : "Компактный режим");
        ((TextBlock)((StackPanel)modeItem.Content!).Children[1]).Text = compact ? "Широкое окно" : "Компактный режим";
        SubTitle.FontSize = compact ? 34 : 48;
        Stage.IsVisible = !compact;
        PowerPill.IsVisible = compact;
        StateTitle.FontSize = compact ? 48 : 72;
        StateTitle.LineHeight = compact ? 52 : 76;
        Cards.MaxWidth = compact ? 1000 : 440;
        Cards.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        Cards.Width = compact ? double.NaN : 400;
        // В компактном окне карточки прижаты к панели внизу, в широком идут сразу за надписью
        HomePage.RowDefinitions[2].Height = new GridLength(compact ? 1.4 : 0, GridUnitType.Star);
        HomePage.RowDefinitions[4].Height = new GridLength(compact ? 0 : 1, GridUnitType.Star);
    }

    private void OnSwitchMode(object? sender, RoutedEventArgs e)
    {
        compact = !compact;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CompactMark)!);
            if (compact) File.WriteAllText(CompactMark, "");
            else File.Delete(CompactMark);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } // режим останется до закрытия
        WindowState = WindowState.Normal;
        // Середина окна остаётся на месте, но левый край не уходит за экран. Wayland двигать окна не даёт
        var middle = Position.X + (int)(Bounds.Width * RenderScaling / 2);
        ApplyMode();
        var left = Screens.ScreenFromWindow(this)?.WorkingArea.X ?? 0;
        Position = new PixelPoint(Math.Max(left, middle - (int)(Width * RenderScaling / 2)), Position.Y);
        Render();
    }
}
