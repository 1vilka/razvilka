using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Razvilka;

/// <summary>
/// Цветовая схема. Фон и цвета состояний у всех одинаковые. Direct — «напрямую» на экране трафика: пара с Accent
/// проверена на тёмном фоне и для дальтоников, поэтому у разных схем он разный. Те же значения в razvilka-android, Scheme.kt.
/// </summary>
internal sealed class Scheme(string id, string title, int accent, int light, int direct)
{
    public readonly string Id = id, Title = title;
    public readonly Color Accent = Of(accent);
    public readonly Brush Direct = Solid(Of(direct));

    public static readonly Scheme[] All =
    [
        new("blue", "Синяя", 0x2563EB, 0x93C5FD, 0x16A34A),
        new("violet", "Фиолетовая", 0x8B5CF6, 0xC4B5FD, 0x16A34A),
        new("green", "Зелёная", 0x047857, 0x6EE7B7, 0x8B5CF6),
        new("pink", "Розовая", 0xDB2777, 0xF9A8D4, 0x0EA5E9),
        new("orange", "Оранжевая", 0xC2410C, 0xFDBA74, 0x3B82F6),
        new("gray", "Серая", 0x71717A, 0xD4D4D8, 0x16A34A)
    ];

    public static Scheme Current { get; private set; } = All[0];

    // Цвет у каждого пользователя компьютера свой, поэтому хранит его окно, а не служба
    private static string Saved => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Razvilka", "color");

    public static void Load()
    {
        string? id = null;
        try { id = File.ReadAllText(Saved).Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // ещё не выбирали
        (All.FirstOrDefault(s => s.Id == id) ?? All[0]).Apply();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Saved)!);
            File.WriteAllText(Saved, Id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // цвет останется до закрытия
    }

    public void Apply()
    {
        Current = this;
        var to = Application.Current.Resources;
        to["Accent"] = Solid(Accent);
        to["AccentLight"] = Solid(Of(light));
        to["AccentSoft"] = Solid(Fade(Accent, 0x2A));
        to["AccentHover"] = Solid(Color.FromRgb((byte)(Accent.R * 0.88), (byte)(Accent.G * 0.88), (byte)(Accent.B * 0.88)));
        to["Halo"] = Solid(Fade(Accent, 0x38));
    }

    private static Color Of(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    private static Color Fade(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
    private static Brush Solid(Color color) => Frozen(new SolidColorBrush(color));
    private static Brush Frozen(Brush brush) { brush.Freeze(); return brush; }
}
