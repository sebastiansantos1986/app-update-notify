using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UpdateNotify.Core;
using UpdateNotify.Engine;

namespace UpdateNotify.Ui;

/// <summary>Logo, title, help line and accent colour for all screens (from job.yaml "screens"; Forcepoint by default).</summary>
public static class Branding
{
    public static string AppTitle { get; private set; } = "IT Software Updates";
    public static string HelpText { get; private set; } = "Questions? Contact the IT Service Desk.";
    public static ImageSource Logo { get; private set; } = null!;

    public static void Apply(JobSpec job, string packageDir)
    {
        AppTitle = job.Screens.AppTitle;
        HelpText = job.Screens.HelpText;
        Logo = (ImageSource)Application.Current.FindResource("Logo.Default");

        if (ColorConverter.ConvertFromString(job.Screens.Accent) is Color accent)
        {
            var brush = new SolidColorBrush(accent);
            brush.Freeze();
            Application.Current.Resources["Brush.Accent"] = brush;
        }

        if (job.Screens.Logo is { } logoFile)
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
