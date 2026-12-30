using System;
using System.Linq;
using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace Razvilka;

/// <summary>Окно и значок в трее. VPN держит служба: закрытие программы его не выключает.</summary>
public partial class App
{
    private const string DefaultPipe = "app.razvilka.vpn";
    private Mutex? single;
    private Forms.NotifyIcon? tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var pipe = Argument(e.Args, "--pipe=") ?? DefaultPipe;
        single = new Mutex(true, @"Local\" + pipe, out var first);
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + pipe + ".show");
        if (!first)
        {
            show.Set(); // уже запущена: показываем её окно
            Shutdown();
            return;
        }

        Scheme.Load();
        var service = new Service(pipe);
        var window = new MainWindow(service);
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatcher.BeginInvoke(window.ShowFront), null, -1, false);
        AddTray(service, window);
        _ = service.RunAsync();

        if (Argument(e.Args, "--shot=") is { } folder) _ = Shots.TakeAsync(window, folder);
        else if (!e.Args.Contains("--hidden")) window.ShowFront();
    }

    private static string? Argument(string[] args, string name) =>
        args.FirstOrDefault(a => a.StartsWith(name))?.Substring(name.Length);

    private void AddTray(Service service, MainWindow window)
    {
        var toggle = new Forms.ToolStripMenuItem("Включить VPN", null, (_, _) => window.Toggle());
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть Razvilka", null, (_, _) => window.ShowFront());
        menu.Items.Add(toggle);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Закрыть программу", null, (_, _) => Shutdown());
        using var icon = GetResourceStream(new Uri("razvilka.ico", UriKind.Relative))!.Stream;
        tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize),
            Text = "Razvilka", ContextMenuStrip = menu, Visible = true
        };
        tray.MouseClick += (_, click) => { if (click.Button == Forms.MouseButtons.Left) window.ShowFront(); };
        tray.BalloonTipClicked += (_, _) => window.ShowFront();
        window.ToggledByKey += text => tray.ShowBalloonTip(3000, "Razvilka", text, Forms.ToolTipIcon.None);
        service.Changed += status => Dispatcher.BeginInvoke(() =>
        {
            var kind = status?.state.kind;
            toggle.Enabled = status?.Ready() == true;
            toggle.Text = kind is "on" or "connecting" ? "Выключить VPN" : "Включить VPN";
            tray.Text = kind switch
            {
                "on" => "Razvilka: VPN работает",
                "connecting" => "Razvilka: подключаемся",
                "off" => "Razvilka: VPN выключен",
                _ => "Razvilka: служба не отвечает"
            };
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        base.OnExit(e);
    }
}
