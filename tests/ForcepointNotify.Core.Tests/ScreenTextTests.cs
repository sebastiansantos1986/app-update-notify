using ForcepointNotify.Core;

namespace ForcepointNotify.Core.Tests;

public class ScreenTextTests
{
    private static JobSpec Vpn() => JobLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "forcepoint-vpn.job.yaml")).Job!;

    [Fact]
    public void TitlesUseTheShortName()
    {
        var job = Vpn();
        Assert.Equal("Hi Alex, your VPN needs an update", ScreenText.NoticeTitle(job, "Alex"));
        Assert.Equal("Your VPN needs an update", ScreenText.NoticeTitle(job, null));
        Assert.Equal("Your VPN needs a security update", ScreenText.ToastTitle(job));
        Assert.Equal("Your PC will restart to finish the VPN update", ScreenText.CountdownTitle(job));
        Assert.Equal("Your VPN is up to date", ScreenText.DoneTitle(job));
    }

    [Fact]
    public void WarningSaysWhenAndHowLong()
    {
        var job = Vpn();
        var now = new DateTimeOffset(2026, 12, 18, 14, 0, 0, TimeSpan.Zero);
        string text = ScreenText.NoticeWarning(job, now, now.AddHours(1));
        Assert.StartsWith("Your PC restarts automatically at 3:00 PM (in 1 hour).", text);
        Assert.Contains("Your VPN is off for a few minutes", text);
    }

    [Theory]
    [InlineData(61, " (in 1 hour)")]
    [InlineData(170, " (in 3 hours)")]
    [InlineData(25, " (in 25 minutes)")]
    [InlineData(1, " (in 1 minute)")]
    [InlineData(0, "")]
    public void InHowLong(int minutes, string expected)
    {
        var now = DateTimeOffset.UnixEpoch;
        Assert.Equal(expected, ScreenText.InHowLong(now, now.AddMinutes(minutes)));
    }

    [Theory]
    [InlineData(872, "14:32")]
    [InlineData(59.2, "1:00")]
    [InlineData(0, "0:00")]
    [InlineData(-5, "0:00")]
    public void Countdown(double seconds, string expected) =>
        Assert.Equal(expected, ScreenText.Countdown(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void CustomTextOverridesWithPlaceholders()
    {
        var job = Vpn() with { Screens = Vpn().Screens with { DoneText = "{app} {version} is ready." } };
        Assert.Equal("Forcepoint VPN Client 6.12.1.2012 is ready.", ScreenText.DoneText(job));
    }

    [Fact]
    public void DetectScriptChecksBothRules()
    {
        string ps = DetectScript.Build(Vpn());
        Assert.Contains("{AB81D157-179E-4263-8983-946E14B34D76}", ps);
        Assert.Contains(@"C:\Program Files (x86)\Forcepoint\VPN Client\sgvpn.exe", ps);
        Assert.Contains("[version]'6.12.1.2012'", ps);
        Assert.Contains("Write-Output 'Installed'; exit 0", ps);
    }

    [Fact]
    public void StateRoundTrips()
    {
        var s = new JobState { JobId = "x", Phase = JobPhase.WaitingForRestart, RestartAt = DateTimeOffset.UnixEpoch, Attempts = 1, RestartOnly = true };
        var back = JobState.FromJson(s.ToJson());
        Assert.Equal(s, back);
        Assert.Contains("\"WaitingForRestart\"", s.ToJson());
        Assert.Null(JobState.FromJson("{not json"));
    }
}
