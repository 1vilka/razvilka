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
        DwmSetWindowAttribute(window, 20, ref on, 4); // тёмный заголовок
        var back = 0x0B0909; // цвет фона окна, BGR; понимает только Windows 11
        DwmSetWindowAttribute(window, 35, ref back, 4);
    }
}
