using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace Razvilka;

/// <summary>Меню «Ещё» и выбор, через что пускать сайт или программу: в компактном окне шторка снизу, в широком окошко по центру.</summary>
public partial class MainWindow
{
    private bool sheetOpen;
    private IInputElement? beforeSheet; // куда вернуть фокус

    private void ShowSheet(string title, IEnumerable<Button> items, bool tiles = false)
    {
        if (!sheetOpen) beforeSheet = FocusManager?.GetFocusedElement();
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
            item.CornerRadius = new CornerRadius(tiles ? 24 : 18);
            // Плитка: значок сверху, подпись под ним
            if (item.Content is StackPanel { Children: [Viewbox icon, TextBlock label] } content)
            {
                content.Orientation = tiles ? Orientation.Vertical : Orientation.Horizontal;
                icon.Width = icon.Height = tiles ? 30 : 22;
                icon.HorizontalAlignment = HorizontalAlignment.Left;
                label.Margin = tiles ? new Thickness(0, 16, 0, 0) : new Thickness(16, 0, 0, 0);
                label.TextWrapping = TextWrapping.Wrap;
                label.MinHeight = tiles ? 38 : 0; // место на две строки, иначе значки в ряду стояли бы вразнобой
            }
            SheetItems.Children.Add(item);
        }
        if (!SheetLayer.IsVisible)
        {
            Slide(false, 0);
            SheetLayer.IsVisible = true;
            SheetLayer.UpdateLayout();
        }
        // Сначала шторка должна нарисоваться внизу, иначе ей неоткуда выезжать
        Dispatcher.UIThread.Post(() =>
        {
            if (!sheetOpen) return;
            Slide(true, 320);
            if (SheetItems.Children.Count > 0) SheetItems.Children[0].Focus();
        }, DispatcherPriority.Background);
    }

    private void PlaceSheet(bool tiles)
    {
        SheetItems.Columns = tiles ? 4 : 1;
        Grip.IsVisible = compact;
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
        Slide(false, 200);
        DispatcherTimer.RunOnce(() =>
        {
            if (sheetOpen) return; // успели открыть снова
            SheetLayer.IsVisible = false;
            SheetItems.Children.Clear();
        }, TimeSpan.FromMilliseconds(Motion.On ? 200 : 0));
        beforeSheet?.Focus();
    }

    private void Slide(bool up, int time)
    {
        var length = TimeSpan.FromMilliseconds(Motion.On ? time : 0);
        Sheet.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = length, Easing = new QuarticEaseOut() }, new DoubleTransition { Property = OpacityProperty, Duration = length }];
        Shade.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = length }];
        Sheet.RenderTransform = TransformOperations.Parse(up ? "translateY(0px)" : compact ? "translateY(900px)" : "translateY(28px)");
        Sheet.Opacity = up || compact ? 1 : 0;
        Shade.Opacity = up ? 1 : 0;
    }
}
