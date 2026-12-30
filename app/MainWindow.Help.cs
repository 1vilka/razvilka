using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;

namespace Razvilka;

/// <summary>«Не работает?»: служба сама проверяет связь и переподключает VPN.</summary>
public partial class MainWindow
{
    private int helpRun;

    private async void ShowHelp()
    {
        var run = ++helpRun;
        SubContent.Children.Clear();
        SubContent.Children.Add(Big("Проверяем…", "Text"));
        SubContent.Children.Add(Card(Line("Смотрим интернет и серверы. Если VPN включён, переподключим его. Обычно это меньше минуты", "Muted")));
        Diagnosis? found = null;
        string? error = null;
        try { found = await service.Get<Diagnosis>("diagnose"); }
        catch (ServiceException e) { error = e.Message; }
        if (page != Page.Help || run != helpRun) return;

        SubContent.Children.Clear();
        SubContent.Children.Add(Big(found?.title ?? "Проверить не удалось", found?.good == true ? "Green" : "Amber"));
        var text = Line(found?.text ?? error!, "Muted");
        text.Margin = new Thickness(0, 0, 0, 14);
        SubContent.Children.Add(text);
        if (found?.turnOn == true) SubContent.Children.Add(Wide("Включить VPN", () =>
        {
            Open(Page.Home);
            if (status?.state.kind == "off") Toggle();
        }));
        if (found != null)
        {
            var steps = new StackPanel();
            foreach (var step in found.steps)
            {
                var mark = Mark(step.ok);
                DockPanel.SetDock(mark, Dock.Left);
                var name = Line(step.name);
                name.FontSize = 17;
                name.FontWeight = FontWeights.SemiBold;
                var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, new TextBlock { Text = step.result, Style = (Style)FindResource("Small"), Margin = new Thickness(0, 2, 0, 0) } } };
                steps.Children.Add(new DockPanel { Margin = new Thickness(0, 8, 0, 8), Children = { mark, about } });
            }
            SubContent.Children.Add(Card(steps));
        }
        var again = new Button { Style = (Style)FindResource("LinkButton"), Content = "Проверить ещё раз", HorizontalAlignment = HorizontalAlignment.Left };
        again.Click += (_, _) => ShowHelp();
        SubContent.Children.Add(again);
    }

    /// <summary>Итог шага: зелёный круг с галочкой или жёлтый с восклицательным знаком.</summary>
    private Border Mark(bool ok) => new()
    {
        Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Background = Paint(ok ? "Green" : "Amber"), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = new Viewbox { Width = 26, Height = 26, Child = new System.Windows.Shapes.Path { Style = (Style)FindResource("Icon"), Data = (Geometry)FindResource(ok ? "Check" : "Alert"), Stroke = Paint("PickText"), StrokeThickness = 2.6 } }
    };

    private TextBlock Big(string text, string color)
    {
        var line = Line(text, color);
        line.Style = (Style)FindResource("Heading");
        line.FontSize = 26;
        line.Margin = new Thickness(0, 0, 0, 12);
        return line;
    }

    private Button Wide(string text, Action click)
    {
        var button = new Button { Style = (Style)FindResource("Primary"), Content = text, Margin = new Thickness(0, 0, 0, 14) };
        button.Click += (_, _) => click();
        return button;
    }

    // ---------- Предложение помощи на главном экране ----------

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(12);
    private DispatcherTimer? trouble; // идёт, пока подключение не удаётся; остановился — пора предложить помощь

    /// <summary>Подключение затянулось или кончилось ошибкой. Обычные пару секунд ожидания не в счёт.</summary>
    private bool Stuck()
    {
        var state = status?.state;
        if (state?.kind != "connecting")
        {
            trouble?.Stop();
            trouble = null;
            return state is { kind: "off", text: not null };
        }
        if (trouble == null)
        {
            trouble = new DispatcherTimer { Interval = Patience };
            trouble.Tick += (timer, _) => { ((DispatcherTimer)timer!).Stop(); Render(); };
            trouble.Start();
        }
        return !trouble.IsEnabled;
    }
}
