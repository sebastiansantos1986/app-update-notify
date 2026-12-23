using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForcepointNotify.Core;
using ForcepointNotify.Engine;

namespace ForcepointNotify.Ui;

/// <summary>Logo, title, help line and accent colour for all screens (from job.yaml "screens"; Forcepoint by default).</summary>
public static class Branding
{
    public static string AppTitle { get; private set; } = "IT Software Updates";
    public static string HelpText { get; private set; } = "Questions? Contact the IT Service Desk.";
    public static ImageSource Logo { get; private set; } = null!;

    public static void Apply(JobSpec job, string packageDir) =>
        Apply(job.Screens.AppTitle, job.Screens.HelpText, job.Screens.Accent, job.Screens.Logo, packageDir);

    public static void Apply(ForcepointNotify.Core.Health.HealthScreensSpec s, string packageDir) =>
        Apply(s.AppTitle, s.HelpText, s.Accent, s.Logo, packageDir);

    /// <summary>A .png from the package folder, or null if it can't be read.</summary>
    public static ImageSource? LoadPng(string packageDir, string? file)
    {
        if (string.IsNullOrEmpty(file)) return null;
        string path = Path.Combine(packageDir, file);
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not load {path} ({e.Message}).");
            return null;
        }
    }

    private static void Apply(string title, string help, string accentText, string? logo, string packageDir)
    {
        AppTitle = title;
        HelpText = help;
        Logo = (ImageSource)Application.Current.FindResource("Logo.Default");

        if (ColorConverter.ConvertFromString(accentText) is Color accent)
        {
            var brush = new SolidColorBrush(accent);
            brush.Freeze();
            Application.Current.Resources["Brush.Accent"] = brush;
        }

        if (logo is { } logoFile)
        {
            string path = Path.Combine(packageDir, logoFile);
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(path);
                bmp.EndInit();
                bmp.Freeze();
                Logo = bmp;
            }
            catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException or UnauthorizedAccessException)
            {
                Log.Warn($"Could not load the logo {path} ({e.Message}); using the built-in one.");
            }
        }
    }
}
