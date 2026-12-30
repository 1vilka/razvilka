using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Razvilka;

/// <summary>Экран «Правила»: какие сайты и программы работают без VPN, а какие заблокированы.</summary>
public partial class MainWindow
{
    private void ShowDirect()
    {
        SubContent.Children.Clear();
        SubContent.Children.Add(Card(Switch("Российские сайты", "Банки, Госуслуги, маркетплейсы и остальные работают напрямую",
            status?.russianDirect == true, on => service.Do("russianDirect", new { enabled = on }))));
        SubContent.Children.Add(Card(Switch("Без рекламы и слежки", "Блокируем на сайтах и в программах, пока VPN включён. Реклама в YouTube останется",
            status?.blockAds == true, on => service.Do("blockAds", new { enabled = on }))));

        AddSites();
        AddRest();
        var many = ManyServers; // не меняется, пока экран открыт: строки двух видов не смешиваем
        programMarks.Clear();

        SubContent.Children.Add(new TextBlock { Text = "Программы", Style = (Style)FindResource("Heading"), FontSize = 20, Margin = new Thickness(0, 6, 0, 2) });
        SubContent.Children.Add(new TextBlock
        {
            Text = many ? "Нажмите на программу, чтобы выбрать, через что она работает" : "Включённые работают напрямую, остальные через VPN", Style = (Style)FindResource("Small"), Margin = new Thickness(0, 0, 0, 10)
        });
        var search = new TextBox { Style = (Style)FindResource("Input"), Margin = new Thickness(0, 0, 0, 10), ToolTip = "Найти программу" };
        System.Windows.Automation.AutomationProperties.SetName(search, "Найти программу");
        var hint = Line("Найти программу", "Muted");
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(16, 14, 0, 0);
        SubContent.Children.Add(new Grid { Children = { search, hint } });
        var list = new StackPanel { Children = { Line("Загружаем список…", "Muted") } };
        SubContent.Children.Add(list);

        var other = new Button { Style = (Style)FindResource("LinkButton"), Content = "Указать другую программу…", HorizontalAlignment = HorizontalAlignment.Left };
        SubContent.Children.Add(other);
        List<InstalledProgram> programs = [];
        List<string> added = []; // указали сейчас, но правила ещё нет
        other.Click += async (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Программы|*.exe", Title = many ? "Программа, для которой нужно своё правило" : "Программа, которая будет работать без VPN" };
            if (dialog.ShowDialog(this) != true) return;
            if (many) added.Add(dialog.FileName);
            else await SetDirect(dialog.FileName, true);
            Load();
        };
        search.TextChanged += (_, _) => { hint.Visibility = If(search.Text.Length == 0); Fill(); };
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
            var found = programs.Where(p => p.Name.IndexOf(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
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
                row.ToolTip = program.Path;
                row.Margin = new Thickness(4, 9, 4, 9);
                list.Children.Add(row);
            }
        }
    }

    private bool Direct(InstalledProgram program) => status?.directApps.Contains(program.Path, StringComparer.OrdinalIgnoreCase) == true;

    private Task SetDirect(string path, bool direct)
    {
        var apps = (status?.directApps ?? []).Where(p => !p.Equals(path, StringComparison.OrdinalIgnoreCase)).ToList();
        if (direct) apps.Add(path);
        if (status != null) status.directApps = apps; // ответ службы придёт позже, а переключить могут сразу несколько
        return service.Do("directApps", new { apps });
    }

    private CheckBox Switch(string title, string? details, bool on, Func<bool, Task> change)
    {
        var texts = new StackPanel { Children = { new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis } } };
        if (details != null) texts.Children.Add(new TextBlock { Text = details, Style = (Style)FindResource("Small"), Margin = new Thickness(0, 2, 0, 0) });
        var box = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on, Content = texts };
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        box.Click += async (_, _) => await Try(() => change(box.IsChecked == true));
        return box;
    }
}

internal sealed class InstalledProgram(string name, string path)
{
    public string Name { get; } = name;
    public string Path { get; } = path;

    /// <summary>Программы из меню «Пуск» и уже выбранные вручную.</summary>
    public static List<InstalledProgram> All(IEnumerable<string> chosen)
    {
        var found = new Dictionary<string, InstalledProgram>(StringComparer.OrdinalIgnoreCase);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var self = System.Reflection.Assembly.GetExecutingAssembly().Location;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        foreach (var root in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
        foreach (var link in Links(Environment.GetFolderPath(root)))
        {
            string target;
            try { target = shell.CreateShortcut(link).TargetPath; }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException) { continue; }
            var name = System.IO.Path.GetFileNameWithoutExtension(link);
            if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target) || target == self) continue;
            if (target.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || LooksLikeUninstaller(name + target)) continue;
            if (!found.ContainsKey(target)) found[target] = new InstalledProgram(name, target);
        }
        foreach (var path in chosen)
            if (!found.ContainsKey(path)) found[path] = new InstalledProgram(System.IO.Path.GetFileNameWithoutExtension(path), path);
        return found.Values.OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList();
    }

    private static bool LooksLikeUninstaller(string text) =>
        text.IndexOf("unins", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("удал", StringComparison.OrdinalIgnoreCase) >= 0;

    private static IEnumerable<string> Links(string folder)
    {
        try { return Directory.GetFiles(folder, "*.lnk", SearchOption.AllDirectories); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
