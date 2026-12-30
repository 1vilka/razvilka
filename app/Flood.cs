using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Razvilka;

/// <summary>Цвет включённого VPN. Расходится от кнопки по всему окну, повторяя её форму, а при выключении стягивается обратно.</summary>
public class Flood : FrameworkElement
{
    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(
        nameof(Brush), typeof(Brush), typeof(Flood), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(Flood), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private Point center;
    private double half; // у вытянутой кнопки: половина прямой части
    private bool moving, filled;
    private int run;

    public Brush? Brush { get => (Brush?)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }
    private double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    public void Turn(bool on, Rect button, TimeSpan time)
    {
        double w = ActualWidth, h = ActualHeight;
        center = new Point(button.X + button.Width / 2, button.Y + button.Height / 2);
        half = Math.Max(0, (button.Width - button.Height) / 2);
        var hidden = Math.Max(0, button.Height / 2 - 4); // целиком за кнопкой
        var far = Math.Sqrt(Math.Pow(Math.Max(center.X, w - center.X) - half, 2) + Math.Pow(Math.Max(center.Y, h - center.Y), 2));
        var start = moving ? Radius : on ? hidden : far; // передумали на полпути — продолжаем с этого места
        filled = on;
        moving = time > TimeSpan.Zero;
        var mine = ++run;
        var move = new DoubleAnimation(start, on ? far : hidden, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        move.Completed += (_, _) =>
        {
            if (mine != run) return;
            moving = false;
            InvalidateVisual();
        };
        BeginAnimation(RadiusProperty, move);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext to)
    {
        var all = new Rect(RenderSize);
        if (!moving)
        {
            if (filled) to.DrawRectangle(Brush, null, all);
            return;
        }
        to.PushClip(new RectangleGeometry(all));
        to.DrawRoundedRectangle(Brush, null, new Rect(center.X - half - Radius, center.Y - Radius, (half + Radius) * 2, Radius * 2), Radius, Radius);
        to.Pop();
    }
}
