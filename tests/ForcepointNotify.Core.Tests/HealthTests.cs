using ForcepointNotify.Core.Health;

namespace ForcepointNotify.Core.Tests;

public class HealthLoaderTests
{
    private const string Minimal = """
        blob:
          container_url: https://contosopackages.blob.core.windows.net/packages
          sas: '{secret:blob_sas}'
        apps:
          falcon:
            name: CrowdStrike Falcon
            detect_name: CrowdStrike Windows Sensor
            blob_folder: X64 Intel/FalconSensor_Windows
            main_file: FalconSensor_Windows.exe
            signer: CrowdStrike
        """;

    [Fact]
    public void ExampleIsValid()
    {
        var r = HealthLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "health-check.health.yaml"));
        Assert.True(r.Ok, string.Join(Environment.NewLine, r.Errors));
        var s = r.Spec!;
        Assert.Equal("health", s.Id);
        Assert.Equal(2, s.GraceDays);
        Assert.Equal(60, s.FinalWarningMinutes);
        Assert.True(s.CloseFinalToastRestarts);
        Assert.Equal("Logs", s.Blob.LogsFolder);
        Assert.Equal(new[] { "crowdstrike", "forcepoint-dse", "beyondtrust" }, s.Apps.Select(a => a.Key));
        var dse = s.Apps[1];
        Assert.Equal(new[] { "FPUAMDC", "WSDLP", "FPSERV", "WSTS", "WSPXY" }, dse.DetectServices);
        Assert.True(dse.VersionDiscovery);
        Assert.True(dse.Supports(arm64: false));
        Assert.False(dse.Supports(arm64: true));
        Assert.True(s.Apps[0].Supports(arm64: true));
        Assert.Contains("{cid_file}", s.Apps[0].Args);
        Assert.NotNull(s.WindowsUpdates);
        // Install.ps1 has no hash yet: a warning, not an error.
        Assert.Contains(r.Warnings, w => w.Contains("script_sha256", StringComparison.Ordinal));
    }

    [Fact]
    public void MinimalUsesDefaults()
    {
        var r = HealthLoader.Parse(Minimal);
        Assert.True(r.Ok, string.Join(Environment.NewLine, r.Errors));
        Assert.Equal(4, r.Spec!.CheckEveryHours);
        Assert.Equal(4, r.Spec.RemindEveryHours);
        Assert.Null(r.Spec.Blob.LogsFolder);
        Assert.Equal(new[] { 0, 3010, 1641 }, r.Spec.Apps[0].SuccessCodes);
        Assert.Equal("IT Device Health", r.Spec.Screens.AppTitle);
    }

    [Theory]
    [InlineData("sas: 'sv=2022-11-02&ss=b&sig=abcdef'")]
    [InlineData("sas: 'sp=r&sig=abcdef'")]
    public void KeyTypedIntoHealthYamlIsRefused(string line)
    {
        var r = HealthLoader.Parse(Minimal.Replace("sas: '{secret:blob_sas}'", line, StringComparison.Ordinal));
        Assert.False(r.Ok);
        Assert.Contains("secrets.yaml", r.Errors[0], StringComparison.Ordinal);
        Assert.DoesNotContain("abcdef", r.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public void TokenInArgsIsRefused()
    {
        var r = HealthLoader.Parse(Minimal + "\n    args: '/qn TOKENV4=\"eyJDdXN0b21lcklEIjogMTIxMTIzLCAiUHJv\"'\n");
        Assert.False(r.Ok);
        Assert.Contains("secrets.yaml", r.Errors[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("container_url: https://contosopackages.blob.core.windows.net/packages", "container_url: https://contosopackages.blob.core.windows.net/packages?sv=1", "container_url")]
    [InlineData("blob_folder: X64 Intel/FalconSensor_Windows", "blob_folder: ../other", "blob_folder")]
    [InlineData("main_file: FalconSensor_Windows.exe", "main_file: setup.bat", "main_file")]
    [InlineData("signer: CrowdStrike", "signer: CS", "signer")]
    [InlineData("signer: CrowdStrike", "signer: CrowdStrike\n    detect_nme: x", "unknown setting")]
    public void BadValuesAreErrors(string from, string to, string expected)
    {
        var r = HealthLoader.Parse(Minimal.Replace(from, to.Replace("\\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal));
        Assert.False(r.Ok);
        Assert.Contains(r.Errors, e => e.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void KeyCanBeTheFullSetupAssistantLink()
    {
        string sig = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ%3D";
        string token = $"sv=2024-11-04&ss=b&srt=sco&sp=rl&se=2099-01-01T00:00:00Z&spr=https&sig={sig}";
        Assert.Equal(token, HealthLoader.NormalizeSas($"https://acct.blob.core.windows.net/packages?{token}"));
        Assert.Equal(token, HealthLoader.NormalizeSas("?" + token));
        Assert.Equal(token, HealthLoader.NormalizeSas(token));
        Assert.Null(HealthLoader.SasProblem(token));
        Assert.Contains("cut off", HealthLoader.SasProblem(token.Replace(sig, "REDACTED", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("expired", HealthLoader.SasProblem(token.Replace("2099", "2001", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("sig=", HealthLoader.SasProblem("sv=2024-11-04&sp=r"), StringComparison.Ordinal);
    }

    [Fact]
    public void CidFileNeedsATxtCompanion()
    {
        var r = HealthLoader.Parse(Minimal + "\n    args: '/install CID={cid_file}'\n");
        Assert.False(r.Ok);
        Assert.Contains(r.Errors, e => e.Contains("{cid_file}", StringComparison.Ordinal));
    }

    [Fact]
    public void SecretsAreExpandedAndMissingOnesNamed()
    {
        var secrets = HealthLoader.ParseSecrets("blob_sas: 'sv=1&sig=x'\ndruva_token: abc\n");
        Assert.Equal("a sv=1&sig=x b", HealthLoader.ExpandSecrets("a {secret:blob_sas} b", secrets));
        var e = Assert.Throws<KeyNotFoundException>(() => HealthLoader.ExpandSecrets("{secret:nope}", secrets));
        Assert.Contains("nope", e.Message, StringComparison.Ordinal);
        Assert.Equal(new[] { "blob_sas", "x" }, HealthLoader.SecretNames("{secret:blob_sas} and {secret:x}"));
    }
}

public class BlobPickerTests
{
    private static AppCheck App(bool discovery = true) => new()
    {
        Key = "dse",
        Name = "Forcepoint DSE",
        DetectName = "Forcepoint Agent",
        BlobFolder = "X64 Intel/Forcepoint_Agent_Windows_30.8.625",
        MainFile = "Installer.exe",
        CompanionPatterns = ["*.cer", "*.xml", "*.json"],
        Signer = "Forcepoint",
        VersionDiscovery = discovery,
    };

    // The real layout: flat 30.8.625 files in the root, and three version folders; 30.9.760 is the newest ready one.
    private static readonly string[] Dse =
    [
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/Installer.exe",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/Manifest.json",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/ca.cer",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/localConfig.xml",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.8.639/Installer.exe",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.8.639/release-ready",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.9.737/Installer.exe",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.9.760/Installer.exe",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.9.760/Manifest.json",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.9.760/_oobe-release.json",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.9.760/ca.cer",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.9.760/localConfig.xml",
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.9.760/release-ready",
        // not ready: uploaded, but no marker yet
        "X64 Intel/Forcepoint_Agent_Windows_30.8.625/31.0.1/Installer.exe",
    ];

    [Fact]
    public void PicksTheNewestReadyVersionFolder()
    {
        var p = BlobPicker.Pick(App(), arm64: false, Dse, out var why);
        Assert.NotNull(p);
        Assert.Null(why);
        Assert.Equal(new Version(30, 9, 760), p!.Version);
        Assert.Equal("X64 Intel/Forcepoint_Agent_Windows_30.8.625/30.9.760/Installer.exe", p.MainBlob);
        Assert.Equal("Installer.exe", p.MainFileName);
        Assert.Equal(4, p.Companions.Count); // Manifest.json, _oobe-release.json, ca.cer, localConfig.xml; not release-ready
        Assert.DoesNotContain(p.Companions, c => c.EndsWith("release-ready", StringComparison.Ordinal));
    }

    [Fact]
    public void FallsBackToTheFlatFilesWithoutAReadyFolder()
    {
        var p = BlobPicker.Pick(App(), false, Dse.Where(n => !n.EndsWith("release-ready", StringComparison.Ordinal)), out _);
        Assert.Null(p!.Version);
        Assert.Equal("X64 Intel/Forcepoint_Agent_Windows_30.8.625/Installer.exe", p.MainBlob);
        Assert.Equal(3, p.Companions.Count);
    }

    [Fact]
    public void DotReleaseReadyCountsToo()
    {
        string[] bt =
        [
            "X64 Intel/BeyondTrustPMC/25.8.840/Install.ps1",
            "X64 Intel/BeyondTrustPMC/25.8.840/PrivilegeManagementConsolePackageManagerForWindows_x64.msi",
            "X64 Intel/BeyondTrustPMC/25.8.840/.release-ready",
        ];
        var app = App() with { BlobFolder = "X64 Intel/BeyondTrustPMC", MainFile = "Install.ps1", CompanionPatterns = ["*.msi"] };
        var p = BlobPicker.Pick(app, false, bt, out _);
        Assert.Equal("X64 Intel/BeyondTrustPMC/25.8.840/Install.ps1", p!.MainBlob);
        Assert.Single(p.Companions);
    }

    [Fact]
    public void MissingInstallerIsReported()
    {
        var p = BlobPicker.Pick(App() with { MainFile = "Setup.exe" }, false, Dse, out var why);
        Assert.Null(p);
        Assert.Contains("Setup.exe", why, StringComparison.Ordinal);
    }

    [Fact]
    public void Arm64UsesItsOwnFolder()
    {
        var app = App() with { BlobFolderArm64 = "ARM64/Falcon", MainFile = "FalconSensor_Windows.exe", MainPattern = "*.exe" };
        var p = BlobPicker.Pick(app, true, ["ARM64/Falcon/FalconSensor_Windows_arm.exe", "X64 Intel/Forcepoint_Agent_Windows_30.8.625/Installer.exe"], out _);
        Assert.Equal("ARM64/Falcon/FalconSensor_Windows_arm.exe", p!.MainBlob);
    }

    [Fact]
    public void SimilarFolderNamesDontMix()
    {
        var p = BlobPicker.Pick(App(false) with { BlobFolder = "X64 Intel/Druva" }, false,
            ["X64 Intel/Druva2/inSync.msi", "X64 Intel/Druva/inSync.msi"], out _);
        Assert.Null(p);
    }
}

public class HealthPolicyTests
{
    private static readonly HealthSpec Spec = new() { GraceDays = 2, FinalWarningMinutes = 60 };
    private static readonly DateTimeOffset Boot = new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Boot.AddHours(2);

    private static HealthItem I(string key, ItemStatus s) => new() { Key = key, Name = key, Status = s };

    [Fact]
    public void AllOkIsCompliant()
    {
        var st = HealthPolicy.Next(null, [I("a", ItemStatus.Ok), I("b", ItemStatus.Fixed)], Now, Boot, Spec);
        Assert.Equal(HealthPhase.Compliant, st.Phase);
        Assert.Null(st.Deadline);
        Assert.Null(st.CompliantNoticeId);
    }

    [Fact]
    public void FailureWithoutRestartIsIssuesNotARestart()
    {
        var st = HealthPolicy.Next(null, [I("a", ItemStatus.Failed)], Now, Boot, Spec);
        Assert.Equal(HealthPhase.Issues, st.Phase);
        Assert.Null(st.Deadline);
    }

    [Fact]
    public void RestartNeededStartsTheGracePeriod()
    {
        var st = HealthPolicy.Next(null, [I("a", ItemStatus.FixedNeedsRestart)], Now, Boot, Spec);
        Assert.Equal(HealthPhase.RestartPending, st.Phase);
        Assert.Equal(Now.AddDays(2), st.Deadline);
        Assert.Equal(Now, st.RestartNeededSince);
    }

    [Fact]
    public void LaterChecksKeepTheDeadlineAndTheRestartNeed()
    {
        var first = HealthPolicy.Next(null, [I("a", ItemStatus.FixedNeedsRestart), I("b", ItemStatus.Ok)], Now, Boot, Spec);
        // 4 hours later the agent looks installed (Ok), but it still needs the restart.
        var second = HealthPolicy.Next(first, [I("a", ItemStatus.Ok), I("b", ItemStatus.Ok)], Now.AddHours(4), Boot, Spec);
        Assert.Equal(first.Deadline, second.Deadline);
        Assert.Equal(ItemStatus.FixedNeedsRestart, second.Items[0].Status);
        Assert.Equal(HealthPhase.RestartPending, second.Phase);
    }

    [Fact]
    public void InstalledItemsWaitForTheRestartInsteadOfReinstalling()
    {
        var first = HealthPolicy.Next(null, [I("a", ItemStatus.FixedNeedsRestart), I("b", ItemStatus.Ok)], Now, Boot, Spec);
        var waiting = HealthPolicy.WaitingForRestart(first, Boot);
        Assert.Equal(new[] { "a" }, waiting.Keys);
        // After a restart nothing waits any more.
        Assert.Empty(HealthPolicy.WaitingForRestart(first, Now.AddHours(1)));
        Assert.Empty(HealthPolicy.WaitingForRestart(null, Boot));
    }

    [Fact]
    public void FinalWarningInTheLastHour()
    {
        var first = HealthPolicy.Next(null, [I("a", ItemStatus.NeedsRestart)], Now, Boot, Spec);
        var d = first.Deadline!.Value;
        Assert.Equal(HealthPhase.RestartPending, HealthPolicy.PhaseAt(first, d.AddMinutes(-61), Spec));
        Assert.Equal(HealthPhase.FinalWarning, HealthPolicy.PhaseAt(first, d.AddMinutes(-60), Spec));
        Assert.Equal(HealthPhase.Restarting, HealthPolicy.PhaseAt(first, d, Spec));
    }

    [Fact]
    public void ARestartEndsTheCycleAndShowsCompliantOnce()
    {
        var first = HealthPolicy.Next(null, [I("a", ItemStatus.FixedNeedsRestart)], Now, Boot, Spec);
        var newBoot = Now.AddHours(5);
        var after = HealthPolicy.Next(first, [I("a", ItemStatus.Ok)], newBoot.AddMinutes(2), newBoot, Spec);
        Assert.Equal(HealthPhase.Compliant, after.Phase);
        Assert.Null(after.Deadline);
        Assert.NotNull(after.CompliantNoticeId);
        // The next check keeps the same notice id, so the user sees it only once.
        var later = HealthPolicy.Next(after, [I("a", ItemStatus.Ok)], newBoot.AddHours(4), newBoot, Spec);
        Assert.Equal(after.CompliantNoticeId, later.CompliantNoticeId);
    }

    [Fact]
    public void StillNeededAfterARestartStartsANewGracePeriod()
    {
        var first = HealthPolicy.Next(null, [I("wu", ItemStatus.NeedsRestart)], Now, Boot, Spec);
        var newBoot = Now.AddHours(5);
        var after = HealthPolicy.Next(first, [I("wu", ItemStatus.NeedsRestart)], newBoot.AddMinutes(2), newBoot, Spec);
        Assert.Equal(newBoot.AddMinutes(2).AddDays(2), after.Deadline);
    }

    [Fact]
    public void ZeroGraceStillGivesTheFinalWarning()
    {
        var spec = Spec with { GraceDays = 0 };
        var st = HealthPolicy.Next(null, [I("a", ItemStatus.NeedsRestart)], Now, Boot, spec);
        Assert.Equal(Now.AddMinutes(60), st.Deadline);
        Assert.Equal(HealthPhase.FinalWarning, st.Phase);
    }

    [Fact]
    public void StateRoundTrips()
    {
        var st = HealthPolicy.Next(null, [I("a", ItemStatus.FixedNeedsRestart) with { Reason = FixReason.Missing, FixedAt = Now }], Now, Boot, Spec);
        var back = HealthState.FromJson(st.ToJson())!;
        Assert.Equal(st.Deadline, back.Deadline);
        Assert.Equal(FixReason.Missing, back.Items[0].Reason);
        Assert.Null(HealthState.FromJson("{ not json"));
    }
}

public class HealthTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 45, 0, TimeSpan.FromHours(-6));

    [Fact]
    public void DeadlineMatchesTheMockup()
    {
        var deadline = new DateTimeOffset(2026, 12, 24, 10, 45, 0, TimeSpan.FromHours(-6));
        Assert.Equal("Restart by Thursday, Dec 24 at 10:45 AM (2 days left)", HealthText.DeadlineTitle(deadline, Now));
        Assert.Equal("Restart by Thursday, Dec 24 at 10:45 AM (1 day 23 hours left)", HealthText.DeadlineTitle(deadline, Now.AddHours(1)));
        Assert.Equal("tomorrow at 9:00 AM", HealthText.When(Now.AddHours(22).AddMinutes(15), Now));
    }

    [Theory]
    [InlineData(59 * 60 + 12, "59:12")]
    [InlineData(3600, "1:00:00")]
    [InlineData(0, "00:00")]
    [InlineData(-5, "00:00")]
    public void Clock(int seconds, string expected) => Assert.Equal(expected, HealthText.Clock(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void ItemLines()
    {
        var fixedAt = Now.AddMinutes(-3).ToUniversalTime();
        var item = new HealthItem { Key = "cs", Name = "CrowdStrike Falcon", Status = ItemStatus.FixedNeedsRestart, Reason = FixReason.Missing, FixedAt = fixedAt };
        Assert.StartsWith("Was missing. Installed today at", HealthText.ItemLine(item, Now.ToLocalTime()), StringComparison.Ordinal);
        Assert.Equal("Installed and reporting.", HealthText.ItemLine(item with { Status = ItemStatus.Ok }, Now));
        Assert.Equal("Up to date.", HealthText.ItemLine(item with { Key = HealthText.WindowsUpdateKey, Status = ItemStatus.Ok }, Now));
        Assert.Contains("(30.8.639). Updated to 30.9.760", HealthText.ItemLine(item with { Status = ItemStatus.Fixed, Reason = FixReason.Outdated, FromVersion = "30.8.639", ToVersion = "30.9.760" }, Now), StringComparison.Ordinal);
    }

    [Fact]
    public void ToastNamesWhatWasInstalled()
    {
        var items = new List<HealthItem>
        {
            new() { Key = "cs", Name = "CrowdStrike Falcon", Status = ItemStatus.FixedNeedsRestart },
            new() { Key = "bt", Name = "BeyondTrust EPM", Status = ItemStatus.Ok },
            new() { Key = HealthText.WindowsUpdateKey, Name = "Windows updates", Status = ItemStatus.NeedsRestart },
        };
        Assert.Equal("We installed CrowdStrike Falcon and Windows updates. Restart within 2 days to finish.",
            HealthText.ToastBody(items, Now.AddDays(2), Now));
    }

    [Fact]
    public void FinalWarningWords()
    {
        Assert.Equal("Your PC restarts in 1 hour", HealthText.FinalTitle(TimeSpan.FromMinutes(60)));
        Assert.Equal("Your PC restarts in 12 minutes", HealthText.FinalTitle(TimeSpan.FromMinutes(12)));
        Assert.StartsWith("The 2-day grace period", HealthText.FinalText(2), StringComparison.Ordinal);
        Assert.Equal("1-hour", HealthText.Duration(60));
    }

    [Fact]
    public void DetectScriptChecksExeYamlAndTask()
    {
        string s = HealthDetectScript.Build("health", "1.0.50.0", new string('a', 64));
        Assert.Contains("'1.0.50.0'", s, StringComparison.Ordinal);
        Assert.Contains(new string('A', 64), s, StringComparison.Ordinal);
        Assert.Contains(@"\ForcepointNotify\health agent", s, StringComparison.Ordinal);
        Assert.Contains("\r\n", s, StringComparison.Ordinal);
    }
}

public class HealthProgressTests
{
    private static HealthProgress Sample()
    {
        var p = new HealthProgress { ShowToUser = true };
        foreach (var k in new[] { "cs", "dse", "bt", "windows-updates" }) p.Items.Add(new ProgressItem { Key = k, Name = k });
        return p;
    }

    [Fact]
    public void StepsAndFraction()
    {
        var p = Sample();
        Assert.Equal("Step 1 of 4", HealthText.ProgressStepText(p));
        p.Items[0].Step = ProgressStep.Done; p.Items[0].Result = new HealthItem { Key = "cs", Name = "cs", Status = ItemStatus.Ok };
        p.Items[1].Step = ProgressStep.Done; p.Items[1].Result = new HealthItem { Key = "dse", Name = "dse", Status = ItemStatus.Ok };
        p.Items[2].Step = ProgressStep.Installing;
        Assert.Equal("Step 3 of 4", HealthText.ProgressStepText(p));
        Assert.Equal(2.5 / 4, p.Fraction, 3);
        var back = HealthProgress.FromJson(p.ToJson())!;
        Assert.Equal(ProgressStep.Installing, back.Items[2].Step);
        Assert.Equal(p.RunId, back.RunId);
    }

    [Fact]
    public void DoneWords()
    {
        var p = Sample();
        foreach (var i in p.Items) { i.Step = ProgressStep.Done; i.Result = new HealthItem { Key = i.Key, Name = i.Name, Status = ItemStatus.Ok }; }
        p.Finished = true;
        Assert.Equal("All done. Your PC is compliant", HealthText.DoneTitle(p));
        Assert.Equal("Everything was already in place. No restart is needed.", HealthText.DoneText(p));
        p.Items[2].Result = p.Items[2].Result! with { Status = ItemStatus.Fixed, Reason = FixReason.Missing };
        Assert.Equal("We checked everything and fixed 1 item. No restart is needed.", HealthText.DoneText(p));
        Assert.Equal("Fixed", HealthText.ResultChip(p.Items[2].Result!));
        Assert.Equal("Was missing. Installed just now.", HealthText.ResultLine(p.Items[2].Result!, DateTimeOffset.Now));
        p.Items[3].Result = p.Items[3].Result! with { Status = ItemStatus.Failed };
        Assert.Equal("Check finished", HealthText.DoneTitle(p));
        Assert.Equal("Was missing. Installing version 25.8.840…", HealthText.LineInstalling(FixReason.Missing, "25.8.840"));
    }
}

public class ProgressPacerTests
{
    private static HealthProgress Real(params ProgressStep[] steps)
    {
        var p = new HealthProgress { ShowToUser = true };
        int n = 0;
        foreach (var s in steps)
        {
            n++;
            p.Items.Add(new ProgressItem
            {
                Key = $"a{n}", Name = $"App {n}", Step = s,
                Result = s == ProgressStep.Done ? new HealthItem { Key = $"a{n}", Name = $"App {n}", Status = ItemStatus.Ok } : null,
            });
        }
        p.Finished = steps.All(s => s == ProgressStep.Done);
        return p;
    }

    [Fact]
    public void Reveals_finished_rows_one_at_a_time()
    {
        var real = Real(ProgressStep.Done, ProgressStep.Done, ProgressStep.Done, ProgressStep.Done);
        var v0 = ProgressPacer.View(real, 0);
        Assert.False(v0.Finished);
        Assert.Equal(new[] { ProgressStep.Checking, ProgressStep.Pending, ProgressStep.Pending, ProgressStep.Pending }, v0.Items.Select(i => i.Step));
        Assert.Null(v0.Items[0].Result);

        var v2 = ProgressPacer.View(real, 2);
        Assert.Equal(new[] { ProgressStep.Done, ProgressStep.Done, ProgressStep.Checking, ProgressStep.Pending }, v2.Items.Select(i => i.Step));
        Assert.Equal(3, v2.StepNumber);

        var v4 = ProgressPacer.View(real, 4);
        Assert.True(v4.Finished);
        Assert.All(v4.Items, i => Assert.NotNull(i.Result));
    }

    [Fact]
    public void Shows_one_spinner_while_the_real_check_is_still_running()
    {
        var real = Real(ProgressStep.Done, ProgressStep.Done, ProgressStep.Installing, ProgressStep.Pending);
        var v1 = ProgressPacer.View(real, 1);
        Assert.Equal(new[] { ProgressStep.Done, ProgressStep.Checking, ProgressStep.Pending, ProgressStep.Pending }, v1.Items.Select(i => i.Step));

        var v2 = ProgressPacer.View(real, 2);
        Assert.Equal(new[] { ProgressStep.Done, ProgressStep.Done, ProgressStep.Installing, ProgressStep.Pending }, v2.Items.Select(i => i.Step));
        Assert.False(v2.Finished);
    }

    [Fact]
    public void Does_not_change_the_real_progress()
    {
        var real = Real(ProgressStep.Done, ProgressStep.Done);
        ProgressPacer.View(real, 0);
        Assert.All(real.Items, i => Assert.Equal(ProgressStep.Done, i.Step));
        Assert.Equal(2, ProgressPacer.DoneCount(real));
    }
}
