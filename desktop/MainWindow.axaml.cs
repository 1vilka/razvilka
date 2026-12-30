using System;
using System.Globalization;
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

public partial class MainWindow : Window
{
    private enum Page { Home, Servers, Direct, Check, Link, Traffic, Color, Help, Agent, Update, Code, Share }

    private readonly Service service;
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private Status? status;
    private Page page = Page.Home;
    private string? shownKind;
    private string? refreshError;
    private bool refreshing, stuck;

    // Без библиотек ICU, которых в системе может не быть
    private static readonly NumberFormatInfo Ru = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = " " };

    public MainWindow() : this(new Service("")) { } // нужен разметке

    public MainWindow(Service service)
    {
        this.service = service;
        InitializeComponent();
        BuildSide();
        ApplyMode();
        service.Changed += next => Dispatcher.UIThread.Post(() => Apply(next));
        clock.Tick += (_, _) => ShowUptime();
        Closing += OnClosing;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || page == Page.Home) return;
            OnBack(this, e);
            e.Handled = true;
        }, RoutingStrategies.Bubble);
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && IsVisible) _ = Refresh(); };
        Render();
    }

    public void ShowFront()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Крестик прячет окно: программа остаётся в трее, а VPN держит служба.</summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (e.CloseReason != WindowCloseReason.WindowClosing) return;
        e.Cancel = true;
        Hide();
        Open(Page.Home);
    }

    /// <summary>Вопрос поверх окна. false — отказался или нажал «Отмена».</summary>
    private Task<bool> Confirm(string title, string text, string yes)
    {
        var answer = new TaskCompletionSource<bool>();
        (AskTitle.Text, AskText.Text, AskYes.Content) = (title, text, yes);
        AskYes.Click += Yes;
        AskNo.Click += No;
        Ask.IsVisible = true;
        AskNo.Focus();
        return answer.Task;

        void Yes(object? sender, RoutedEventArgs e) => Close(true);
        void No(object? sender, RoutedEventArgs e) => Close(false);
        void Close(bool value)
        {
            AskYes.Click -= Yes;
            AskNo.Click -= No;
            Ask.IsVisible = false;
            answer.TrySetResult(value);
        }
    }

    private bool turnOnNext; // нажали «Включить» без подключений: включим, как только появятся

    /// <summary>Добавили подключение.</summary>
    private async void Enter()
    {
        var turnOn = turnOnNext;
        Open(Page.Home);
        if (turnOn) await Try(() => service.Do("on"));
    }

    public async void Toggle()
    {
        if (status?.Ready() == false) // подключаться пока не к чему
        {
            turnOnNext = true;
            Open(Page.Link);
        }
        else await Try(() => service.Do(status?.state.kind == "off" ? "on" : "off"));
    }

    private async Task Try(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (ServiceException e)
        {
            refreshError = e.Message;
            Render();
        }
    }

    private async Task Refresh()
    {
        if (status?.Ready() != true || refreshing) return;
        refreshing = true;
        refreshError = null;
        await Try(() => service.Do("refresh"));
        refreshing = false;
        Render();
    }

    private void Apply(Status? next)
    {
        var connected = status?.Ready() != true && next?.Ready() == true;
        status = next;
        if (connected && IsVisible) _ = Refresh();
        if (status?.Ready() == false) refreshError = null;
        Render();
        if (page == Page.Servers) ShowServers();
        if (page == Page.Check) CheckAgainIfChanged();
        if (page == Page.Direct) ShowRoutes();
        if (page == Page.Share) ShareAgainIfChanged();
    }

    private void Open(Page next)
    {
        page = next;
        if (next != Page.Link) turnOnNext = false; // передумали
        Render();
        if (next == Page.Servers) ShowServers();
        if (next == Page.Direct) ShowDirect();
        if (next == Page.Check) ShowCheck();
        if (next == Page.Link) ShowLink();
        if (next == Page.Traffic) ShowTraffic();
        if (next == Page.Share) ShowShare();
        if (next == Page.Color) ShowColors();
        if (next == Page.Help) ShowHelp();
        if (next == Page.Agent) ShowAgent();
        if (next == Page.Update) CheckUpdate();
        SubScroll.Offset = default;
    }

    private IBrush Paint(string name) => (IBrush)this.FindResource(name)!;
    private Avalonia.Styling.ControlTheme ThemeOf(string name) => (Avalonia.Styling.ControlTheme)this.FindResource(name)!;

    private void Render()
    {
        HomePage.IsVisible = page == Page.Home;
        SubPage.IsVisible = page > Page.Home;
        SubTitle.Text = page switch { Page.Servers => "Сервер", Page.Direct => "Фильтр", Page.Link => "Новое подключение", Page.Code => "QR-код", Page.Traffic => "Трафик", Page.Share => "Раздать VPN", Page.Color => "Цвет", Page.Help => "Не работает?", Page.Agent => "ИИ-агенты", Page.Update => "Обновления", _ => "Проверка" };
        RefreshItem.IsVisible = status?.Ready() == true;

        MenuButton.Content = "☰";
        MenuButton.IsVisible = status != null;
        RenderSide();
        var state = status?.state;
        PowerButton.IsEnabled = status != null;
        PowerText.Text = state?.kind switch { "on" => "Выключить", "connecting" => "Отменить", _ => "Включить" };
        AutomationProperties.SetName(PowerButton, PowerText.Text + " VPN");
        StateTitle.Text = state?.kind switch { "on" => "VPN работает", "connecting" => "Подключаемся", "off" => "VPN выключен", _ => "Запускаемся" };
        StateText.Text = state == null ? "Ждём службу Razvilka" : state.text ?? "Нажмите на кнопку, чтобы включить";
        StateText.Foreground = Paint(state is { kind: "off", text: not null } ? "Red" : "Muted");
        ShowUptime();
        Animate(state?.kind ?? "off");

        stuck = Stuck();
        var notice = stuck ? "Не получается подключиться?" : refreshError;
        NoticeBox.IsVisible = notice != null && status != null;
        NoticeText.Text = notice;
        NoticeButton.Content = stuck ? "Помочь" : "Повторить";

        ShowUpdate();
        if (page == Page.Update) ShowUpdates();
        LimitCards();
        var servers = status?.servers ?? [];
        var ready = status?.Ready() == true;
        ServerCard.IsVisible = status != null;
        var pinned = servers.Find(s => s.id == status!.pinnedId);
        ServerTitle.Text = pinned?.name ?? "Автоматический выбор";
        ServerText.Text = pinned == null ? "Самый быстрый сервер"
            : state?.kind == "on" && state.serverId != pinned.id ? $"Не отвечает, временно работает «{state.serverName}»"
            : pinned.details;
        if (!ready) (ServerTitle.Text, ServerText.Text) = ("Добавьте подключение", "Ссылка, ключ или файл .conf");
    }

    /// <summary>Пока новая версия скачивается сама, не отвлекаем: карточка появляется, когда осталось нажать.</summary>
    private void ShowUpdate()
    {
        var update = status?.update;
        var waiting = updateAsked && update is { ready: false };
        UpdateBox.IsVisible = update != null && (update.ready || update.installing || waiting || update.error != null || updateError != null);
        if (update == null) return;
        UpdateTitle.Text = update.installing ? "Обновляем…" : waiting ? "Скачиваем обновление…" : "Есть новая версия " + update.version;
        UpdateText.Text = update.installing ? "Программа сама откроется снова. VPN прервётся на несколько секунд"
            : waiting ? $"{update.progress * 100:0} %" : updateError ?? update.error ?? update.notes ?? "";
        UpdateText.Foreground = Paint(!update.installing && !waiting && (updateError ?? update.error) != null ? "Red" : "Muted");
        UpdateText.IsVisible = UpdateText.Text.Length > 0;
        UpdateButton.IsVisible = !update.installing && !waiting;
    }

    private bool updateAsked;
    private string? updateError;

    private async void OnUpdate(object? sender, RoutedEventArgs e)
    {
        updateAsked = true;
        updateError = null;
        Render();
        try { await service.Do("update"); }
        catch (ServiceException error) { updateError = status == null ? null : error.Message; }
        updateAsked = false;
        Render();
    }

    private void ShowUptime()
    {
        if (status?.state is { kind: "on" } state && DateTimeOffset.TryParse(state.since, CultureInfo.InvariantCulture, DateTimeStyles.None, out var since))
        {
            var time = DateTimeOffset.Now - since;
            if (time < TimeSpan.Zero) time = TimeSpan.Zero;
            StateText.Text = state.serverName + " · " +
                (time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : time.ToString(@"mm\:ss"));
            clock.IsEnabled = IsVisible;
        }
        else clock.Stop();
    }

    /// <summary>Бесконечная анимация идёт только во время подключения; если в системе анимация выключена, её нет вовсе.</summary>
    private void Animate(string kind)
    {
        if (kind == shownKind) return;
        Stage.Classes.Set("still", !Motion.On || shownKind == null);
        shownKind = kind;
        var connecting = kind == "connecting";
        Lit.Opacity = kind == "on" ? 1 : 0;
        Ring.Opacity = connecting ? 1 : 0;
        Halo.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(kind == "on" ? "scale(0.8)" : connecting ? "scale(1)" : "scale(0.6)");
        Halo.Classes.Set("breathing", connecting && Motion.On);
        Ring.Classes.Set("spinning", connecting && Motion.On);
    }

    // ---------- Главный экран ----------

    private void OnToggle(object? sender, RoutedEventArgs e) => Toggle();
    private void OnOpenServers(object? sender, RoutedEventArgs e) => Open(status?.Ready() == true ? Page.Servers : Page.Link);
    private void OnBack(object? sender, RoutedEventArgs e) => Open(page == Page.Code ? Page.Servers : Page.Home);
    private void OnOpenCheck(object? sender, RoutedEventArgs e) { MenuButton.Flyout?.Hide(); Open(Page.Check); }
    private void OnOpenDirect(object? sender, RoutedEventArgs e) { MenuButton.Flyout?.Hide(); Open(Page.Direct); }
    private void OnOpenTraffic(object? sender, RoutedEventArgs e) { MenuButton.Flyout?.Hide(); Open(Page.Traffic); }
    private async void OnRefresh(object? sender, RoutedEventArgs e) { MenuButton.Flyout?.Hide(); await Refresh(); }

    private async void OnNotice(object? sender, RoutedEventArgs e)
    {
        if (stuck) Open(Page.Help);
        else await Refresh();
    }

    // ---------- Серверы ----------

    private void ShowServers()
    {
        SubContent.Children.Clear();
        SubContent.Children.Add(Row("Автоматический выбор", "Самый быстрый сервер. Рекомендуем", "При сбое сервер сменится сам", "", "Muted",
            string.IsNullOrEmpty(status?.pinnedId), true, () => Pick("")));
        // Рабочие сверху, ниже те, что не отвечают
        foreach (var s in (status?.servers ?? []).OrderBy(s => s.delay < 0 ? 1 : 0))
        {
            var (text, color) = s switch
            {
                { delay: 0 } => ("", "Muted"),
                { delay: < 0 } => ("Не отвечает", "Red"),
                _ => ($"{s.delay} мс", s.delay < 400 ? "Green" : "Amber")
            };
            SubContent.Children.Add(Row(s.name, s.details, "", text, color, status?.pinnedId == s.id, true, () => Pick(s.id)));
            SubContent.Children.Add(ServerButtons(s));
        }
        var add = new Button { Theme = ThemeOf("LinkButton"), Content = "Добавить подключение", HorizontalAlignment = HorizontalAlignment.Left };
        add.Click += OnOpenLink;
        SubContent.Children.Add(add);
    }

    private async void Pick(string id)
    {
        Open(Page.Home);
        await Try(() => service.Do("pin", new JsonObject { ["id"] = id }));
    }

    private Button Row(string title, string details, string note, string mark, string color, bool selected, bool enabled, Action click)
    {
        var texts = new StackPanel();
        texts.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        foreach (var line in new[] { details, note }.Where(line => line.Length > 0))
            texts.Children.Add(new TextBlock { Text = line, Classes = { "small" }, Margin = new Thickness(0, 2, 0, 0) });
        var right = new TextBlock { Text = mark, Foreground = Paint(color), FontSize = 13, Margin = new Thickness(10, 1, 0, 0) };
        DockPanel.SetDock(right, Dock.Right);
        var row = new Button
        {
            Theme = ThemeOf("CardButton"), IsEnabled = enabled, Margin = new Thickness(0, 0, 0, 8),
            Content = new DockPanel { Children = { right, texts } }
        };
        if (selected) row.BorderBrush = Paint("Accent");
        row.Click += (_, _) => click();
        return row;
    }

    private Border Card(params Control[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return new Border { Classes = { "card" }, Child = panel, Margin = new Thickness(0, 0, 0, 12) };
    }
}
