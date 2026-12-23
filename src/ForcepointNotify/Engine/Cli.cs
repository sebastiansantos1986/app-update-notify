using System.Runtime.InteropServices;

namespace ForcepointNotify.Engine;

/// <summary>
/// ForcepointNotify.exe is a Windows (GUI) app so the screens never flash a console window. For the admin
/// commands (validate, detect-script, status, ...) output goes to the console it was started from:
/// redirected output if any (PowerShell: <c>.\ForcepointNotify.exe validate | Out-Host</c> waits for it),
/// else the parent console (cmd.exe).
/// </summary>
public static partial class Cli
{
    private static bool _enabled;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);

    private const int AttachParentProcess = -1;

    /// <summary>Call once, before anything touches <see cref="Console"/>.</summary>
    public static void Enable()
    {
        if (_enabled) return;
        _enabled = Console.IsOutputRedirected || AttachConsole(AttachParentProcess);
        if (_enabled && !Console.IsOutputRedirected) Console.WriteLine();
    }

    public static void Line(string text = "")
    {
        if (!_enabled) return;
        try { Console.WriteLine(text); }
        catch (IOException) { }
    }
}
