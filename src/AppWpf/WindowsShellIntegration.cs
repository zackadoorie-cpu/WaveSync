using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace WaveSync.Wpf;

internal static class WindowsShellIntegration
{
    internal static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        "WaveSync Enhanced.lnk");

    internal static void Open(string target)
    {
        using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    // WScript.Shell uses the normal Windows .lnk format. No admin rights, installer,
    // registry modifications or Start/taskbar pinning. Only invoked on request.
    internal static void CreateShortcut(string shortcutPath, string executable)
    {
        if (!Path.IsPathFullyQualified(shortcutPath) || !Path.IsPathFullyQualified(executable) ||
            !File.Exists(executable) || !shortcutPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A valid shortcut location and executable are required.");
        var directory = Path.GetDirectoryName(shortcutPath)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, "WaveSync-" + Guid.NewGuid().ToString("N") + ".lnk");
        object? shell = null, shortcut = null, verification = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)
                ?? throw new InvalidOperationException("Windows shortcut service unavailable.");
            shortcut = ((dynamic)shell).CreateShortcut(temporary);
            dynamic link = shortcut;
            link.TargetPath = executable;
            link.WorkingDirectory = Path.GetDirectoryName(executable)!;
            link.Arguments = "";
            link.Description = "WaveSync Enhanced";
            link.IconLocation = executable + ",0";
            link.Save();
            verification = ((dynamic)shell).CreateShortcut(temporary);
            dynamic saved = verification;
            if (!string.Equals((string)saved.TargetPath, executable, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals((string)saved.WorkingDirectory, Path.GetDirectoryName(executable), StringComparison.OrdinalIgnoreCase) ||
                (string)saved.Arguments != "")
                throw new InvalidOperationException("Could not verify the Windows shortcut.");
            // Keep any existing shortcut intact until the new one is verified.
            File.Move(temporary, shortcutPath, overwrite: true);
        }
        finally
        {
            foreach (var value in new[] { verification, shortcut, shell })
                if (value != null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
