using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Razvilka;

/// <summary>Экран «Цвет». Выбор применяется сразу, поэтому кнопки «Сохранить» нет.</summary>
public partial class MainWindow
{
    private void OnOpenColor(object? sender, RoutedEventArgs e) { MenuButton.Flyout!.Hide(); Open(Page.Color); }

    private void ShowColors()
    {
        SubContent.Children.Clear();
        foreach (var scheme in Scheme.All)
        {
            var selected = scheme == Scheme.Current;
            var mark = new TextBlock { Text = selected ? "Выбрана" : "", Foreground = Paint("AccentLight"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(mark, Dock.Right);
            var row = new Button
            {
                Theme = ThemeOf("CardButton"), Margin = new Thickness(0, 0, 0, 8),
                Content = new DockPanel
                {
                    Children =
                    {
                        mark,
                        new Ellipse { Width = 30, Height = 30, Fill = new SolidColorBrush(scheme.Accent), Margin = new Thickness(0, 0, 14, 0) },
                        new TextBlock { Text = scheme.Title, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };
            AutomationProperties.SetName(row, scheme.Title + (selected ? ", выбрана" : ""));
            if (selected) row.BorderBrush = Paint("Accent");
            row.Click += (_, _) => { scheme.Save(); Recolor(scheme); SubContent.Children[Array.IndexOf(Scheme.All, scheme)].Focus(); };
            SubContent.Children.Add(row);
        }
    }

    internal void Recolor(Scheme scheme)
    {
        scheme.Apply();
        if (page == Page.Color) ShowColors();
    }
}
