using ForcepointNotify.Core;

namespace ForcepointNotify.Core.Tests;

public class JobLoaderTests
{
    private const string Minimal = """
        id: demo-app-2.0
        app_name: Demo App
        target_version: 2.0.0.0
        detect:
          file: 'C:\Program Files\Demo\demo.exe'
        install:
          file: DemoSetup.exe
          sha256: 0000000000000000000000000000000000000000000000000000000000000000
        """;

    [Fact]
    public void ExampleForcepointJobIsValid()
    {
        var r = JobLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "forcepoint-vpn.job.yaml"));
        Assert.True(r.Ok, string.Join(Environment.NewLine, r.Errors));
        var job = r.Job!;
        Assert.Equal("forcepoint-vpn-6.12.1", job.Id);
        Assert.Equal("VPN", job.ShortName);
        Assert.Equal(new Version(6, 12, 1, 2012), job.Detect.MinVersion);
        Assert.Equal("{AB81D157-179E-4263-8983-946E14B34D76}", job.Detect.MsiProductCode);
        Assert.Equal(FallbackAction.RestartAndRetry, job.IfInstallFails.Action);
        Assert.Equal("Before-Restart.ps1", job.IfInstallFails.BeforeRestart);
        Assert.Equal(60, job.IfInstallFails.RestartInMinutes);
        Assert.Equal(15, job.IfInstallFails.CountdownMinutes);
        Assert.Equal(new[] { "msiexec.exe" }, job.Install.BlockedWhen!.StopProcesses);
        Assert.Contains("{logs}", job.Install.Args);
        Assert.Equal("#1D252C", job.Screens.Accent);
        Assert.True(job.Screens.StartAppAfterInstall);
        Assert.Equal("--logon", job.Screens.OpenAppArgs);
        Assert.Equal(3, job.Screens.PrepareMinutes);
        Assert.Contains("SG_GUI_START=0", job.Install.Args);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void MinimalJobUsesDefaults()
    {
        var r = JobLoader.Parse(Minimal);
        Assert.True(r.Ok, string.Join(Environment.NewLine, r.Errors));
        var job = r.Job!;
        Assert.Equal("Demo App", job.ShortName);
        Assert.Equal(new Version(2, 0, 0, 0), job.Detect.MinVersion);
        Assert.True(job.Install.TryFirst);
        Assert.Equal(new[] { 0, 3010, 1641 }, job.Install.SuccessCodes);
        Assert.Equal(FallbackAction.Fail, job.IfInstallFails.Action);
        Assert.Equal("IT Software Updates", job.Screens.AppTitle);
        Assert.Null(job.Screens.Logo);
        Assert.Single(r.Warnings); // if_install_fails not set
    }

    [Fact]
    public void TypoInSettingNameIsAnErrorWithLineNumber()
    {
        var r = JobLoader.Parse(Minimal + "\nscreens:\n  app_tittle: Oops\n");
        Assert.False(r.Ok);
        Assert.Contains(r.Errors, e => e.Contains("line 10") && e.Contains("screens.app_tittle"));
    }

    [Theory]
    [InlineData("DemoSetup.exe", "1234", "", "install.sha256")]
    [InlineData("..\\x.exe", Zero, "", "install.file")]
    [InlineData("setup.zip", Zero, "", "install.file")]
    [InlineData("DemoSetup.exe", Zero, "  timeout_minutes: 0", "install.timeout_minutes")]
    public void BadInstallValuesAreRejected(string file, string sha, string extra, string expectedName)
    {
        string text = $"""
            id: demo
            app_name: Demo
            target_version: 2.0
            detect:
              file: 'C:\Demo\demo.exe'
            install:
              file: {file}
              sha256: {sha}
            {extra}
            """;
        var r = JobLoader.Parse(text);
        Assert.False(r.Ok);
        Assert.Contains(r.Errors, e => e.Contains(expectedName));
    }

    private const string Zero = "0000000000000000000000000000000000000000000000000000000000000000";

    [Fact]
    public void MissingRequiredSettingsAreListed()
    {
        var r = JobLoader.Parse("id: x\n");
        Assert.False(r.Ok);
        Assert.Contains(r.Errors, e => e.Contains("'app_name' is missing"));
        Assert.Contains(r.Errors, e => e.Contains("'detect' is missing"));
        Assert.Contains(r.Errors, e => e.Contains("'install' is missing"));
    }

    [Fact]
    public void CountdownLongerThanRestartIsAnError()
    {
        var r = JobLoader.Parse(Minimal + "\nif_install_fails:\n  action: restart_and_retry\n  restart_in_minutes: 10\n  countdown_minutes: 20\n");
        Assert.Contains(r.Errors, e => e.Contains("countdown_minutes"));
    }

    [Fact]
    public void NeverInstallingIsAnError()
    {
        var r = JobLoader.Parse(Minimal + "\n  try_first: false\n");
        Assert.Contains(r.Errors, e => e.Contains("would never install"));
    }

    [Fact]
    public void RestartPromptIsOnByDefault()
    {
        Assert.True(JobLoader.Parse(Minimal).Job!.PromptForRestart);
        Assert.False(JobLoader.Parse("if_restart_needed: ignore\n" + Minimal).Job!.PromptForRestart);
        Assert.Contains(JobLoader.Parse("if_restart_needed: later\n" + Minimal).Errors, e => e.Contains("if_restart_needed"));
    }

    [Fact]
    public void StartingTheAppNeedsOpenApp()
    {
        var r = JobLoader.Parse(Minimal + "\nscreens:\n  start_app_after_install: true\n");
        Assert.Contains(r.Errors, e => e.Contains("start_app_after_install"));
    }

    [Fact]
    public void UnknownActionIsAnError()
    {
        var r = JobLoader.Parse(Minimal + "\nif_install_fails:\n  action: postpone\n");
        Assert.Contains(r.Errors, e => e.Contains("if_install_fails.action"));
    }

    [Fact]
    public void BadYamlGivesALine()
    {
        var r = JobLoader.Parse("id: a\n\tapp_name: b\n");
        Assert.False(r.Ok);
        Assert.Single(r.Errors);
    }
}
