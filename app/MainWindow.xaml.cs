using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Razvilka;

public partial class MainWindow
{
    private enum Page { Home, Servers, Direct, Check, Link, Traffic, Color, Help, Agent, Update, Code, Share }

    private readonly Service service;
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private Status? status;
    private Page page = Page.Home;
    private string? shownKind;
    private string? refreshError;
    private bool refreshing, stuck;

    public MainWindow(Service service)
    {
        this.service = service;
        InitializeComponent();
        BuildSide();
        ApplyMode();
        service.Changed += next => Dispatcher.BeginInvoke(() => Apply(next));
        hotKey.Pressed += OnHotKey;
        clock.Tick += (_, _) => ShowUptime();
        SourceInitialized += (_, _) => Native.DarkTitle(new WindowInteropHelper(this).Handle);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && page != Page.Home) { OnBack(this, e); e.Handled = true; } };
        IsVisibleChanged += (_, _) => { if (IsVisible) _ = Refresh(); };
        Render();
    }

    public void ShowFront()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Крестик прячет окно в трей: программа рядом, а VPN держит служба.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
        Open(Page.Home);
    }

    private bool turnOnNext; // нажали «Включить» без подключений: включим, как только появятся

    /// <summary>Добавили подключение.</summary>
    private async void Enter()
    {
        var turnOn = turnOnNext;
        Open(Page.Home);
        if (turnOn) await Try(() => service.Do("on"));
    }

    /// <summary>Окна может и не быть на экране, поэтому о нажатии говорит уведомление.</summary>
    public event Action<string>? ToggledByKey;

    private void OnHotKey()
    {
        if (status == null) return;
        if (!status.Ready()) ShowFront(); // нужно подключение
        else if (!IsActive) ToggledByKey?.Invoke(status.state.kind == "off" ? "Включаем VPN" : "VPN выключен");
        Toggle();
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
        FrameworkElement shown = next == Page.Home ? HomePage : SubPage;
        if (SystemParameters.ClientAreaAnimation)
            shown.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }

    private static Visibility If(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    private Brush Paint(string name) => (Brush)FindResource(name);

    private void Render()
    {
        HomePage.Visibility = If(page == Page.Home);
        SubPage.Visibility = If(page > Page.Home);
        SubTitle.Text = page switch { Page.Servers => "Сервер", Page.Direct => "Фильтр", Page.Link => "Новое подключение", Page.Code => "QR-код", Page.Traffic => "Трафик", Page.Share => "Раздать VPN", Page.Color => "Настройки", Page.Help => "Не работает?", Page.Agent => "ИИ-агенты", Page.Update => "Обновления", _ => "Проверка" };
        RefreshItem.Visibility = If(status?.Ready() == true);

        MenuButton.Content = "☰";
        MenuButton.Visibility = If(status != null);
        RenderSide();
        var state = status?.state;
        PowerButton.IsEnabled = status != null;
        PowerText.Text = state?.kind switch { "on" => "Выключить", "connecting" => "Отменить", _ => "Включить" };
        System.Windows.Automation.AutomationProperties.SetName(PowerButton, PowerText.Text + " VPN");
        StateTitle.Text = state?.kind switch { "on" => "VPN работает", "connecting" => "Подключаемся", "off" => "VPN выключен", _ => "Запускаемся" };
        StateText.Text = state == null ? "Ждём службу Razvilka" : state.text ?? "Нажмите на кнопку, чтобы включить";
        StateText.Foreground = Paint(state is { kind: "off", text: not null } ? "Red" : "Muted");
        ShowUptime();
        Animate(state?.kind ?? "off");

        stuck = Stuck();
        var notice = stuck ? "Не получается подключиться?" : refreshError;
        NoticeBox.Visibility = If(notice != null && status != null);
        NoticeText.Text = notice;
        NoticeButton.Content = stuck ? "Помочь" : "Повторить";

        ShowUpdate();
        if (page == Page.Update) ShowUpdates();
        LimitCards();
        var servers = status?.servers ?? [];
        var ready = status?.Ready() == true;
        ServerCard.Visibility = If(status != null);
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
        UpdateBox.Visibility = If(update != null && (update.ready || update.installing || waiting || update.error != null || updateError != null));
        if (update == null) return;
        UpdateTitle.Text = update.installing ? "Обновляем…" : waiting ? "Скачиваем обновление…" : "Есть новая версия " + update.version;
        UpdateText.Text = update.installing ? "Программа сама откроется снова. VPN прервётся на несколько секунд"
            : waiting ? $"{update.progress:P0}" : updateError ?? update.error ?? update.notes ?? "";
        UpdateText.Foreground = Paint(!update.installing && !waiting && (updateError ?? update.error) != null ? "Red" : "Muted");
        UpdateText.Visibility = If(UpdateText.Text.Length > 0);
        UpdateButton.Visibility = If(!update.installing && !waiting);
    }

    private bool updateAsked;
    private string? updateError;

    private async void OnUpdate(object sender, RoutedEventArgs e)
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

    /// <summary>Бесконечная анимация идёт только во время подключения; если в Windows анимация выключена, её нет вовсе.</summary>
    private void Animate(string kind)
    {
        if (kind == shownKind) return;
        var moving = SystemParameters.ClientAreaAnimation && shownKind != null;
        shownKind = kind;
        var on = kind == "on";
        var idle = (Color)FindResource("IdleColor");
        Face.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(on ? Scheme.Current.Accent : idle, Length(500)));
        Fade(Ring, kind == "connecting" ? 1 : 0);

        var breathing = kind == "connecting" && SystemParameters.ClientAreaAnimation;
        var halo = breathing
            ? new DoubleAnimation(0.78, 1, TimeSpan.FromSeconds(1.1)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }
            : new DoubleAnimation(on ? 0.8 : kind == "connecting" ? 1 : 0.6, Length(500));
        halo.EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut };
        Halo.BeginAnimation(ScaleTransform.ScaleXProperty, halo);
        Halo.BeginAnimation(ScaleTransform.ScaleYProperty, halo);
        Spin.BeginAnimation(RotateTransform.AngleProperty,
            breathing ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever } : null);

        Duration Length(int ms) => TimeSpan.FromMilliseconds(moving ? ms : 0);
        void Fade(UIElement element, double value) =>
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(value, Length(600)));
    }

    // ---------- Главный экран ----------

    private void OnToggle(object sender, RoutedEventArgs e) => Toggle();
    private void OnMenu(object sender, RoutedEventArgs e) => Menu.IsOpen = true;
    private void OnOpenServers(object sender, RoutedEventArgs e) => Open(status?.Ready() == true ? Page.Servers : Page.Link);
    private void OnBack(object sender, RoutedEventArgs e) => Open(page == Page.Code ? Page.Servers : Page.Home);
    private void OnOpenCheck(object sender, RoutedEventArgs e) { Menu.IsOpen = false; Open(Page.Check); }
    private void OnOpenDirect(object sender, RoutedEventArgs e) { Menu.IsOpen = false; Open(Page.Direct); }
    private void OnOpenTraffic(object sender, RoutedEventArgs e) { Menu.IsOpen = false; Open(Page.Traffic); }
    private async void OnRefresh(object sender, RoutedEventArgs e) { Menu.IsOpen = false; await Refresh(); }

    private async void OnNotice(object sender, RoutedEventArgs e)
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
        var add = new Button { Style = (Style)FindResource("LinkButton"), Content = "Добавить подключение", HorizontalAlignment = HorizontalAlignment.Left };
        add.Click += OnOpenLink;
        SubContent.Children.Add(add);
    }

    private async void Pick(string id)
    {
        Open(Page.Home);
        await Try(() => service.Do("pin", new { id }));
    }

    private Button Row(string title, string details, string note, string mark, string color, bool selected, bool enabled, Action click)
    {
        var texts = new StackPanel();
        texts.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        foreach (var line in new[] { details, note }.Where(line => line.Length > 0))
            texts.Children.Add(new TextBlock { Text = line, Style = (Style)FindResource("Small"), Margin = new Thickness(0, 2, 0, 0) });
        var right = new TextBlock { Text = mark, Foreground = Paint(color), FontSize = 13, Margin = new Thickness(10, 1, 0, 0) };
        DockPanel.SetDock(right, Dock.Right);
        var row = new Button
        {
            Style = (Style)FindResource("CardButton"), IsEnabled = enabled, Margin = new Thickness(0, 0, 0, 8),
            Content = new DockPanel { Children = { right, texts } }
        };
        if (selected) row.BorderBrush = Paint("Accent");
        row.Click += (_, _) => click();
        return row;
    }

    private Border Card(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return new Border { Style = (Style)FindResource("CardBox"), Child = panel, Margin = new Thickness(0, 0, 0, 12) };
    }
}
