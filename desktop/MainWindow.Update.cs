using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Razvilka;

/// <summary>Экран «Обновления»: проверяет сразу при открытии, не дожидаясь расписания.</summary>
public partial class MainWindow
{
    private int updateRun;
    private bool updateChecking;
    private string? updateCheckError;
    private Versions? versions;

    private void OnOpenUpdate(object? sender, RoutedEventArgs e) { MenuButton.Flyout?.Hide(); Open(Page.Update); }

    private async void CheckUpdate()
    {
        var run = ++updateRun;
        updateChecking = true;
        updateCheckError = updateError = null;
        versions = null;
        Render();
        try
        {
            var found = await service.Get<Versions>("checkUpdate");
            if (run == updateRun) versions = found;
        }
        catch (ServiceException e) { if (run == updateRun) updateCheckError = e.Message; }
        if (run != updateRun) return;
        updateChecking = false;
        Render();
    }

    /// <summary>Вызывается из Render: ход скачивания приходит вместе с состоянием.</summary>
    private void ShowUpdates()
    {
        SubContent.Children.Clear();
        var update = status?.update;
        // Служба могла узнать о версии и раньше, поэтому её слово важнее ответа на проверку
        var found = update?.version ?? (versions?.found is { Length: > 0 } name ? name : null);
        SubContent.Children.Add(Big(found != null ? "Есть новая версия " + found : updateChecking ? "Проверяем…"
            : updateCheckError != null ? "Проверить не удалось" : "У вас последняя версия", found == null && updateCheckError != null ? "Amber" : "Text"));
        SubContent.Children.Add(Gap(Line("Сейчас стоит " + status?.version, "Muted")));
        if (found == null)
        {
            if (updateCheckError != null) SubContent.Children.Add(Gap(Line(updateCheckError, "Muted")));
        }
        else
        {
            if (update?.notes is { Length: > 0 } notes) SubContent.Children.Add(Card(Line(notes)));
            var problem = updateError ?? update?.error;
            SubContent.Children.Add(Gap(Line(update?.installing == true ? "Обновляем… Программа сама откроется снова. VPN прервётся на несколько секунд"
                : problem ?? (update?.ready == true ? "Скачана, осталось установить. VPN прервётся на несколько секунд"
                : update?.progress > 0 ? $"Скачиваем: {update.progress * 100:0} %" : "Сначала скачаем, потом установим"),
                update?.installing != true && problem != null ? "Red" : "Muted")));
            if (update is { installing: false })
            {
                var install = Wide(updateAsked ? "Установим, как только скачается" : "Обновить", () => OnUpdate(this, new RoutedEventArgs()));
                install.IsEnabled = !updateAsked;
                SubContent.Children.Add(install);
            }
        }
        SubContent.Children.Add(new TextBlock
        {
            Text = "Программа сама проверяет обновления, раз в 6 часов, и скачивает их заранее. Когда всё готово, на главном экране появляется карточка",
            Classes = { "small" }, TextWrapping = TextWrapping.Wrap
        });
        var again = new Button
        {
            Theme = ThemeOf("LinkButton"), Content = "Проверить ещё раз", IsEnabled = !updateChecking,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-12, 8, 0, 0)
        };
        again.Click += (_, _) => CheckUpdate();
        SubContent.Children.Add(again);

        static TextBlock Gap(TextBlock line) { line.Margin = new Thickness(0, 0, 0, 14); return line; }
    }
}
