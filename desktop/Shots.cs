using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;

namespace Razvilka;

/// <summary>Снимки экранов для проверки вида: --shot=папка.</summary>
public partial class MainWindow
{
    /// <summary>Второй сервер, из Amnezia, и правила, которые на него ссылаются. Сам он не отвечает.</summary>
    private async Task RouteShotsAsync(Action<string> take)
    {
        const string file = "# Амнезия\n[Interface]\nPrivateKey = QMCfXpvqdS7Y1W6d9V1Zl1Vj0mGv0o7X1WmYwq3Kf0E=\nAddress = 10.8.1.2/32\nJc = 4\nJmin = 10\nJmax = 50\n" +
            "[Peer]\nPublicKey = xTIBA5rboUvnH4htodjb6e697QjLERt1NAB4mZqp8Dg=\nEndpoint = 127.0.0.1:4003";
        await service.Do("addLinks", new JsonObject { ["address"] = file });
        await Task.Delay(500);
        var amnezia = status!.servers.Find(s => s.name == "Амнезия")!.id;
        await service.Do("site", new JsonObject { ["address"] = "discord.com", ["route"] = amnezia });
        await service.Do("site", new JsonObject { ["address"] = "bank.ru", ["route"] = "direct" });
        await service.Do("rest", new JsonObject { ["method"] = "udp", ["route"] = amnezia });
        await service.Do("app", new JsonObject { ["address"] = Environment.ProcessPath, ["route"] = amnezia });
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

    internal async Task ShotsAsync(string folder, Action done)
    {
        Directory.CreateDirectory(folder);
        Show();
        Mode(false);
        await Task.Delay(2500);
        if (status?.Ready() == false)
        {
            foreach (var next in new[] { Page.Home, Page.Servers, Page.Update, Page.Color, Page.Link })
            {
                Open(next);
                await Task.Delay(1500);
                Take($"new-{next}".ToLowerInvariant());
            }
            Open(Page.Link);
            await Task.Delay(500);
            Take("link");
            await service.Do("addLinks", new JsonObject { ["address"] = "vless://11111111-1111-4111-8111-111111111111@127.0.0.1:4002?type=tcp#Мой сервер" });
            await Task.Delay(500);
            Open(Page.Home);
            Toggle();
            await Task.Delay(3000);
            await RouteShotsAsync(Take);
            Toggle();
            await Task.Delay(1000);
        }
        Open(Page.Home);
        await Task.Delay(300);
        Take("home-off");
        Toggle();
        await Task.Delay(300);
        Take("home-connecting");
        await Task.Delay(4000);
        Take("home-on");
        ShowSheet("Ещё", menuItems, true);
        await Task.Delay(700);
        Take("more");
        CloseSheet();
        await Task.Delay(300);
        foreach (var (address, route) in new[] { ("youtube.com, почта.рф", "proxy"), ("https://www.bank.ru/login", "direct"), ("ads.example.com", "block") })
            await service.Do("site", new JsonObject { ["address"] = address, ["route"] = route });
        foreach (var next in new[] { Page.Servers, Page.Direct, Page.Check, Page.Traffic, Page.Share, Page.Agent, Page.Update })
        {
            Open(next);
            await Task.Delay(next == Page.Check ? 9000 : 2500);
            Take(next.ToString().ToLowerInvariant());
        }
        Open(Page.Help);
        await Task.Delay(300);
        Take("help-checking");
        for (var i = 0; i < 80 && SubContent.Children.Count < 3; i++) await Task.Delay(500);
        Take("help");
        var before = Scheme.Current;
        foreach (var scheme in Scheme.All)
        {
            Recolor(scheme);
            foreach (var next in new[] { Page.Color, Page.Traffic, Page.Home })
            {
                Open(next);
                await Task.Delay(500);
                Take($"{scheme.Id}-{next}".ToLowerInvariant());
            }
        }
        Recolor(before);
        Open(Page.Home);
        _ = Confirm("Удалить «Мой сервер»?", "Чтобы вернуть сервер, понадобится та же ссылка.", "Удалить");
        await Task.Delay(300);
        Take("confirm");
        Ask.IsVisible = false;
        Toggle();
        await Task.Delay(1500);
        Take("home-off-again");
        Mode(true);
        ShowSheet("Ещё", menuItems, true);
        await Task.Delay(700);
        Take("compact-more");
        CloseSheet();
        await Task.Delay(300);
        foreach (var next in new[] { Page.Home, Page.Servers, Page.Agent })
        {
            Open(next);
            await Task.Delay(500);
            Take($"compact-{next}".ToLowerInvariant());
        }
        done();

        void Mode(bool narrow) // без сохранения: выбор человека снимки не меняют
        {
            compact = narrow;
            ApplyMode();
            Render();
        }

        void Take(string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)Root.Bounds.Width * 2, (int)Root.Bounds.Height * 2), new Vector(192, 192));
            image.Render(Root);
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            image.Save(file, new PngBitmapEncoderOptions());
        }
    }
}
