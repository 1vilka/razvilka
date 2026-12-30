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
        BuildNav();
        ApplyMode();
        BuildTitle();
        service.Changed += next => Dispatcher.UIThread.Post(() => Apply(next));
        clock.Tick += (_, _) => ShowUptime();
        Closing += OnClosing;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || !sheetOpen && page == Page.Home) return;
            if (sheetOpen) CloseSheet(); else OnBack(this, e);
            e.Handled = true;
        }, RoutingStrategies.Bubble);
        Shade.PointerPressed += (_, _) => CloseSheet();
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
        SubScroll.Offset = default;
    }

    private IBrush Paint(string name) => Scheme.Live.TryGetValue(name, out var brush) ? brush : (IBrush)this.FindResource(name)!;
    private Avalonia.Styling.ControlTheme ThemeOf(string name) => (Avalonia.Styling.ControlTheme)this.FindResource(name)!;

    private void Render()
    {
        HomePage.IsVisible = page == Page.Home;
        SubPage.IsVisible = page > Page.Home;
        SubTitle.Text = page switch { Page.Servers => "Серверы", Page.Direct => "Правила", Page.Link => "Новое подключение", Page.Code => "QR-код", Page.Traffic => "Трафик", Page.Share => "Раздать VPN", Page.Color => "Цвет", Page.Help => "Не работает?", Page.Agent => "ИИ-агенты", Page.Update => "Обновления", _ => "Проверка" };
        var state = status?.state;
        PowerButton.IsEnabled = status != null;
        PowerText.Text = state?.kind switch { "on" => "Выключить", "connecting" => "Отменить", _ => "Включить" };
        AutomationProperties.SetName(PowerButton, PowerText.Text + " VPN");
        StateTitle.Text = state?.kind switch { "on" => "VPN\nработает", "connecting" => "VPN\nвключается", "off" => "VPN\nвыключен", _ => "Запускаемся" };
        var on = state?.kind == "on";
        StateText.Text = state == null ? "Ждём службу Razvilka" : state.text ?? "Интернет идёт напрямую";
        StateText.Foreground = Paint(state is { kind: "off", text: not null } ? "Red" : "Muted");
        ShowUptime();
        Animate(state?.kind ?? "off");

        stuck = Stuck();
        var notice = stuck ? "Не получается подключиться?" : refreshError;
        NoticeBox.IsVisible = notice != null && status != null;
        NoticeText.Text = notice;
        NoticeButton.Content = stuck ? "Помочь" : "Повторить";

        RenderNav(on);
        ShowUpdate();
        if (page == Page.Update) ShowUpdates();
        LimitCards();
        var servers = status?.servers ?? [];
        var ready = status?.Ready() == true;
        ServerCard.IsVisible = status != null;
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

    /// <summary>Бесконечная анимация идёт только во время подключения; если в системе анимация выключена, её нет вовсе.</summary>
    private void Animate(string kind)
    {
        if (kind == shownKind) return;
        Stage.Classes.Set("still", !Motion.On || shownKind == null);
        shownKind = kind;
        var connecting = kind == "connecting";
        // При включении кнопка белеет быстро: из-под неё уже расходится цвет
        var quick = TimeSpan.FromMilliseconds(kind == "on" ? 220 : 500);
        // Кнопка всегда самое заметное в окне: на тёмном она цветная, на цветном белая
        PowerButton.Transitions = Stage.Classes.Contains("still") ? null :
        [
            new Avalonia.Animation.BrushTransition { Property = BackgroundProperty, Duration = quick },
            new Avalonia.Animation.BrushTransition { Property = ForegroundProperty, Duration = quick }
        ];
        PowerButton.Background = new SolidColorBrush(kind switch { "on" => Colors.White, "off" => Scheme.Current.Accent, _ => Color.FromRgb(0x24, 0x24, 0x28) });
        PowerButton.Foreground = new SolidColorBrush(kind == "on" ? Scheme.Current.Fill : Colors.White);
        PillIcon.IsVisible = !connecting;
        PillRing.IsVisible = connecting;
        PillRing.Classes.Set("spinning", connecting && Motion.On);
        Ring.Opacity = connecting ? 1 : 0;
        Halo.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(connecting ? "scale(1)" : "scale(0.6)");
        Halo.Classes.Set("breathing", connecting && Motion.On);
        Ring.Classes.Set("spinning", connecting && Motion.On);
    }

    // ---------- Главный экран ----------

    private void OnToggle(object? sender, RoutedEventArgs e) => Toggle();
    private void OnOpenServers(object? sender, RoutedEventArgs e) => Open(status?.Ready() == true ? Page.Servers : Page.Link);
    private void OnBack(object? sender, RoutedEventArgs e) => Open(page == Page.Code ? Page.Servers : Page.Home);
    private async void OnRefresh(object? sender, RoutedEventArgs e) { CloseSheet(); await Refresh(); }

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
        var add = new Button { Theme = ThemeOf("LinkButton"), Content = "Добавить подключение", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 4, 0, 0) };
        add.Click += OnOpenLink;
        SubContent.Children.Add(add);
    }

    private async void Pick(string id)
    {
        Open(Page.Home);
        await Try(() => service.Do("pin", new JsonObject { ["id"] = id }));
    }

    private Button Row(string title, string details, string note, string mark, string color, bool selected, Action click, Panel? footer = null)
    {
        var texts = new StackPanel { Children = { new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis } } };
        foreach (var line in new[] { details, note }.Where(line => line.Length > 0))
            texts.Children.Add(new TextBlock { Text = line, Classes = { "small" }, Margin = new Thickness(0, 3, 0, 0), Foreground = Paint(selected ? "PickMuted" : "Muted") });
        if (footer != null) texts.Children.Add(footer);
        if (footer != null && selected) foreach (var button in footer.Children.OfType<Button>()) button.Foreground = Paint("PickText");
        var right = new TextBlock { Text = mark, Foreground = Paint(selected ? "PickText" : color), Classes = { "heading" }, FontSize = 16, Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(right, Dock.Right);
        return Choice(new DockPanel { Children = { right, texts } }, selected, click);
    }

    /// <summary>Плашка, которую выбирают. Выбранная — белая.</summary>
    private Button Choice(Control content, bool selected, Action click)
    {
        var row = new Button { Theme = ThemeOf(selected ? "Tab" : "CardButton"), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 10), Content = content };
        if (selected)
        {
            row.Background = Brushes.White;
            row.Foreground = Paint("PickText");
            row.FontWeight = FontWeight.Normal;
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            row.Padding = new Thickness(20, 17, 20, 17);
            row.CornerRadius = new CornerRadius(26);
        }
        // Внутри бывают свои кнопки, их нажатие доходит и сюда
        row.Click += (_, e) => { if (e.Source == row) click(); };
        return row;
    }

    private Border Card(params Control[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return new Border { Classes = { "card" }, Child = panel, Margin = new Thickness(0, 0, 0, 12) };
    }
}
