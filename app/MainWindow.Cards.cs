using System.Windows;
using System.Windows.Controls;

namespace Razvilka;

/// <summary>Порядок карточек на главном экране.</summary>
public partial class MainWindow
{
    private const double CardSpace = 215; // сколько остаётся под карточки в окне обычной высоты

    /// <summary>Окно небольшое: показываем самое важное, что помещается. Остальное появится, когда человек разберётся с ним.</summary>
    private void LimitCards()
    {
        double free = CardSpace + System.Math.Max(0, Height - 720), used = 0;
        Border[] boxes = [NoticeBox, UpdateBox];
        foreach (var box in boxes)
        {
            if (!(box.Visibility == Visibility.Visible)) continue;
            box.Measure(new Size(System.Math.Max(300, System.Math.Min(600, Width - (compact ? 0 : Side.Width + 12) - 40) - 20), double.PositiveInfinity));
            if (used > 0 && used + box.DesiredSize.Height > free) box.Visibility = Visibility.Collapsed;
            else used += box.DesiredSize.Height;
        }
    }
}
