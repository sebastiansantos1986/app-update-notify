using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace ForcepointNotify.Ui;

/// <summary>Starts WPF with the theme loaded (there is no App.xaml: Program.Main decides what to run).</summary>
public static class UiHost
{
    public static int Run(Action<Application> start)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/ForcepointNotify;component/Ui/Theme.xaml", UriKind.Absolute),
        });
        app.Startup += (_, _) => start(app);
        return app.Run();
    }

    /// <summary>The signed-in user's first name for "Hi Alex, ...", or null if Windows doesn't know it.</summary>
    public static string? FirstName()
    {
        try
        {
            var sb = new StringBuilder(256);
            uint size = (uint)sb.Capacity;
            if (!GetUserNameEx(3 /* NameDisplay */, sb, ref size)) return null;
            string display = sb.ToString().Trim();
            if (display.Length == 0) return null;
            // "Santos, Sebastian" or "Sebastian Santos"
            string first = display.Contains(',') ? display[(display.IndexOf(',') + 1)..].Trim().Split(' ')[0] : display.Split(' ')[0];
            return first.Length is > 0 and <= 30 && first.All(c => char.IsLetter(c) || c is '-' or '\'') ? first : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    [DllImport("secur32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetUserNameEx(int nameFormat, StringBuilder userName, ref uint size);
}
