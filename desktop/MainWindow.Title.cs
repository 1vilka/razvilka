using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Razvilka;

/// <summary>Своя шапка окна: полосы заголовка нет, кнопки лежат прямо на цвете окна. В macOS кнопки остаются родные, слева.</summary>
public partial class MainWindow
{
    private PointerPressedEventArgs? pressed;

    private void BuildTitle()
    {
        if (OperatingSystem.IsMacOS())
        {
            TitleButtons.IsVisible = false;
            WindowDecorationProperties.SetElementRole(TitleBar, WindowDecorationsElementRole.TitleBar); // таскает окно и ловит двойной щелчок система
            HomePage.Margin = new Thickness(32, 44, 32, 100); // надпись ниже кнопок
            return;
        }
#if !MAC // в версии Avalonia для macOS этого ещё нет
        WindowDrawnDecorations.SetTitleBarDecorations(this, TitleBarDecorations.None); // свои кнопки вместо кнопок Avalonia
#endif
        MinButton.Content = Glyph("M0,5.5 H10");
        CloseButton.Content = Glyph("M0.5,0.5 L9.5,9.5 M9.5,0.5 L0.5,9.5");
        // Таскать начинаем, только когда мышь сдвинулась: иначе система забрала бы её сразу и второй щелчок не дошёл бы
        TitleBar.PointerPressed += (_, e) =>
        {
            pressed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.ClickCount == 1 ? e : null;
            if (e.ClickCount == 2) OnMaximize(this, e);
        };
        TitleBar.PointerMoved += (_, e) =>
        {
            if (pressed == null || Point.Distance(pressed.GetPosition(this), e.GetPosition(this)) < 4) return;
            BeginMoveDrag(pressed);
            pressed = null;
        };
        TitleBar.PointerReleased += (_, _) => pressed = null;
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) PlaceTitle(); };
        PlaceTitle();
    }

    private void PlaceTitle()
    {
        var whole = WindowState == WindowState.Maximized;
        MaxButton.Content = Glyph(whole ? "M0.5,2.5 H7.5 V9.5 H0.5 Z M2.5,2.5 V0.5 H9.5 V7.5 H7.5" : "M0.5,0.5 H9.5 V9.5 H0.5 Z");
        AutomationProperties.SetName(MaxButton, whole ? "Свернуть в окно" : "Развернуть");
    }

    private static Path Glyph(string data) => new() { Data = Geometry.Parse(data), Stroke = Brushes.White, StrokeThickness = 1, Width = 10, Height = 10 };

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object? sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseWindow(object? sender, RoutedEventArgs e) => Close();
}
