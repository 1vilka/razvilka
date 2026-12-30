using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Razvilka;

/// <summary>Меню «Ещё» и выбор, через что пускать сайт или программу: в компактном окне шторка снизу, в широком окошко по центру.</summary>
public partial class MainWindow
{
    private bool sheetOpen;
    private IInputElement? beforeSheet; // куда вернуть фокус

    private void ShowSheet(string title, IEnumerable<Button> items, bool tiles = false)
    {
        if (!sheetOpen) beforeSheet = Keyboard.FocusedElement;
        sheetOpen = true;
        SheetTitle.Text = title;
        SheetItems.Children.Clear();
        PlaceSheet(tiles &= !compact);
        foreach (var item in items)
        {
            item.MinHeight = tiles ? 126 : 54;
            item.Padding = tiles ? new Thickness(20) : new Thickness(16, 0, 16, 0);
            item.Margin = new Thickness(tiles ? 5 : 0);
            item.FontSize = tiles ? 15 : 17;
            item.Background = tiles ? Paint("Card") : Brushes.Transparent;
            item.HorizontalAlignment = HorizontalAlignment.Stretch;
            item.HorizontalContentAlignment = HorizontalAlignment.Left;
            item.SetValue(Border.CornerRadiusProperty, new CornerRadius(tiles ? 24 : 18));
            // Плитка: значок сверху, подпись под ним
            if (item.Content is StackPanel content)
            {
                var icon = (Viewbox)content.Children[0];
                var label = (TextBlock)content.Children[1];
                content.Orientation = tiles ? Orientation.Vertical : Orientation.Horizontal;
                icon.Width = icon.Height = tiles ? 30 : 22;
                icon.HorizontalAlignment = HorizontalAlignment.Left;
                label.Margin = tiles ? new Thickness(0, 16, 0, 0) : new Thickness(16, 0, 0, 0);
                label.TextWrapping = TextWrapping.Wrap;
                label.MinHeight = tiles ? 38 : 0; // место на две строки, иначе значки в ряду стояли бы вразнобой
            }
            SheetItems.Children.Add(item);
        }
        SheetLayer.Visibility = Visibility.Visible;
        SheetLayer.UpdateLayout();
        Slide(compact ? Sheet.ActualHeight : 28, 0, 1, 320, null);
        SheetItems.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private void PlaceSheet(bool tiles)
    {
        SheetItems.Columns = tiles ? 4 : 1;
        Grip.Visibility = If(compact);
        Sheet.VerticalAlignment = compact ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        Sheet.CornerRadius = compact ? new CornerRadius(32, 32, 0, 0) : new CornerRadius(32);
        Sheet.BorderThickness = compact ? new Thickness(1, 1, 1, 0) : new Thickness(1);
        Sheet.Padding = compact ? new Thickness(16, 12, 16, 20) : new Thickness(16, 8, 16, 16);
        Sheet.Margin = compact ? new Thickness(0, 48, 0, 0) : new Thickness(32);
        Sheet.MaxWidth = compact ? 560 : tiles ? 800 : 480;
        SheetTitle.Margin = new Thickness(tiles ? 5 : 16, 16, 16, 12);
    }

    private void CloseSheet()
    {
        if (!sheetOpen) return;
        sheetOpen = false;
        Slide(SheetShift.Y, compact ? Sheet.ActualHeight : 28, 0, 200, () =>
        {
            if (sheetOpen) return; // успели открыть снова
            SheetLayer.Visibility = Visibility.Collapsed;
            SheetItems.Children.Clear();
        });
        beforeSheet?.Focus();
    }

    private void Slide(double from, double to, double shade, int time, Action? done)
    {
        var length = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? time : 0);
        var move = new DoubleAnimation(from, to, length) { EasingFunction = new QuarticEase() };
        if (done != null) move.Completed += (_, _) => done();
        Shade.BeginAnimation(OpacityProperty, new DoubleAnimation(shade, length));
        Sheet.BeginAnimation(OpacityProperty, new DoubleAnimation(compact ? 1 : shade, length));
        SheetShift.BeginAnimation(TranslateTransform.YProperty, move);
    }
}
