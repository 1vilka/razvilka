using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Razvilka;

/// <summary>Снимки экранов для проверки вида (--shot=папка): окно открывается за пределами экрана.</summary>
internal static class Shots
{
    public static async Task TakeAsync(MainWindow window, string folder)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -5000;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
        Directory.CreateDirectory(folder);
        await window.ShotsAsync(name =>
        {
            var root = (FrameworkElement)window.Content;
            var image = new RenderTargetBitmap((int)root.ActualWidth * 2, (int)root.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
            image.Render(root);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            png.Save(file);
        });
        Application.Current.Shutdown();
    }
}

public partial class MainWindow
{
    private void Mode(bool narrow) // без сохранения: выбор человека снимки не меняют
    {
        compact = narrow;
        ApplyMode();
        Render();
    }

    /// <summary>Второй сервер, из Amnezia, и правила, которые на него ссылаются. Сам он не отвечает.</summary>
    private async Task RouteShotsAsync(Action<string> take)
    {
        const string file = "# Амнезия\n[Interface]\nPrivateKey = QMCfXpvqdS7Y1W6d9V1Zl1Vj0mGv0o7X1WmYwq3Kf0E=\nAddress = 10.8.1.2/32\nJc = 4\nJmin = 10\nJmax = 50\n" +
            "[Peer]\nPublicKey = xTIBA5rboUvnH4htodjb6e697QjLERt1NAB4mZqp8Dg=\nEndpoint = 127.0.0.1:4003";
        await service.Do("addLinks", new { address = file });
        await Task.Delay(500);
        var amnezia = status!.servers.Find(s => s.name == "Амнезия").id;
        await service.Do("site", new { address = "discord.com", route = amnezia });
        await service.Do("site", new { address = "bank.ru", route = "direct" });
        await service.Do("rest", new { method = "udp", route = amnezia });
        await service.Do("app", new { address = System.Reflection.Assembly.GetExecutingAssembly().Location, route = amnezia });
        Open(Page.Servers);
        await Task.Delay(500);
        take("routes-servers");
        var height = Height;
        Height = 1300; // экран длинный, нужен целиком
        Open(Page.Direct);
        await Task.Delay(2500);
        take("routes");
        OpenRoutes("discord.com", new[] { ("Без VPN", "Text", "direct"), ("Запретить", "Text", "block") }.Concat(ServerRoutes(null)).Append(("Удалить правило", "Red", "")), _ => Task.CompletedTask);
        await Task.Delay(700);
        take("rule");
        CloseSheet();
        await Task.Delay(20000); // две проверки подряд без ответа
        take("routes-replaced");
        Height = height;
    }

    internal async Task ShotsAsync(Action<string> take)
    {
        Mode(false);
        await Task.Delay(2500);
        if (status?.Ready() == false)
        {
            foreach (var next in new[] { Page.Home, Page.Servers, Page.Update, Page.Color, Page.Link })
            {
                Open(next);
                await Task.Delay(1500);
                take($"new-{next}".ToLowerInvariant());
            }
            const string link = "vless://11111111-1111-4111-8111-111111111111@127.0.0.1:4002?type=tcp#Мой сервер";
            Open(Page.Link);
            await Task.Delay(500);
            take("link");
            await service.Do("addLinks", new { address = link });
            await Task.Delay(500);
            ShowCode(status!.servers.Find(s => s.code));
            await Task.Delay(700);
            take("code");
            Open(Page.Home);
            await Task.Delay(1500);
            Toggle();
            await Task.Delay(3000);
            take("own-on");
            await RouteShotsAsync(take);
            await service.Do("share", new { enabled = true });
            shareDevice = 0;
            foreach (var next in new[] { Page.Share, Page.Traffic })
            {
                Open(next);
                await Task.Delay(1000);
                take($"new-{next}".ToLowerInvariant());
            }
            await service.Do("share", new { enabled = false });
            Toggle();
            await Task.Delay(1000);
        }
        Open(Page.Home);
        await Task.Delay(300);
        take("home-off");
        Toggle();
        await Task.Delay(300);
        take("home-connecting");
        await Task.Delay(4000);
        take("home-on");
        ShowSheet("Ещё", menuItems, true);
        await Task.Delay(700);
        take("more");
        CloseSheet();
        await Task.Delay(300);
        foreach (var (address, route) in new[] { ("youtube.com, почта.рф", "proxy"), ("https://www.bank.ru/login", "direct"), ("ads.example.com", "block") })
            await service.Do("site", new { address, route });
        foreach (var next in new[] { Page.Servers, Page.Direct, Page.Check, Page.Traffic, Page.Share, Page.Agent, Page.Update })
        {
            Open(next);
            await Task.Delay(next == Page.Check ? 9000 : 2500);
            take(next.ToString().ToLowerInvariant());
        }
        Open(Page.Help);
        await Task.Delay(300);
        take("help-checking");
        for (var i = 0; i < 80 && SubContent.Children.Count < 3; i++) await Task.Delay(500);
        take("help");
        var before = Scheme.Current;
        foreach (var scheme in Scheme.All)
        {
            Recolor(scheme);
            foreach (var next in new[] { Page.Color, Page.Traffic, Page.Home })
            {
                Open(next);
                await Task.Delay(500);
                take($"{scheme.Id}-{next}".ToLowerInvariant());
            }
        }
        Recolor(before);
        Open(Page.Home);
        Toggle();
        await Task.Delay(1500);
        take("home-off-again");
        Mode(true);
        ShowSheet("Ещё", menuItems, true);
        await Task.Delay(700);
        take("compact-more");
        CloseSheet();
        await Task.Delay(300);
        foreach (var next in new[] { Page.Home, Page.Servers, Page.Agent })
        {
            Open(next);
            await Task.Delay(500);
            take($"compact-{next}".ToLowerInvariant());
        }
    }
}
