using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Razvilka;

/// <summary>Экран «ИИ-агенты»: как подключить к Razvilka агента. Сам MCP-сервер — service/agent.</summary>
public partial class MainWindow
{
    private void OnOpenAgent(object sender, RoutedEventArgs e) { Menu.IsOpen = false; Open(Page.Agent); }

    private static string ServicePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "razvilka-service.exe");

    private void ShowAgent()
    {
        SubContent.Children.Clear();
        var about = Line("ИИ-агент сможет включать VPN, выбирать сервер, менять правила для сайтов и программ и искать, почему что-то не работает. " +
            "Агент не видит ваши ссылки и ключи, а удалённое подключение без исходной ссылки не вернёт", "Muted");
        about.Margin = new Thickness(0, 0, 0, 14);
        SubContent.Children.Add(about);
        SubContent.Children.Add(CopyCard("Claude Code", "Выполните команду в терминале, затем перезапустите агента",
            $"claude mcp add --scope user razvilka -- \"{ServicePath}\" mcp"));
        SubContent.Children.Add(CopyCard("Другой агент", "Добавьте в его настройки MCP. Если там уже есть mcpServers, впишите razvilka внутрь",
            "{\n  \"mcpServers\": {\n    \"razvilka\": {\n      \"command\": \"" + ServicePath.Replace("\\", "\\\\") + "\",\n      \"args\": [\"mcp\"]\n    }\n  }\n}"));
        SubContent.Children.Add(new TextBlock
        {
            Text = "Если агент сам выходит в интернет через этот VPN, не просите его выключить VPN: он потеряет связь и не сможет включить его обратно",
            Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap
        });
    }

    private Border CopyCard(string title, string text, string code)
    {
        var heading = Line(title);
        heading.FontWeight = FontWeights.SemiBold;
        var box = new Border
        {
            Background = Paint("Hover"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 10, 0, 4),
            Child = new TextBlock { Text = code, FontFamily = new FontFamily("Consolas"), FontSize = 13, TextWrapping = TextWrapping.Wrap }
        };
        var copy = new Button { Style = (Style)FindResource("LinkButton"), Content = "Скопировать", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 0, 0, -8) };
        AutomationProperties.SetName(copy, "Скопировать: " + title);
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(code);
                copy.Content = "Скопировано";
            }
            catch (ExternalException) { copy.Content = "Не получилось, попробуйте ещё раз"; } // буфер занят другой программой
        };
        return Card(heading, new TextBlock { Text = text, Style = (Style)FindResource("Small"), Margin = new Thickness(0, 2, 0, 0) }, box, copy);
    }
}
