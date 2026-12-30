using System;
using System.Runtime.InteropServices;

namespace Razvilka;

internal static class Native
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void DarkTitle(IntPtr window)
    {
        var on = 1;
        DwmSetWindowAttribute(window, 20, ref on, 4); // тёмная рамка
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    /// <summary>Толщина рамки, которая у развёрнутого окна уходит за край экрана.</summary>
    public static double Frame(System.Windows.DpiScale dpi) =>
        (GetSystemMetricsForDpi(32, (uint)dpi.PixelsPerInchX) + GetSystemMetricsForDpi(92, (uint)dpi.PixelsPerInchX)) / dpi.DpiScaleX;

    [StructLayout(LayoutKind.Sequential)]
    private struct Track { public int Size, Flags; public IntPtr Window; public int Hover; }

    [DllImport("user32.dll")]
    private static extern bool TrackMouseEvent(ref Track track);

    /// <summary>Просит Windows сказать, когда мышь уйдёт с кнопок окна.</summary>
    public static void WatchLeave(IntPtr window)
    {
        var track = new Track { Size = Marshal.SizeOf(typeof(Track)), Flags = 0x12, Window = window };
        TrackMouseEvent(ref track);
    }
}
