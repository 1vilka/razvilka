using System;
using System.Globalization;

using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Razvilka;

/// <summary>Экран «Проверка»: каким сайты видят компьютер и какая скорость.</summary>
public partial class MainWindow
{
    private string? checkedState; // с каким состоянием VPN показан результат
    private int checkRun;

    private string CheckKey => status?.state is { } s ? s.kind + s.serverId : "";

    private void CheckAgainIfChanged() { if (checkedState != CheckKey) ShowCheck(); }

    private void ShowCheck()
    {
        checkedState = CheckKey;
        checkRun++;
        SubContent.Children.Clear();
        if (status?.state.kind == "connecting")
        {
            SubContent.Children.Add(Card(Line("VPN подключается. Проверка начнётся сама, когда он заработает")));
            return;
        }
        var addresses = new StackPanel();
        SubContent.Children.Add(addresses);
        SubContent.Children.Add(SpeedCard(status?.state.kind == "on"));
        Look(addresses, checkRun);
    }

    private async void Look(StackPanel panel, int run)
    {
        var on = status?.state.kind == "on";
        var russian = status?.russianDirect == true;
        Fill(null, false);
        Look? look = null;
        try { look = await service.Get<Look>("look"); }
        catch (ServiceException) { }
        if (run == checkRun) Fill(look, true);

        void Fill(Look? seen, bool ready)
        {
            var (title, color) = !ready ? ("Проверяем…", "Text")
                : !on ? ("VPN выключен, сайты видят ваш настоящий адрес", "Amber")
                : seen?.vpn == null ? ("Не удалось проверить адрес через VPN", "Amber")
                : seen.vpn.ip == seen.direct?.ip ? ("VPN включён, но адрес не изменился", "Amber")
                : seen.direct == null ? ("VPN работает, но обычный адрес определить не удалось", "Amber")
                : ("VPN работает, ваш настоящий адрес скрыт", "Green");
            panel.Children.Clear();
            panel.Children.Add(new TextBlock
            {
                Text = title, Foreground = Paint(color), Classes = { "heading" }, FontSize = 26,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18)
            });
            var pair = Pair();
            panel.Children.Add(pair);
            if (on) pair.Children.Add(Seen(russian ? "Зарубежные сайты видят" : "Сайты видят", ready, seen?.vpn));
            pair.Children.Add(Seen(!on ? "Все сайты видят" : russian ? "Российские сайты видят" : "Ваш настоящий адрес", ready, seen?.direct));
            var again = new Button
            {
                Theme = ThemeOf("LinkButton"), Content = "Проверить ещё раз", IsEnabled = ready,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, -4, 0, 8)
            };
            again.Click += (_, _) => Look(panel, ++checkRun);
            panel.Children.Add(again);
        }
    }

    private Border Seen(string title, bool ready, SeenAs? seen)
    {
        var lines = new StackPanel { MinHeight = 66, Margin = new Thickness(0, 6, 0, 0) };
        if (seen == null) lines.Children.Add(Line(ready ? "Не удалось определить" : "Определяем…", "Muted"));
        else
        {
            lines.Children.Add(new TextBlock { Text = seen.place, Classes = { "heading" }, FontSize = 22, Margin = new Thickness(0, 2, 0, 6) });
            lines.Children.Add(Line(seen.ip));
            if (seen.provider.Length > 0) lines.Children.Add(new TextBlock { Text = seen.provider, Classes = { "small" } });
        }
        return Beside(Card(new TextBlock { Text = title, Classes = { "small" } }, lines));
    }

    /// <summary>Карточки рядом, а в узком окне друг под другом. Отступ справа есть у каждой, поэтому ряд выступает на него.</summary>
    private Avalonia.Controls.Primitives.UniformGrid Pair() => new() { Columns = compact ? 1 : 0, Rows = compact ? 0 : 1, Margin = new Thickness(0, 0, -12, 0) };

    private Border Beside(Border card) { card.Margin = new Thickness(0, 0, 12, 12); return card; }

    private TextBlock Line(string text, string color = "Text") => new() { Text = text, Foreground = Paint(color), TextWrapping = TextWrapping.Wrap };

    private Border SpeedCard(bool on)
    {
        var down = Value();
        var up = Value();
        var values = new Grid { Margin = new Thickness(0, 12, 0, 12) };
        foreach (var (title, value, column) in new[] { ("Загрузка", down, 0), ("Отдача", up, 1) })
        {
            values.ColumnDefinitions.Add(new ColumnDefinition());
            var unit = Line(" Мбит/с", "Muted");
            unit.FontSize = 14;
            unit.VerticalAlignment = VerticalAlignment.Bottom;
            unit.Margin = new Thickness(0, 0, 0, 4);
            var cell = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = title, Classes = { "small" } },
                    new StackPanel { Orientation = Orientation.Horizontal, Children = { value, unit } }
                }
            };
            Grid.SetColumn(cell, column);
            values.Children.Add(cell);
        }
        var note = new TextBlock { Text = "Займёт около 12 секунд и потратит до 60 МБ трафика", Classes = { "small" } };
        var button = new Button { Theme = ThemeOf("Primary"), Content = "Измерить скорость", Margin = new Thickness(0, 12, 0, 0) };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            button.Content = "Измеряем…";
            note.Text = "Измеряем загрузку…";
            down.Text = up.Text = "—";
            try
            {
                var speed = await service.Get<Speed>("speed", progress: (kind, value) => Dispatcher.UIThread.Post(() =>
                {
                    if (button.IsEnabled) return;
                    if (kind == "up") note.Text = "Измеряем отдачу…";
                    (kind == "up" ? up : down).Text = Format(value);
                }));
                button.IsEnabled = true;
                down.Text = Format(speed.down);
                up.Text = Format(speed.up);
                note.Text = speed.down switch
                {
                    0 => "Не удалось измерить. Попробуйте ещё раз",
                    >= 25 => "Быстро: хватит даже для видео в 4K",
                    >= 8 => "Хорошо: хватит для видео в высоком качестве",
                    >= 3 => "Хватит для сайтов и звонков, видео может притормаживать",
                    _ => "Медленно. Попробуйте другой сервер или другую сеть"
                };
            }
            catch (ServiceException error)
            {
                note.Text = error.Message;
            }
            button.IsEnabled = true;
            button.Content = "Измерить скорость";
        };
        return Card(new TextBlock { Text = on ? "Скорость через VPN" : "Скорость без VPN", Classes = { "heading" }, FontSize = 20 },
            values, note, button);

        TextBlock Value() => new() { Text = "—", Classes = { "heading" }, FontSize = 40 };
        static string Format(double value) =>
            value <= 0 ? "—" : value.ToString(value < 10 ? "0.0" : "0", Ru);
    }
}
