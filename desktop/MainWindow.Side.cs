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

/// <summary>Меню слева и компактный режим: узкое окно без него, меню открывается кнопкой.</summary>
public partial class MainWindow
{
    private readonly Dictionary<Page, Button> sidePages = [];
    private Button sideRefresh = null!;
    private bool compact = File.Exists(CompactMark);

    // Как и цвет, у каждого пользователя свой. Есть файл — режим компактный
    private static string CompactMark => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Razvilka", "compact");

    private void BuildSide()
    {
        AddPage(Page.Home, "Главная", "Power");
        AddPage(Page.Servers, "Серверы", "Globe");
        AddPage(Page.Direct, "Сайты и программы", "Funnel");
        AddPage(Page.Traffic, "Расход трафика", "Bars");
        AddPage(Page.Share, "Раздать VPN", "Share");
        AddPage(Page.Check, "Проверка связи", "Pulse");
        AddPage(Page.Help, "Не работает?", "Question");
        AddPage(Page.Agent, "ИИ-агенты", "Terminal");
        AddPage(Page.Color, "Цвет программы", "Drop");
        AddPage(Page.Update, "Обновления", "Download");
        sideRefresh = AddBottom("Проверить серверы", "Again", OnRefresh);
        AddBottom("Компактный режим", "Narrow", OnSwitchMode);

        void AddPage(Page target, string title, string icon)
        {
            var item = sidePages[target] = SideItem(title, icon);
            item.Click += (_, _) => Open(target);
            SidePages.Children.Add(item);
        }

        Button AddBottom(string title, string icon, EventHandler<RoutedEventArgs> click)
        {
            var item = SideItem(title, icon);
            item.Click += click;
            SideBottom.Children.Add(item);
            return item;
        }
    }

    private Button SideItem(string title, string icon)
    {
        var item = new Button
        {
            Theme = ThemeOf("Plain"), Margin = new Thickness(0, 0, 0, 2), HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Viewbox { Width = 20, Height = 20, Child = new Avalonia.Controls.Shapes.Path { Classes = { "icon" }, Data = (Geometry)this.FindResource(icon)! } },
                    new TextBlock { Text = title, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        AutomationProperties.SetName(item, title);
        return item;
    }

    private void RenderSide()
    {
        var shown = !compact;
        Side.IsVisible = shown;
        HomeTop.IsVisible = !shown;
        BackButton.IsVisible = !shown || page is Page.Link or Page.Code; // у нового подключения пункта в меню нет
        sideRefresh.IsVisible = status?.Ready() == true;
        SidePages.IsEnabled = SideBottom.IsEnabled = status != null;
        var current = page is Page.Link or Page.Code ? Page.Servers : page;
        foreach (var item in sidePages)
        {
            // Цвет схемы меняется на ходу, поэтому ссылка на ресурс, а не сама кисть
            if (item.Key == current) item.Value.Bind(BackgroundProperty, this.GetResourceObservable("AccentSoft"));
            else item.Value.Background = Brushes.Transparent;
        }
    }

    private void ApplyMode()
    {
        MinWidth = compact ? 380 : 760;
        Width = compact ? 420 : 960;
        MinHeight = compact ? 600 : 730; // меню слева должно поместиться целиком
    }

    private void OnSwitchMode(object? sender, RoutedEventArgs e)
    {
        MenuButton.Flyout?.Hide();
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
