using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;

namespace Razvilka;

/// <summary>Своя шапка окна: полосы заголовка нет, кнопки лежат прямо на цвете окна.</summary>
public partial class MainWindow
{
    /// <summary>Мышь над «Развернуть». Windows считает эту кнопку своей и обычных событий мыши не присылает.</summary>
    public static readonly DependencyProperty HotProperty = DependencyProperty.RegisterAttached("Hot", typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    public static bool GetHot(DependencyObject to) => (bool)to.GetValue(HotProperty);
    public static void SetHot(DependencyObject to, bool value) => to.SetValue(HotProperty, value);

    private const int HitTest = 0x84, Move = 0xA0, Down = 0xA1, Up = 0xA2, DoubleClick = 0xA3, Leave = 0x2A2, OverMax = 9;
    private bool maxPressed;

    private void BuildTitle()
    {
        StateChanged += (_, _) => PlaceTitle();
        DpiChanged += (_, _) => PlaceTitle();
        PlaceTitle();
        SourceInitialized += (_, _) =>
        {
            // Раскладки окон Windows 11 появляются над кнопкой, про которую система знает, что это «Развернуть»
            if (Environment.OSVersion.Version.Build >= 22000) HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(OnTitleMessage);
        };
    }

    private void PlaceTitle()
    {
        var whole = WindowState == WindowState.Maximized;
        // Развёрнутое окно Windows делает больше экрана на толщину рамки: без отступа край и кнопки обрезаны
        Root.Margin = new Thickness(whole ? Native.Frame(VisualTreeHelper.GetDpi(this)) : 0);
        MaxButton.Tag = whole ? "M0.5,2.5 H7.5 V9.5 H0.5 Z M2.5,2.5 V0.5 H9.5 V7.5 H7.5" : "M0.5,0.5 H9.5 V9.5 H0.5 Z";
        AutomationProperties.SetName(MaxButton, whole ? "Свернуть в окно" : "Развернуть");
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseWindow(object sender, RoutedEventArgs e) => Close();

    private IntPtr OnTitleMessage(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        switch (message)
        {
            case HitTest when IsVisible:
                var at = MaxButton.PointFromScreen(new Point((short)(l.ToInt64() & 0xFFFF), (short)(l.ToInt64() >> 16 & 0xFFFF)));
                var over = new Rect(MaxButton.RenderSize).Contains(at);
                SetHot(MaxButton, over);
                if (!over) { maxPressed = false; break; }
                handled = true;
                return new IntPtr(OverMax);
            case Leave:
                SetHot(MaxButton, maxPressed = false);
                break;
            case Move when w.ToInt64() == OverMax:
                Native.WatchLeave(window);
                break;
            case Down or DoubleClick when w.ToInt64() == OverMax:
                maxPressed = handled = true;
                break;
            case Up when w.ToInt64() == OverMax:
                if (maxPressed) OnMaximize(this, new RoutedEventArgs());
                maxPressed = false;
                handled = true;
                break;
        }
        return IntPtr.Zero;
    }
}
