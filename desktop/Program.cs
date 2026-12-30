using System;
using Avalonia;

namespace Razvilka;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Папка, из которой запустили, может быть закрыта для нас: тогда в macOS не запустится ни одна вспомогательная программа
        System.IO.Directory.SetCurrentDirectory("/");
        if (!Single.Start(args)) return; // уже запущена: она покажет своё окно
        AppBuilder.Configure<App>().UsePlatformDetect()
            // Меню внутри окна, а не отдельным окном системы: оно закрывается посреди щелчка, и macOS этого не прощает
            .With(new AvaloniaNativePlatformOptions { OverlayPopups = true })
#pragma warning disable AVALONIA_X11_CSD // без этого Linux рисует свою полосу заголовка
            .With(new X11PlatformOptions { EnableDrawnDecorations = true })
#pragma warning restore AVALONIA_X11_CSD
            .StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }
}
