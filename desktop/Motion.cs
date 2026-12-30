using System;
using System.ComponentModel;
using System.Diagnostics;

namespace Razvilka;

/// <summary>Просил ли пользователь систему убрать анимацию.</summary>
internal static class Motion
{
    public static readonly bool On = !(OperatingSystem.IsMacOS()
        ? Ask("defaults", "read", "com.apple.universalaccess", "reduceMotion") == "1"
        : Ask("gsettings", "get", "org.gnome.desktop.interface", "enable-animations") == "false");

    private static string Ask(string program, params string[] args)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, args) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            return process.WaitForExit(1000) ? process.StandardOutput.ReadToEnd().Trim() : "";
        }
        catch (Win32Exception) { return ""; }
    }
}
