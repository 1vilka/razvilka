using System;
using System.ComponentModel;
using System.Diagnostics;

namespace Razvilka;

/// <summary>Уведомление системы. В Avalonia их нет, поэтому просим готовые программы.</summary>
internal static class Notification
{
    public static bool Show(string title, string text)
    {
        try
        {
            using var process = OperatingSystem.IsMacOS()
                ? Process.Start("/usr/bin/osascript", ["-e", "on run a", "-e", "display notification (item 2 of a) with title (item 1 of a)", "-e", "end run", title, text])
                : Process.Start("notify-send", ["--app-name=Razvilka", "--icon=razvilka", "--", title, text]);
            return true;
        }
        catch (Win32Exception)
        {
            return false; // программы нет: о сроке скажет карточка в окне
        }
    }
}
