using System;
using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Razvilka;

/// <summary>Экран «ИИ-агенты»: как подключить к Razvilka агента. Сам MCP-сервер — service/agent.</summary>
public partial class MainWindow
{
    private void OnOpenAgent(object? sender, RoutedEventArgs e) { MenuButton.Flyout?.Hide(); Open(Page.Agent); }

    // В macOS служба лежит отдельно от окна
    private static string ServicePath => OperatingSystem.IsMacOS() ? "/Library/PrivilegedHelperTools/Razvilka/razvilka-service"
        : Path.Combine(AppContext.BaseDirectory, "razvilka-service");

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
            Classes = { "small" }, TextWrapping = TextWrapping.Wrap
        });
    }

    private Border CopyCard(string title, string text, string code)
    {
        var heading = Line(title);
        heading.FontWeight = FontWeight.SemiBold;
        var box = new Border
        {
            Background = Paint("Hover"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 10, 0, 4),
            Child = new TextBlock { Text = code, FontFamily = new FontFamily("Menlo, DejaVu Sans Mono, Liberation Mono, monospace"), FontSize = 13, TextWrapping = TextWrapping.Wrap }
        };
        var copy = new Button { Theme = ThemeOf("LinkButton"), Content = "Скопировать", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 0, 0, -8) };
        AutomationProperties.SetName(copy, "Скопировать: " + title);
        copy.Click += async (_, _) =>
        {
            if (Clipboard == null) return;
            await Clipboard.SetTextAsync(code);
            copy.Content = "Скопировано";
        };
        return Card(heading, new TextBlock { Text = text, Classes = { "small" }, Margin = new Thickness(0, 2, 0, 0) }, box, copy);
    }
}
