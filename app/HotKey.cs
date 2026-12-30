using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace Razvilka;

/// <summary>Сочетание клавиш, которое включает и выключает VPN из любой программы. Выбор у каждого пользователя свой, поэтому хранит его окно.</summary>
internal sealed class HotKey : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    private const int Message = 0x0312, Id = 1;
    private const uint NoRepeat = 0x4000;
    private const string Default = "Control, Alt+B"; // не занято ни в Windows, ни в русской раскладке

    private static string Saved => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Razvilka", "hotkey");

    // Главное окно прячется и появляется, а это невидимое живёт, пока работает программа
    private readonly HwndSource source = new(new HwndSourceParameters("Razvilka hotkey") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });

    public event Action? Pressed;
    public bool On { get; private set; }
    public ModifierKeys Modifiers { get; private set; }
    public Key Key { get; private set; }

    public HotKey()
    {
        source.AddHook(OnMessage);
        Parse(Default);
        try
        {
            var lines = File.ReadAllLines(Saved);
            if (lines.Length > 1) Parse(lines[1]);
            if (lines.Length > 0 && lines[0] == "on") On = Register();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // ещё не включали
    }

    /// <summary>false — сочетание занято другой программой.</summary>
    public bool Turn(bool on)
    {
        UnregisterHotKey(source.Handle, Id);
        On = on && Register();
        if (On == on) Save();
        return On == on;
    }

    /// <summary>Если новое сочетание занято, остаётся прежнее.</summary>
    public bool Change(ModifierKeys modifiers, Key key)
    {
        var (oldModifiers, oldKey) = (Modifiers, Key);
        (Modifiers, Key) = (modifiers, key);
        if (Turn(true)) return true;
        (Modifiers, Key) = (oldModifiers, oldKey);
        Turn(true);
        return false;
    }

    /// <summary>Пока человек нажимает новое сочетание, старое срабатывать не должно.</summary>
    public void Pause() => UnregisterHotKey(source.Handle, Id);
    public void Resume() { if (On) On = Register(); }

    /// <summary>Одна буква без Ctrl, Alt или Win мешала бы печатать; функциональные клавиши годятся и с Shift.</summary>
    public static bool Fits(ModifierKeys modifiers, Key key) =>
        (modifiers & ~ModifierKeys.Shift) != 0 || modifiers == ModifierKeys.Shift && key is >= Key.F1 and <= Key.F24;

    public static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
        or Key.LWin or Key.RWin or Key.None or Key.DeadCharProcessed or Key.ImeProcessed;

    public override string ToString()
    {
        var names = new[] { (ModifierKeys.Control, "Ctrl"), (ModifierKeys.Alt, "Alt"), (ModifierKeys.Shift, "Shift"), (ModifierKeys.Windows, "Win") };
        var key = Key is >= Key.D0 and <= Key.D9 ? Key.ToString().Substring(1) : Key.ToString();
        return string.Join(" + ", names.Where(n => Modifiers.HasFlag(n.Item1)).Select(n => n.Item2).Concat([key]));
    }

    private void Parse(string text)
    {
        var parts = text.Split('+');
        if (parts.Length != 2 || !Enum.TryParse(parts[0], out ModifierKeys modifiers) || !Enum.TryParse(parts[1], out Key key)) return;
        if (Fits(modifiers, key)) (Modifiers, Key) = (modifiers, key);
    }

    private bool Register() =>
        RegisterHotKey(source.Handle, Id, (uint)Modifiers | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(Key));

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Saved)!);
            File.WriteAllLines(Saved, [On ? "on" : "off", $"{Modifiers}+{Key}"]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // выбор останется до закрытия
    }

    private IntPtr OnMessage(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message != Message) return IntPtr.Zero;
        handled = true;
        Pressed?.Invoke();
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterHotKey(source.Handle, Id);
        source.Dispose();
    }
}
