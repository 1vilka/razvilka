using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Razvilka;

/// <summary>Новое подключение: ссылка, ключ vpn:// или файл .conf из Amnezia.</summary>
public partial class MainWindow
{
    private void OnOpenLink(object sender, RoutedEventArgs e) => Open(Page.Link);

    private void ShowLink()
    {
        var input = new TextBox
        {
            Style = (Style)FindResource("Input"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = CopiedLink()
        };
        AutomationProperties.SetName(input, "Ссылка");
        var hint = Line("vless://…, hy2://…, vpn://… или [Interface]…", "Muted");
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(16, 14, 0, 0);
        hint.Visibility = If(input.Text.Length == 0);
        input.TextChanged += (_, _) => hint.Visibility = If(input.Text.Length == 0);
        var error = Line("", "Red");
        error.Margin = new Thickness(2, 10, 0, 0);
        error.Visibility = Visibility.Collapsed;
        var add = new Button { Style = (Style)FindResource("Primary"), Content = "Добавить", Margin = new Thickness(0, 14, 0, 0) };
        var file = new Button { Style = (Style)FindResource("LinkButton"), Content = "Открыть файл .conf…", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        file.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Подключения Amnezia и WireGuard|*.conf;*.vpn|Все файлы|*.*", Title = "Файл с подключением", Multiselect = true };
            if (dialog.ShowDialog(this) != true) return;
            error.Visibility = Visibility.Collapsed;
            try { input.Text = string.Join("\n", dialog.FileNames.Select(ReadLink).Prepend(input.Text.Trim()).Where(text => text.Length > 0)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                error.Text = "Файл не открылся. Скопируйте его содержимое и вставьте сюда";
                error.Visibility = Visibility.Visible;
            }
        };
        add.Click += async (_, _) =>
        {
            add.IsEnabled = false;
            error.Visibility = Visibility.Collapsed;
            try
            {
                await service.Do("addLinks", new { address = input.Text });
                Enter();
            }
            catch (ServiceException e)
            {
                error.Text = e.Message;
                error.Visibility = Visibility.Visible;
            }
            add.IsEnabled = true;
        };

        SubContent.Children.Clear();
        SubContent.Children.Add(new TextBlock
        {
            Text = "Вставьте ссылку (VLESS, VMess, Trojan, Shadowsocks, Hysteria2, TUIC, AnyTLS), ключ vpn:// из приложения Amnezia или содержимое файла .conf для AmneziaWG и WireGuard. Можно несколько, каждое с новой строки",
            Foreground = Paint("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
        });
        SubContent.Children.Add(new Grid { Children = { input, hint } });
        SubContent.Children.Add(error);
        SubContent.Children.Add(add);
        SubContent.Children.Add(file);
    }

    /// <summary>В самом файле названия нет, поэтому берём имя файла: служба ждёт его в первой строке после #.</summary>
    private static string ReadLink(string path)
    {
        if (new FileInfo(path).Length > 1 << 20) throw new IOException();
        var text = File.ReadAllText(path).Trim();
        return text.StartsWith("[") ? "# " + Path.GetFileNameWithoutExtension(path) + "\n" + text : text;
    }

    private static bool LooksLikeLink(string text) => new[] { "vless://", "vmess://", "trojan://", "ss://", "hysteria2://", "hy2://", "tuic://", "anytls://", "vpn://", "[Interface]" }.Any(start => text.StartsWith(start, StringComparison.OrdinalIgnoreCase));

    /// <summary>Ссылку обычно только что скопировали: подставляем её сразу. Другое содержимое буфера не трогаем.</summary>
    private static string CopiedLink()
    {
        try
        {
            var text = Clipboard.GetText().Trim();
            return LooksLikeLink(text) ? text : "";
        }
        catch (ExternalException) // буфер занят другой программой
        {
            return "";
        }
    }

    private StackPanel ServerButtons(Server server)
    {
        var code = new Button
        {
            Style = (Style)FindResource("Plain"), Content = "QR-код", FontSize = 14, Padding = new Thickness(10, 5, 10, 5)
        };
        AutomationProperties.SetName(code, "QR-код: " + server.name);
        code.Click += (_, _) => ShowCode(server);
        code.Visibility = If(server.code); // ключ Amnezia работает только на одном устройстве
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-11, 8, 0, -6), Children = { code, RemoveButton(server) }
        };
    }

    /// <summary>Ссылку на телефон удобнее навести, чем переписать. Рисует код служба: сама ссылка в окно не приходит.</summary>
    private async void ShowCode(Server server)
    {
        Open(Page.Code);
        SubContent.Children.Clear();
        byte[] code;
        try { code = Convert.FromBase64String(await service.Get<string>("linkCode", new { id = server.id })); }
        catch (ServiceException e)
        {
            if (page == Page.Code) SubContent.Children.Add(Line(e.Message, "Red"));
            return;
        }
        if (page != Page.Code) return;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(code);
        image.EndInit();
        var picture = new Image { Source = image };
        AutomationProperties.SetName(picture, "QR-код: " + server.name);
        SubContent.Children.Clear();
        var name = Line(server.name);
        name.FontWeight = FontWeights.SemiBold;
        SubContent.Children.Add(name);
        SubContent.Children.Add(new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(16), Padding = new Thickness(8), Width = 360, Height = 360,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 14), Child = picture
        });
        SubContent.Children.Add(Line("В Razvilka на телефоне откройте «Добавить подключение» и нажмите «Сканировать QR-код»", "Muted"));
        var warning = Line("Показывайте код только тем, кому доверяете: с ним можно подключаться к вашему серверу", "Muted");
        warning.Margin = new Thickness(0, 8, 0, 0);
        SubContent.Children.Add(warning);
    }

    private Button RemoveButton(Server server)
    {
        var remove = new Button
        {
            Style = (Style)FindResource("Plain"), Content = "Удалить", Foreground = Paint("Red"), FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(10, 5, 10, 5)
        };
        AutomationProperties.SetName(remove, "Удалить " + server.name);
        remove.Click += async (_, _) =>
        {
            var answer = MessageBox.Show(this, "Чтобы вернуть сервер, понадобится та же ссылка.", $"Удалить «{server.name}»?",
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
            if (answer == MessageBoxResult.OK) await Try(() => service.Do("removeLink", new { server.id }));
        };
        return remove;
    }
}
