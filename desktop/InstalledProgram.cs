using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Razvilka;

internal sealed record InstalledProgram(string Name, string Path)
{
    /// <summary>Программы из меню приложений и уже выбранные вручную.</summary>
    public static List<InstalledProgram> All(IEnumerable<string> chosen)
    {
        var found = new Dictionary<string, InstalledProgram>();
        foreach (var program in OperatingSystem.IsMacOS() ? Mac() : Linux()) found.TryAdd(program.Path, program);
        foreach (var path in chosen) found.TryAdd(path, new InstalledProgram(System.IO.Path.GetFileNameWithoutExtension(path), path));
        return [.. found.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static IEnumerable<InstalledProgram> Mac()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var root in new[] { "/Applications", "/Applications/Utilities", "/System/Applications", home + "/Applications" })
        foreach (var app in Entries(root, "*.app"))
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(app);
            var binary = Entries(app + "/Contents/MacOS", "*").OrderBy(f => System.IO.Path.GetFileName(f) != name).FirstOrDefault();
            if (binary != null && name != "Razvilka") yield return new InstalledProgram(name, binary);
        }
    }

    private static IEnumerable<InstalledProgram> Linux()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var root in new[] { "/usr/share/applications", "/usr/local/share/applications", home + "/.local/share/applications", "/var/lib/snapd/desktop/applications" })
        foreach (var file in Entries(root, "*.desktop"))
            if (Read(file) is { } program) yield return program;
    }

    private static InstalledProgram? Read(string file)
    {
        string? name = null, russian = null, exec = null;
        try
        {
            foreach (var line in File.ReadLines(file).SkipWhile(l => l != "[Desktop Entry]").Skip(1).TakeWhile(l => !l.StartsWith('[')))
            {
                if (line.StartsWith("Name=")) name = line[5..];
                else if (line.StartsWith("Name[ru]=")) russian = line[9..];
                else if (line.StartsWith("Exec=")) exec = line[5..];
                else if (line is "NoDisplay=true" or "Hidden=true" or "Terminal=true") return null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return name != null && exec != null && Binary(exec) is { } path && !path.StartsWith("/opt/razvilka/") ? new InstalledProgram(russian ?? name, path) : null;
    }

    /// <summary>Настоящий файл программы. Мимо VPN её узнают по нему, поэтому общие запускалки вроде python не подходят.</summary>
    private static string? Binary(string exec)
    {
        // env VAR=… программа %u
        var command = exec.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim('"')).FirstOrDefault(p => p != "env" && !p.Contains('='));
        if (command == null) return null;
        var path = command.StartsWith('/') ? command
            : new[] { "/usr/local/bin/", "/usr/bin/", "/bin/", "/usr/games/", "/snap/bin/" }.Select(folder => folder + command).FirstOrDefault(File.Exists);
        // Все программы snap запускает один файл, а сами они лежат в папке со своим именем
        if (path?.StartsWith("/snap/bin/") == true) return $"/snap/{command.Split('/')[^1].Split('.')[0]}/app";
        if (path == null || !File.Exists(path)) return null;
        try
        {
            path = File.ResolveLinkTarget(path, true)?.FullName ?? path;
            if (path.EndsWith("/flatpak")) return null;
            using var file = File.OpenRead(path);
            var script = file.ReadByte() == '#' && file.ReadByte() == '!';
            var folder = System.IO.Path.GetDirectoryName(path)!;
            // Скрипт в собственной папке программы годится: мимо VPN идёт вся папка
            return script && System.IO.Path.GetFileName(folder) is "bin" or "games" ? null : path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string[] Entries(string folder, string pattern)
    {
        try { return Directory.GetFileSystemEntries(folder, pattern); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
