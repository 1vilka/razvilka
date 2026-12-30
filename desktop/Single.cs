using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace Razvilka;

/// <summary>Второй запуск не открывает второе окно, а просит показать первое.</summary>
internal static class Single
{
    private static Socket? listener;
    public static event Action? Asked;

    public static string? Argument(string[] args, string name) => args.FirstOrDefault(a => a.StartsWith(name))?[name.Length..];

    public static bool Start(string[] args)
    {
        if (Argument(args, "--shot=") != null) return true;
        var folder = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (!Directory.Exists(folder)) folder = Path.GetTempPath(); // в macOS временная папка у каждого пользователя своя
        var address = new UnixDomainSocketEndPoint(Path.Combine(folder!, $"razvilka-window-{Environment.UserName}.sock"));
        using (var other = New())
        {
            try
            {
                other.Connect(address);
                return false;
            }
            catch (SocketException) { } // никого нет или остался файл от прошлого запуска
        }
        try
        {
            File.Delete(address.ToString()!);
            listener = New();
            listener.Bind(address);
            listener.Listen();
            _ = Accept(listener);
        }
        catch (Exception e) when (e is SocketException or IOException or UnauthorizedAccessException) { } // без этого тоже можно работать
        return true;
    }

    private static async Task Accept(Socket socket)
    {
        while (true)
        {
            (await socket.AcceptAsync()).Dispose();
            Asked?.Invoke();
        }
    }

    /// <summary>Освобождает место для новой версии окна.</summary>
    public static void Release() => listener?.Dispose();

    private static Socket New() => new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
}
