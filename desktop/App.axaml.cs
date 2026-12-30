using System;
using System.Diagnostics;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Razvilka;

/// <summary>Окно и значок в трее. VPN держит служба: закрытие программы его не выключает.</summary>
public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        var args = desktop.Args ?? [];
        Scheme.Load();
        var service = new Service(Single.Argument(args, "--socket=") ?? "/var/run/razvilka/razvilka.sock");
        var window = new MainWindow(service);
        Single.Asked += () => Dispatcher.UIThread.Post(window.ShowFront);
        AddTray(service, window, desktop);
        if (this.TryGetFeature<IActivatableLifetime>() is { } activatable) // щелчок по значку в Dock
            activatable.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) window.ShowFront(); };
        _ = service.RunAsync();
        if (Single.Argument(args, "--shot=") is { } folder) _ = window.ShotsAsync(folder, () => desktop.Shutdown());
        else if (!args.Contains("--hidden")) window.ShowFront();
        base.OnFrameworkInitializationCompleted();
    }

    private void AddTray(Service service, MainWindow window, IClassicDesktopStyleApplicationLifetime desktop)
    {
        var open = new NativeMenuItem("Открыть Razvilka");
        open.Click += (_, _) => window.ShowFront();
        var toggle = new NativeMenuItem("Включить VPN");
        toggle.Click += (_, _) => window.Toggle();
        var close = new NativeMenuItem("Закрыть программу");
        close.Click += (_, _) => desktop.Shutdown();
        var tray = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Razvilka/razvilka.png"))), ToolTipText = "Razvilka",
            Menu = new NativeMenu { Items = { open, toggle, new NativeMenuItemSeparator(), close } }
        };
        tray.Clicked += (_, _) => window.ShowFront();
        TrayIcon.SetIcons(this, [tray]);
        string? first = null;
        service.Changed += status => Dispatcher.UIThread.Post(() =>
        {
            // Служба обновилась, а окно ещё старое: файл уже новый, запускаем его
            first ??= status?.version;
            if (status != null && status.version != first && Environment.ProcessPath is { } self)
            {
                Single.Release();
                Process.Start(self, window.IsVisible ? [] : ["--hidden"]);
                desktop.Shutdown();
                return;
            }
            var kind = status?.state.kind;
            toggle.IsEnabled = status?.Ready() == true;
            toggle.Header = kind is "on" or "connecting" ? "Выключить VPN" : "Включить VPN";
            tray.ToolTipText = kind switch
            {
                "on" => "Razvilka: VPN работает",
                "connecting" => "Razvilka: подключаемся",
                "off" => "Razvilka: VPN выключен",
                _ => "Razvilka: служба не отвечает"
            };
        });
    }
}
