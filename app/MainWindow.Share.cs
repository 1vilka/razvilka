using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Razvilka;

/// <summary>Экран «Раздать VPN»: прокси для приставки, телефона и телевизора в домашней сети.</summary>
public partial class MainWindow
{
    private int shareDevice = -1;
    private string shareShown = "";

    private void OnOpenShare(object sender, RoutedEventArgs e) { Menu.IsOpen = false; Open(Page.Share); }

    /// <summary>Шаги для каждого устройства; {0} — адрес, {1} — порт.</summary>
    private static readonly (string Name, string[] Steps)[] Devices =
    [
        ("PlayStation 5", ["Откройте «Настройки» → «Сеть» → «Настройки» → «Настроить подключение к Интернету»",
            "Наведите на свою сеть, нажмите «Options» и выберите «Дополнительные настройки»",
            "Прокси-сервер: «Использовать». Адрес: {0}, порт: {1}", "Нажмите «ОК»"]),
        ("PlayStation 4", ["Откройте «Настройки» → «Сеть» → «Установить соединение с Интернетом»",
            "Выберите Wi-Fi или кабель, затем «Специальное». До прокси-сервера оставляйте «Автоматически» и «Не указывать»",
            "Прокси-сервер: «Использовать». Адрес: {0}, порт: {1}", "Нажмите «Далее»"]),
        ("iPhone или iPad", ["Откройте «Настройки» → «Wi-Fi»", "Нажмите синюю букву i рядом со своей сетью",
            "Внизу откройте «Настройка прокси» и выберите «Вручную»", "Сервер: {0}, порт: {1}. Нажмите «Сохранить»"]),
        ("Телевизор", ["Если это Android TV, проще поставить сам Razvilka: тогда компьютер не нужен",
            "Иначе откройте в телевизоре настройки сети и найдите «Прокси»", "Выберите «Вручную». Адрес: {0}, порт: {1}",
            "Если пункта «Прокси» нет, этот телевизор так подключить нельзя"])
    ];

    private void ShowShare()
    {
        var share = status?.share ?? new Share();
        shareShown = ShareKey();
        SubContent.Children.Clear();
        SubContent.Children.Add(Card(Switch("Раздавать VPN по дому", "Для приставки, айфона и телевизора. Пароля нет, поэтому включайте только дома",
            share.on, on => service.Do("share", new { enabled = on }))));
        if (!share.on) return;
        if (share.trouble != null || share.address == null)
        {
            SubContent.Children.Add(Card(Line(share.trouble ?? "Компьютер не подключён к домашней сети. Подключите его к роутеру, и здесь появятся подсказки", "Red")));
            return;
        }
        if (status?.state.kind != "on") SubContent.Children.Add(Card(Line("Сначала включите VPN на главном экране: без него раздавать нечего", "Red")));

        SubContent.Children.Add(new TextBlock { Text = "Что подключаем?", Style = (Style)FindResource("Heading"), FontSize = 16, Margin = new Thickness(0, 6, 0, 8) });
        var choice = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        for (var i = 0; i < Devices.Length; i++)
        {
            var index = i;
            var button = new Button { Style = (Style)FindResource("Plain"), Content = Devices[i].Name, Margin = new Thickness(0, 0, 8, 8) };
            if (i == shareDevice) button.SetResourceReference(BackgroundProperty, "AccentSoft");
            else button.Background = Paint("Hover");
            button.Click += (_, _) => { shareDevice = index; ShowShare(); };
            choice.Children.Add(button);
        }
        SubContent.Children.Add(choice);
        if (shareDevice < 0) return;

        var steps = new StackPanel();
        var number = 0;
        foreach (var step in Devices[shareDevice].Steps)
        {
            var text = Line(string.Format(step, share.address, share.port));
            text.Margin = new Thickness(0, 5, 0, 5);
            var mark = new TextBlock { Text = ++number + ".", FontWeight = FontWeights.SemiBold, Foreground = Paint("Accent"), Width = 24, Margin = new Thickness(0, 5, 0, 0) };
            DockPanel.SetDock(mark, Dock.Left);
            steps.Children.Add(new DockPanel { Children = { mark, text } });
        }
        SubContent.Children.Add(Card(steps));
        SubContent.Children.Add(new TextBlock
        {
            Text = "Компьютер должен быть включён. Если выключите его или VPN, на устройстве пропадёт интернет: верните там прокси в прежнее положение.\n\n" +
                "Через VPN пойдут сайты, видео и магазин игр. Сетевые матчи приставка ведёт сама, мимо VPN. В Xbox настройки прокси нет",
            Style = (Style)FindResource("Small"), TextWrapping = TextWrapping.Wrap
        });
    }

    /// <summary>Состояние приходит часто, а перерисовывать экран под рукой нужно, только если на нём что-то изменилось.</summary>
    private void ShareAgainIfChanged() { if (shareShown != ShareKey()) ShowShare(); }

    private string ShareKey() => $"{status?.share?.on} {status?.share?.address} {status?.share?.trouble} {status?.state.kind == "on"}";
}
