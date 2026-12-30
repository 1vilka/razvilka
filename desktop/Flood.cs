using System;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Razvilka;

/// <summary>Цвет включённого VPN. Расходится от кнопки по всему окну, повторяя её форму, а при выключении стягивается обратно.</summary>
public class Flood : Control
{
    public static readonly StyledProperty<IBrush?> BrushProperty = AvaloniaProperty.Register<Flood, IBrush?>(nameof(Brush));
    private static readonly StyledProperty<double> RadiusProperty = AvaloniaProperty.Register<Flood, double>(nameof(Radius));

    private Point center;
    private double half; // у вытянутой кнопки: половина прямой части
    private bool moving, filled;
    private int run;

    static Flood() => AffectsRender<Flood>(BrushProperty, RadiusProperty);

    public IBrush? Brush { get => GetValue(BrushProperty); set => SetValue(BrushProperty, value); }
    private double Radius { get => GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    public void Turn(bool on, Rect button, TimeSpan time)
    {
        double w = Bounds.Width, h = Bounds.Height;
        center = new Point(button.X + button.Width / 2, button.Y + button.Height / 2);
        half = Math.Max(0, (button.Width - button.Height) / 2);
        var hidden = Math.Max(0, button.Height / 2 - 4); // целиком за кнопкой
        var far = Math.Sqrt(Math.Pow(Math.Max(center.X, w - center.X) - half, 2) + Math.Pow(Math.Max(center.Y, h - center.Y), 2));
        var start = moving ? Radius : on ? hidden : far; // передумали на полпути — продолжаем с этого места
        filled = on;
        moving = time > TimeSpan.Zero;
        var mine = ++run;
        Transitions = null;
        Radius = start;
        if (moving)
        {
            Transitions = [new DoubleTransition { Property = RadiusProperty, Duration = time, Easing = new CubicEaseInOut() }];
            DispatcherTimer.RunOnce(() =>
            {
                if (mine != run) return;
                moving = false;
                InvalidateVisual();
            }, time + TimeSpan.FromMilliseconds(50));
        }
        Radius = on ? far : hidden;
        InvalidateVisual();
    }

    public override void Render(DrawingContext to)
    {
        var all = new Rect(Bounds.Size);
        if (!moving)
        {
            if (filled) to.FillRectangle(Brush ?? Brushes.Transparent, all);
            return;
        }
        using (to.PushClip(all)) to.DrawRectangle(Brush, null, new Rect(center.X - half - Radius, center.Y - Radius, (half + Radius) * 2, Radius * 2), Radius, Radius);
    }
}
