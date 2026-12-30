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
    private void ShowColors()
    {
        SubContent.Children.Clear();
        foreach (var scheme in Scheme.All)
        {
            var selected = scheme == Scheme.Current;
            var mark = new TextBlock { Text = selected ? "Выбрана" : "", Foreground = Paint("PickMuted"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(mark, Dock.Right);
            var row = Choice(new DockPanel
            {
                Children =
                {
                    mark,
                    new Ellipse { Width = 30, Height = 30, Fill = new SolidColorBrush(scheme.Fill), Margin = new Thickness(0, 0, 14, 0) },
                    new TextBlock { Text = scheme.Title, FontSize = 17, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }
                }
            }, selected, () => { scheme.Save(); Recolor(scheme); SubContent.Children[Array.IndexOf(Scheme.All, scheme)].Focus(); });
            AutomationProperties.SetName(row, scheme.Title + (selected ? ", выбрана" : ""));
            SubContent.Children.Add(row);
        }
    }

    internal void Recolor(Scheme scheme)
    {
        scheme.Apply();
        if (page == Page.Color) ShowColors();
        var kind = shownKind ?? "off";
        shownKind = null;
        Animate(kind);
        Render();
    }
}
