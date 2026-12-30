using Avalonia;
using Avalonia.Controls;

namespace Razvilka;

/// <summary>Порядок карточек на главном экране.</summary>
public partial class MainWindow
{
    private const double CardSpace = 215; // сколько остаётся под карточки в окне обычной высоты

    /// <summary>Окно небольшое: показываем самое важное, что помещается. Остальное появится, когда человек разберётся с ним.</summary>
    private void LimitCards()
    {
        double free = System.Math.Max(90, CardSpace + Height - 720), used = 0;
        Border[] boxes = [NoticeBox, UpdateBox];
        foreach (var box in boxes)
        {
            if (!(box.IsVisible)) continue;
            box.Measure(new Size(System.Math.Min(440, Width - 64 - (compact ? 0 : 372)), double.PositiveInfinity));
            if (used > 0 && used + box.DesiredSize.Height > free) box.IsVisible = false;
            else used += box.DesiredSize.Height;
        }
    }
}
