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
        PillRing.RenderTransform = Spin;
        BuildNav();
        ApplyMode();
        BuildTitle();
        service.Changed += next => Dispatcher.BeginInvoke(() => Apply(next));
        hotKey.Pressed += OnHotKey;
        clock.Tick += (_, _) => ShowUptime();
        SourceInitialized += (_, _) => Native.DarkTitle(new WindowInteropHelper(this).Handle);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !sheetOpen && page == Page.Home) return;
            if (sheetOpen) CloseSheet(); else OnBack(this, e);
            e.Handled = true;
        };
        Shade.MouseLeftButtonDown += (_, _) => CloseSheet();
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
        CloseSheet();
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
    private Brush Paint(string name) => Scheme.Live.TryGetValue(name, out var brush) ? brush : (Brush)FindResource(name);

    private void Render()
    {
        HomePage.Visibility = If(page == Page.Home);
        SubPage.Visibility = If(page > Page.Home);
        SubTitle.Text = page switch { Page.Servers => "Серверы", Page.Direct => "Правила", Page.Link => "Новое подключение", Page.Code => "QR-код", Page.Traffic => "Трафик", Page.Share => "Раздать VPN", Page.Color => "Настройки", Page.Help => "Не работает?", Page.Agent => "ИИ-агенты", Page.Update => "Обновления", _ => "Проверка" };
        var state = status?.state;
        PowerButton.IsEnabled = status != null;
        PowerText.Text = state?.kind switch { "on" => "Выключить", "connecting" => "Отменить", _ => "Включить" };
        System.Windows.Automation.AutomationProperties.SetName(PowerButton, PowerText.Text + " VPN");
        StateTitle.Text = state?.kind switch { "on" => "VPN\nработает", "connecting" => "VPN\nвключается", "off" => "VPN\nвыключен", _ => "Запускаемся" };
        var on = state?.kind == "on";
        StateText.Text = state == null ? "Ждём службу Razvilka" : state.text ?? "Интернет идёт напрямую";
        StateText.Foreground = Paint(state is { kind: "off", text: not null } ? "Red" : "Muted");
        ShowUptime();
        Animate(state?.kind ?? "off");

        stuck = Stuck();
        var notice = stuck ? "Не получается подключиться?" : refreshError;
        NoticeBox.Visibility = If(notice != null && status != null);
        NoticeText.Text = notice;
        NoticeButton.Content = stuck ? "Помочь" : "Повторить";

        RenderNav(on);
        ShowUpdate();
        if (page == Page.Update) ShowUpdates();
        LimitCards();
        var servers = status?.servers ?? [];
        var ready = status?.Ready() == true;
        ServerCard.Visibility = If(status != null);
        var pinned = servers.Find(s => s.id == status!.pinnedId);
        var current = on ? servers.Find(s => s.id == state!.serverId) : null;
        var speed = current is { delay: > 0 } ? $"{current.delay} мс" : null;
        ServerTitle.Text = pinned?.name ?? (on ? state!.serverName : "Автоматический выбор");
        ServerText.Text = pinned == null ? !on ? "Самый быстрый сервер" : speed == null ? "Автоматический выбор" : speed + " · автовыбор"
            : on && state!.serverId != pinned.id ? $"Не отвечает, временно работает «{state.serverName}»"
            : speed ?? pinned.details;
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
            StateText.Text = Words(time);
            clock.IsEnabled = IsVisible;
        }
        else clock.Stop();
    }

    /// <summary>«12 минут 47 секунд»: секунды видны только первый час.</summary>
    private static string Words(TimeSpan time)
    {
        var (hours, minutes, seconds) = ((int)time.TotalHours, time.Minutes, time.Seconds);
        if (hours > 0) return Count(hours, "час", "часа", "часов") + (minutes > 0 ? " " + Count(minutes, "минута", "минуты", "минут") : "");
        return (minutes > 0 ? Count(minutes, "минута", "минуты", "минут") + " " : "") + Count(seconds, "секунда", "секунды", "секунд");

        static string Count(int n, string one, string few, string many) =>
            n + " " + (n % 100 is >= 11 and <= 14 ? many : (n % 10) switch { 1 => one, 2 or 3 or 4 => few, _ => many });
    }

    /// <summary>Бесконечная анимация идёт только во время подключения; если в Windows анимация выключена, её нет вовсе.</summary>
    private void Animate(string kind)
    {
        if (kind == shownKind) return;
        var moving = SystemParameters.ClientAreaAnimation && shownKind != null;
        shownKind = kind;
        // При включении кнопка белеет быстро: из-под неё уже расходится цвет
        // Кнопка всегда самое заметное в окне: на тёмном она цветная, на цветном белая
        Tint(Face, kind switch { "on" => Colors.White, "off" => Scheme.Current.Accent, _ => (Color)FindResource("IdleColor") });
        Tint(Ink, kind == "on" ? Scheme.Current.Fill : Colors.White);
        PillIcon.Visibility = If(kind != "connecting");
        PillRing.Visibility = If(kind == "connecting");
        Fade(Ring, kind == "connecting" ? 1 : 0);

        var breathing = kind == "connecting" && SystemParameters.ClientAreaAnimation;
        var halo = breathing
            ? new DoubleAnimation(0.86, 1, TimeSpan.FromSeconds(1.1)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }
            : new DoubleAnimation(kind == "connecting" ? 1 : 0.6, Length(500));
        halo.EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut };
        Halo.BeginAnimation(ScaleTransform.ScaleXProperty, halo);
        Halo.BeginAnimation(ScaleTransform.ScaleYProperty, halo);
        Spin.BeginAnimation(RotateTransform.AngleProperty,
            breathing ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever } : null);

        Duration Length(int ms) => TimeSpan.FromMilliseconds(moving ? ms : 0);
        void Tint(SolidColorBrush brush, Color color) =>
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, Length(kind == "on" ? 220 : 500)));
        void Fade(UIElement element, double value) =>
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(value, Length(kind == "on" ? 220 : 600)));
    }

    // ---------- Главный экран ----------

    private void OnToggle(object sender, RoutedEventArgs e) => Toggle();
    private void OnOpenServers(object sender, RoutedEventArgs e) => Open(status?.Ready() == true ? Page.Servers : Page.Link);
    private void OnBack(object sender, RoutedEventArgs e) => Open(page == Page.Code ? Page.Servers : Page.Home);
    private async void OnRefresh(object sender, RoutedEventArgs e) { CloseSheet(); await Refresh(); }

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
            string.IsNullOrEmpty(status?.pinnedId), () => Pick("")));
        // Рабочие сверху, ниже те, что не отвечают
        foreach (var s in (status?.servers ?? []).OrderBy(s => s.delay < 0 ? 1 : 0))
        {
            var (text, color) = s switch
            {
                { delay: 0 } => ("", "Muted"),
                { delay: < 0 } => ("Не отвечает", "Red"),
                _ => ($"{s.delay} мс", s.delay < 150 ? "Green" : "Amber")
            };
            SubContent.Children.Add(Row(s.name, s.details, "", text, color, status?.pinnedId == s.id, () => Pick(s.id), ServerButtons(s)));
        }
        var add = new Button { Style = (Style)FindResource("LinkButton"), Content = "Добавить подключение", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 4, 0, 0) };
        add.Click += OnOpenLink;
        SubContent.Children.Add(add);
    }

    private async void Pick(string id)
    {
        Open(Page.Home);
        await Try(() => service.Do("pin", new { id }));
    }

    private Button Row(string title, string details, string note, string mark, string color, bool selected, Action click, Panel? footer = null)
    {
        var texts = new StackPanel { Children = { new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis } } };
        foreach (var line in new[] { details, note }.Where(line => line.Length > 0))
            texts.Children.Add(new TextBlock { Text = line, Style = (Style)FindResource("Small"), Margin = new Thickness(0, 3, 0, 0), Foreground = Paint(selected ? "PickMuted" : "Muted") });
        if (footer != null) texts.Children.Add(footer);
        if (footer != null && selected) foreach (var button in footer.Children.OfType<Button>()) button.Foreground = Paint("PickText");
        var right = new TextBlock { Text = mark, Foreground = Paint(selected ? "PickText" : color), Style = (Style)FindResource("Heading"), FontSize = 16, Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(right, Dock.Right);
        return Choice(new DockPanel { Children = { right, texts } }, selected, click);
    }

    /// <summary>Плашка, которую выбирают. Выбранная — белая.</summary>
    private Button Choice(UIElement content, bool selected, Action click)
    {
        var row = new Button { Style = (Style)FindResource(selected ? "Tab" : "CardButton"), Margin = new Thickness(0, 0, 0, 10), Content = content };
        if (selected)
        {
            row.Background = Brushes.White;
            row.Foreground = Paint("PickText");
            row.FontWeight = FontWeights.Normal;
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            row.Padding = new Thickness(21, 18, 21, 18);
            row.SetValue(Border.CornerRadiusProperty, new CornerRadius(26));
        }
        // Внутри бывают свои кнопки, их нажатие доходит и сюда
        row.Click += (_, e) => { if (e.Source == row) click(); };
        return row;
    }

    private Border Card(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return new Border { Style = (Style)FindResource("CardBox"), Child = panel, Margin = new Thickness(0, 0, 0, 12) };
    }
}
