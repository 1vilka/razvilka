using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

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
    private readonly SolidColorBrush bar = new();
    private bool compact = File.Exists(CompactMark);

    // Как и цвет, у каждого пользователя свой. Есть файл — режим компактный
    private static string CompactMark => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Razvilka", "compact");

    private void BuildNav()
    {
        PowerPill.SetValue(Border.CornerRadiusProperty, new CornerRadius(32));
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
        AddItem("Настройки", "Sliders", (_, _) => Open(Page.Color));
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

        Button AddItem(string title, string icon, RoutedEventHandler click)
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
        label = new TextBlock { Text = title, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var item = new Button
        {
            Style = (Style)FindResource(style),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { new Viewbox { Width = 20, Height = 20, Child = new System.Windows.Shapes.Path { Style = (Style)FindResource("Icon"), Data = (Geometry)FindResource(icon) } }, label }
            }
        };
        AutomationProperties.SetName(item, title);
        return item;
    }

    /// <summary>Цвет расходится от кнопки включения. На других экранах её нет, тогда от «Главной» в панели.</summary>
    private void Spread(bool on, TimeSpan time)
    {
        FrameworkElement from = page != Page.Home ? tabs[Page.Home] : compact ? PowerPill : PowerButton;
        Fill.Turn(on, new Rect(from.TranslatePoint(new Point(), Fill), from.RenderSize), time);
    }

    /// <summary>С включённым VPN цвет заливает всё окно.</summary>
    private void RenderNav(bool on)
    {
        var time = TimeSpan.FromMilliseconds(shownFilled != null && on != shownFilled && IsVisible && SystemParameters.ClientAreaAnimation ? 800 : 0);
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
            bar.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(color, time) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut } });
            NavBar.Background = bar;
        }
        BackButton.Visibility = If(page is Page.Link or Page.Code); // остальные экраны есть в панели
        refreshItem.Visibility = If(status?.Ready() == true);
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
        foreach (var label in labels) label.Visibility = If(!compact);
        foreach (var tab in Tabs.Children) ToolTipService.SetToolTip((Button)tab, compact ? AutomationProperties.GetName((Button)tab) : null);
        AutomationProperties.SetName(modeItem, compact ? "Широкое окно" : "Компактный режим");
        ((TextBlock)((StackPanel)modeItem.Content!).Children[1]).Text = compact ? "Широкое окно" : "Компактный режим";
        SubTitle.FontSize = compact ? 34 : 48;
        Stage.Visibility = If(!compact);
        PowerPill.Visibility = If(compact);
        StateTitle.FontSize = compact ? 48 : 72;
        StateTitle.LineHeight = compact ? 52 : 76;
        Cards.MaxWidth = compact ? 1000 : 440;
        Cards.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        Cards.Width = compact ? double.NaN : 400;
        // В компактном окне карточки прижаты к панели внизу, в широком идут сразу за надписью
        HomePage.RowDefinitions[2].Height = new GridLength(compact ? 1.4 : 0, GridUnitType.Star);
        HomePage.RowDefinitions[4].Height = new GridLength(compact ? 0 : 1, GridUnitType.Star);
    }

    private void OnSwitchMode(object sender, RoutedEventArgs e)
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
        // Середина окна остаётся на месте, но левый край не уходит за экран
        var middle = Left + ActualWidth / 2;
        ApplyMode();
        Left = Math.Max(SystemParameters.VirtualScreenLeft, middle - Width / 2);
        Render();
    }
}
