using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace Razvilka;

/// <summary>
/// Цветовая схема. Fill — фон с включённым VPN,
/// белый текст на нём читается. Direct — «напрямую» на экране трафика: пара с Accent
/// проверена на тёмном фоне и для дальтоников, поэтому у разных схем он разный. Те же значения в razvilka-android, Scheme.kt.
/// </summary>
internal sealed class Scheme(string id, string title, int accent, int light, int fill, int direct)
{
    public readonly string Id = id, Title = title;
    public readonly Color Accent = Of(accent), Fill = Of(fill);

    public static readonly Scheme[] All =
    [
        new("blue", "Синяя", 0x2563EB, 0x93C5FD, 0x1F4FE0, 0x16A34A),
        new("violet", "Фиолетовая", 0x8B5CF6, 0xC4B5FD, 0x6D3FE0, 0x16A34A),
        new("green", "Зелёная", 0x047857, 0x6EE7B7, 0x047857, 0x8B5CF6),
        new("pink", "Розовая", 0xDB2777, 0xF9A8D4, 0xC81E6B, 0x0EA5E9),
        new("orange", "Оранжевая", 0xC2410C, 0xFDBA74, 0xB93C0A, 0x3B82F6),
        new("gray", "Серая", 0x71717A, 0xD4D4D8, 0x52525B, 0x16A34A)
    ];

    public static Scheme Current { get; private set; } = All[0];

    // Цвет у каждого пользователя компьютера свой, поэтому хранит его окно, а не служба.
    // Без DoNotVerify путь пустой, если ~/.local/share ещё нет
    private static string Saved => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Razvilka", "color");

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

    /// <summary>Кисти для кода. Они живут всё время, меняется только цвет внутри, поэтому открытый экран перекрашивается сам.</summary>
    public static readonly Dictionary<string, SolidColorBrush> Live = [];

    private static bool filled;

    /// <param name="on">VPN работает: окно залито цветом, поэтому всё цветное на нём становится белым.</param>
    public void Apply(bool? on = null)
    {
        Current = this;
        filled = on ?? filled;
        var white = Colors.White;
        foreach (var (name, dark, bright) in new[]
        {
            ("Accent", Accent, white), ("AccentLight", Of(light), white), ("AccentHover", Mix(Accent, Colors.Black, 0.12), Fade(white, 0xE6)),
            ("OnAccent", white, Fill), ("Fill", Fill, Fill), ("Halo", Fade(Accent, 0x38), Fade(white, 0x33)), ("Direct", Of(direct), Fade(white, 0x73)),
            ("Muted", Of(0xA0A0A8), Fade(white, 0xDC)), ("Green", Of(0x4ADE80), Of(0xBBF7D0)), ("Amber", Of(0xFBBF24), Of(0xFDE68A)), ("Red", Of(0xF87171), Of(0xFECACA)),
            // Стекло: ровный полупрозрачный слой и тонкая линия, без градиентов
            ("Card", Fade(white, 0x12), Fade(white, 0x26)), ("Line", Fade(white, 0x14), Fade(white, 0x33)), ("Well", Fade(white, 0x12), Fade(white, 0x1F)),
            ("Hover", Fade(white, 0x1C), Fade(white, 0x38)), ("Outline", Fade(white, 0x2E), Fade(white, 0x66)),
            ("Bar", Of(0x242427), Mix(Fill, white, 0.18)),
            ("Sheet", Of(0x1C1C1F), Fill),
            // Выбранное: белая плашка
            ("PickText", Of(0x0D0D0F), Fill), ("PickMuted", Of(0x5A5A62), Mix(Fill, white, 0.12))
        }) Set(name, filled ? bright : dark);
        var to = Application.Current!.Resources;
        to["SystemAccentColor"] = Accent;
        to["TextControlBorderBrushFocused"] = Live["Accent"];
        to["TextControlBackgroundFocused"] = to["TextControlBackgroundPointerOver"] = Live["Well"];
        to["TextControlBorderBrushPointerOver"] = Live["Outline"];
    }

    private static void Set(string name, Color color)
    {
        if (!Live.TryGetValue(name, out var brush)) Application.Current!.Resources[name] = Live[name] = brush = new SolidColorBrush();
        brush.Color = color;
    }

    private static Color Mix(Color from, Color to, double part)
    {
        byte One(byte a, byte b) => (byte)(a + (b - a) * part);
        return Color.FromRgb(One(from.R, to.R), One(from.G, to.G), One(from.B, to.B));
    }

    private static Color Of(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    private static Color Fade(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
}
