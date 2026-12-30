using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;

namespace Razvilka;

/// <summary>Экран «Настройки»: сочетание клавиш и цвет. Выбор применяется сразу, поэтому кнопки «Сохранить» нет.</summary>
public partial class MainWindow
{
    private void OnOpenColor(object sender, RoutedEventArgs e) { Menu.IsOpen = false; Open(Page.Color); }

    private void ShowColors()
    {
        SubContent.Children.Clear();
        SubContent.Children.Add(HotKeyCard());
        SubContent.Children.Add(new TextBlock { Text = "Цвет", Style = (Style)FindResource("Heading"), FontSize = 16, Margin = new Thickness(0, 6, 0, 10) });
        foreach (var scheme in Scheme.All)
        {
            var selected = scheme == Scheme.Current;
            var mark = new TextBlock { Text = selected ? "Выбрана" : "", Foreground = Paint("AccentLight"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(mark, Dock.Right);
            var row = new Button
            {
                Style = (Style)FindResource("CardButton"), Margin = new Thickness(0, 0, 0, 8),
                Content = new DockPanel
                {
                    Children =
                    {
                        mark,
                        new Ellipse { Width = 30, Height = 30, Fill = new System.Windows.Media.SolidColorBrush(scheme.Accent), Margin = new Thickness(0, 0, 14, 0) },
                        new TextBlock { Text = scheme.Title, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }
                    }
                }
            };
            AutomationProperties.SetName(row, scheme.Title + (selected ? ", выбрана" : ""));
            if (selected) row.BorderBrush = Paint("Accent");
            row.Click += (_, _) => { scheme.Save(); Recolor(scheme); ((UIElement)SubContent.Children[SubContent.Children.Count - Scheme.All.Length + System.Array.IndexOf(Scheme.All, scheme)]).Focus(); };
            SubContent.Children.Add(row);
        }
    }

    private readonly HotKey hotKey = new();

    private Border HotKeyCard()
    {
        var note = new TextBlock { Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        var change = new Button { Style = (Style)FindResource("LinkButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 4, 0, -8) };
        CheckBox box = null!;
        box = Switch("Включать и выключать VPN клавишами", "Работает из любой программы", hotKey.On, on =>
        {
            Tell(hotKey.Turn(on) ? null : "Это сочетание занято другой программой. Выберите другое");
            Idle();
            return System.Threading.Tasks.Task.CompletedTask;
        });
        var waiting = false;
        Idle();
        change.Click += (_, _) =>
        {
            waiting = true;
            hotKey.Pause();
            Tell(null);
            change.Content = "Нажмите новое сочетание…";
        };
        change.LostKeyboardFocus += (_, _) => Stop();
        change.PreviewKeyDown += (_, e) =>
        {
            if (!waiting) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key; // с Alt клавиша приходит отдельно
            if (key == Key.Escape) { Stop(); return; }
            if (HotKey.IsModifier(key)) return;
            if (!HotKey.Fits(Keyboard.Modifiers, key)) { Tell("Добавьте Ctrl, Alt или Win"); return; }
            waiting = false;
            Tell(hotKey.Change(Keyboard.Modifiers, key) ? null : "Это сочетание занято другой программой");
            Idle();
        };
        return Card(box, change, note);

        void Stop()
        {
            if (!waiting) return;
            waiting = false;
            hotKey.Resume();
            Idle();
        }

        void Idle()
        {
            box.IsChecked = hotKey.On;
            change.Content = hotKey + " · Сменить";
            AutomationProperties.SetName(change, $"Сочетание {hotKey}, сменить");
        }

        void Tell(string? problem)
        {
            note.Text = problem;
            note.Foreground = Paint("Red");
            note.Visibility = If(problem != null);
        }
    }

    internal void Recolor(Scheme scheme)
    {
        scheme.Apply();
        if (page == Page.Color) ShowColors();
        // Градиент кнопки анимируется, поэтому сам за ресурсами не следит
        var kind = shownKind ?? "off";
        shownKind = "";
        Animate(kind);
    }
}
