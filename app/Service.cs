using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Razvilka;

// Имена полей — как в JSON службы, поэтому с маленькой буквы
#pragma warning disable IDE1006
public sealed class Status
{
    public string version { get; set; } = "";
    public Update? update { get; set; }
    public VpnState state { get; set; } = new();
    public List<Server> servers { get; set; } = [];
    /// <summary>Есть к чему подключаться.</summary>
    public bool Ready() => servers.Count > 0;
    public string? pinnedId { get; set; }
    public bool russianDirect { get; set; }
    public bool blockAds { get; set; }
    public Share? share { get; set; }
    public List<string> directApps { get; set; } = [];
    public List<Site> sites { get; set; } = [];
    public List<AppRoute> apps { get; set; } = [];
    /// <summary>id сервера для остального трафика; нет — основной.</summary>
    public string? tcp { get => tcpRoute; set => tcpRoute = string.IsNullOrEmpty(value) ? null : value; }
    public string? udp { get => udpRoute; set => udpRoute = string.IsNullOrEmpty(value) ? null : value; }
    private string? tcpRoute, udpRoute;
}

/// <summary>Раздача VPN в домашней сети. address нет — компьютер не дома.</summary>
public sealed class Share
{
    public bool on { get; set; }
    public string? address { get; set; }
    public int port { get; set; }
    public string? trouble { get; set; }
}

/// <summary>Ответ на «Не работает». turnOn — осталось включить VPN.</summary>
public sealed class Diagnosis
{
    public string title { get; set; } = "";
    public string text { get; set; } = "";
    public bool good { get; set; }
    public List<Step> steps { get; set; } = [];
    public bool turnOn { get; set; }
}

public sealed class Step { public string name { get; set; } = ""; public string result { get; set; } = ""; public bool ok { get; set; } }

public sealed class Update
{
    public string version { get; set; } = "";
    public string? notes { get; set; }
    public bool ready { get; set; }
    public double progress { get; set; }
    public bool installing { get; set; }
    public string? error { get; set; }
}

public sealed class VpnState
{
    public string kind { get; set; } = "off";
    public string? text { get; set; }
    public string? serverId { get; set; }
    public string? serverName { get; set; }
    public string? since { get; set; }
}

public sealed class Server
{
    public string id { get; set; } = "";
    public string name { get; set; } = "";
    public string details { get; set; } = "";
    public long delay { get; set; }
    /// <summary>Можно показать QR-код.</summary>
    public bool code { get; set; }
    /// <summary>Не отвечает: правила, которые на него ссылаются, пока работают через основной.</summary>
    public bool replaced { get; set; }
}

/// <summary>Программа со своим подключением, route — id сервера.</summary>
public sealed class AppRoute { public string path { get; set; } = ""; public string route { get; set; } = ""; }

/// <summary>route: direct — без VPN, proxy — через VPN, block — заблокирован, иначе id сервера.</summary>
public sealed class Site { public string address { get; set; } = ""; public string route { get; set; } = ""; }

public sealed class SeenAs
{
    public string ip { get; set; } = "";
    public string place { get; set; } = "";
    public string provider { get; set; } = "";
}

/// <summary>ads — сколько раз заблокирована реклама.</summary>
public sealed class Usage { public long vpn { get; set; } public long direct { get; set; } public long ads { get; set; } public long down { get; set; } public long up { get; set; } }
public sealed class DayUsage { public string date { get; set; } = ""; public long vpn { get; set; } public long direct { get; set; } }
/// <summary>name пусто — удалённые серверы и дни, когда разбивки ещё не было.</summary>
public sealed class ServerUsage { public string name { get; set; } = ""; public long vpn { get; set; } }
public sealed class Traffic { public Usage today { get; set; } = new(); public Usage month { get; set; } = new(); public List<DayUsage> days { get; set; } = []; public List<ServerUsage> servers { get; set; } = []; }
public sealed class Look { public SeenAs? direct { get; set; } public SeenAs? vpn { get; set; } }
/// <summary>found пусто — стоит последняя версия.</summary>
public sealed class Versions { public string current { get; set; } = ""; public string found { get; set; } = ""; }
public sealed class Speed { public double down { get; set; } public double up { get; set; } }
#pragma warning restore IDE1006

/// <summary>Ошибка, текст которой можно показать пользователю.</summary>
public sealed class ServiceException(string message) : Exception(message);

/// <summary>Связь со службой: команды туда, состояние обратно. При обрыве подключается заново.</summary>
public sealed class Service(string pipeName)
{
    private sealed class Pending(Action<string, double>? progress)
    {
        public TaskCompletionSource<object?> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action<string, double>? Progress { get; } = progress;
    }

    private readonly JavaScriptSerializer json = new() { MaxJsonLength = 8 << 20 };
    private readonly ConcurrentDictionary<int, Pending> pending = new();
    private readonly SemaphoreSlim writing = new(1);
    private NamedPipeClientStream? pipe;
    private int lastId;

    /// <summary>null — служба не отвечает. Приходит не в потоке окна.</summary>
    public event Action<Status?>? Changed;

    public async Task RunAsync()
    {
        while (true)
        {
            try
            {
                using var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await stream.ConnectAsync(3000);
                pipe = stream;
                using var reader = new StreamReader(stream, Encoding.UTF8);
                while (await reader.ReadLineAsync() is { } line) Receive(line);
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException)
            {
            }
            pipe = null;
            foreach (var id in pending.Keys)
                if (pending.TryRemove(id, out var lost)) lost.Answer.TrySetException(NotRunning());
            Changed?.Invoke(null);
            await Task.Delay(1000);
        }
    }

    public Task Do(string command, object? args = null) => Send(command, args, null);

    public async Task<T> Get<T>(string command, object? args = null, Action<string, double>? progress = null) =>
        json.ConvertToType<T>(await Send(command, args, progress));

    private async Task<object?> Send(string command, object? args, Action<string, double>? progress)
    {
        var stream = pipe ?? throw NotRunning();
        var id = Interlocked.Increment(ref lastId);
        var request = pending[id] = new Pending(progress);
        var line = Encoding.UTF8.GetBytes(json.Serialize(new { id, @do = command, args }) + "\n");
        await writing.WaitAsync();
        try
        {
            await stream.WriteAsync(line, 0, line.Length);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            pending.TryRemove(id, out _);
            throw NotRunning();
        }
        finally
        {
            writing.Release();
        }
        return await request.Answer.Task;
    }

    private void Receive(string line)
    {
        var message = json.Deserialize<Dictionary<string, object?>>(line);
        if (message.TryGetValue("status", out var status))
        {
            Changed?.Invoke(json.ConvertToType<Status>(status));
            return;
        }
        var id = Convert.ToInt32(message["id"]);
        if (message.TryGetValue("progress", out var value) && value is Dictionary<string, object?> progress)
        {
            if (pending.TryGetValue(id, out var running))
                running.Progress?.Invoke((string)progress["kind"]!, Convert.ToDouble(progress["speed"]));
        }
        else if (pending.TryRemove(id, out var request))
        {
            if (message.TryGetValue("error", out var error) && error is string text)
                request.Answer.TrySetException(new ServiceException(text));
            else
                request.Answer.TrySetResult(message.TryGetValue("result", out var result) ? result : null);
        }
    }

    private static ServiceException NotRunning() => new("Служба Razvilka не запущена. Перезагрузите компьютер");
}
