using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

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

/// <summary>Экран «Правила»: какие сайты и программы работают без VPN, а какие заблокированы.</summary>
public partial class MainWindow
{
    private void ShowDirect()
    {
        SubContent.Children.Clear();
        SubContent.Children.Add(Card(Switch("Российские сайты", "Банки, Госуслуги, маркетплейсы и остальные работают напрямую",
            status?.russianDirect == true, on => service.Do("russianDirect", new JsonObject { ["enabled"] = on }))));
        SubContent.Children.Add(Card(Switch("Без рекламы и слежки", "Блокируем на сайтах и в программах, пока VPN включён. Реклама в YouTube останется",
            status?.blockAds == true, on => service.Do("blockAds", new JsonObject { ["enabled"] = on }))));

        AddSites();
        AddRest();
        var many = ManyServers; // не меняется, пока экран открыт: строки двух видов не смешиваем
        programMarks.Clear();

        SubContent.Children.Add(new TextBlock { Text = "Программы", Classes = { "heading" }, FontSize = 20, Margin = new Thickness(0, 6, 0, 2) });
        SubContent.Children.Add(new TextBlock
        {
            Text = many ? "Нажмите на программу, чтобы выбрать, через что она работает" : "Включённые работают напрямую, остальные через VPN", Classes = { "small" }, Margin = new Thickness(0, 0, 0, 10)
        });
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 10) };
        AutomationProperties.SetName(search, "Найти программу");
        var hint = Line("Найти программу", "Muted");
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(16, 14, 0, 0);
        SubContent.Children.Add(new Grid { Children = { search, hint } });
        var list = new StackPanel { Children = { Line("Загружаем список…", "Muted") } };
        SubContent.Children.Add(list);

        var other = new Button { Theme = ThemeOf("LinkButton"), Content = "Указать другую программу…", HorizontalAlignment = HorizontalAlignment.Left };
        SubContent.Children.Add(other);
        List<InstalledProgram> programs = [];
        List<string> added = []; // указали сейчас, но правила ещё нет
        other.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = many ? "Программа, для которой нужно своё правило" : "Программа, которая будет работать без VPN" });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            if (many) added.Add(path);
            else await Try(() => SetDirect(path, true));
            Load();
        };
        search.TextChanged += (_, _) => { hint.IsVisible = string.IsNullOrEmpty(search.Text); Fill(); };
        Load();

        async void Load()
        {
            var chosen = (status?.directApps ?? []).Concat(status?.apps.Select(a => a.path) ?? []).Concat(added).ToList();
            programs = await Task.Run(() => InstalledProgram.All(chosen));
            Fill();
        }

        void Fill()
        {
            list.Children.Clear();
            programMarks.Clear();
            var found = programs.Where(p => p.Name.IndexOf((search.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (found.Count == 0) list.Children.Add(Line("Ничего не нашлось", "Muted"));
            // Уже выбранные сверху
            foreach (var program in found.OrderBy(p => !added.Contains(p.Path)).ThenBy(p => AppRoute(p.Path) == ""))
            {
                if (many)
                {
                    list.Children.Add(ProgramRow(program));
                    continue;
                }
                var on = Direct(program);
                var row = Switch(program.Name, null, on, value => SetDirect(program.Path, value));
                ToolTip.SetTip(row, program.Path);
                row.Margin = new Thickness(4, 9, 4, 9);
                list.Children.Add(row);
            }
        }
    }

    private bool Direct(InstalledProgram program) => status?.directApps.Contains(program.Path, StringComparer.Ordinal) == true;

    private Task SetDirect(string path, bool direct)
    {
        var apps = (status?.directApps ?? []).Where(p => !p.Equals(path, StringComparison.Ordinal)).ToList();
        if (direct) apps.Add(path);
        if (status != null) status.directApps = apps; // ответ службы придёт позже, а переключить могут сразу несколько
        return service.Do("directApps", new JsonObject { ["apps"] = new JsonArray([.. apps.Select(a => (JsonNode?)a)]) });
    }

    private CheckBox Switch(string title, string? details, bool on, Func<bool, Task> change)
    {
        var texts = new StackPanel { Children = { new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis } } };
        if (details != null) texts.Children.Add(new TextBlock { Text = details, Classes = { "small" }, Margin = new Thickness(0, 2, 0, 0) });
        var box = new CheckBox { Theme = ThemeOf("Switch"), IsChecked = on, Content = texts };
        AutomationProperties.SetName(box, title);
        box.Click += async (_, _) => await Try(() => change(box.IsChecked == true));
        return box;
    }
}
