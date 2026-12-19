using System.Diagnostics;
using System.Security;
using System.Text;

namespace UpdateNotify.Engine;

/// <summary>
/// The two scheduled tasks a waiting job uses (Task Scheduler, folder \UpdateNotify):
/// <list type="bullet">
/// <item>"&lt;id&gt; agent": runs as SYSTEM, now and at every startup. Restarts the PC on time and installs after the restart.</item>
/// <item>"&lt;id&gt; screens": runs as whoever signs in (Users group), now and at every sign-in. Shows the screens.</item>
/// </list>
/// Both run UpdateNotify.exe from the job's package folder, which only SYSTEM and Administrators can change.
/// </summary>
public static class Tasks
{
    public static void Register(JobPaths paths)
    {
        string exe = paths.StagedExe;
        Create(paths.AgentTaskName, AgentXml(exe, paths.JobId));
        Create(paths.NotifyTaskName, ScreensXml(exe, paths.JobId));
        Log.Info($"Registered scheduled tasks '{paths.AgentTaskName}' and '{paths.NotifyTaskName}'");
    }

    public static void Start(string taskName)
    {
        int code = SchTasks($"/Run /TN \"{taskName}\"", out string output);
        if (code != 0) Log.Warn($"Could not start task '{taskName}' (schtasks exit {code}): {output.Trim()}");
    }

    public static void Remove(JobPaths paths)
    {
        foreach (var name in new[] { paths.NotifyTaskName, paths.AgentTaskName })
            SchTasks($"/Delete /TN \"{name}\" /F", out _);
        Log.Info("Removed the scheduled tasks");
    }

    public static bool Exists(string taskName) => SchTasks($"/Query /TN \"{taskName}\"", out _) == 0;

    private static void Create(string name, string xml)
    {
        string file = Path.Combine(Path.GetTempPath(), $"updatenotify-{Guid.NewGuid():N}.xml");
        File.WriteAllText(file, xml, Encoding.Unicode);
        try
        {
            int code = SchTasks($"/Create /TN \"{name}\" /XML \"{file}\" /F", out string output);
            if (code != 0) throw new InvalidOperationException($"schtasks /Create '{name}' failed ({code}): {output.Trim()}");
        }
        finally { Runner.TryDelete(file); }
    }

    private static int SchTasks(string args, out string output)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        string stdout = p.StandardOutput.ReadToEnd();
        string stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        output = stdout + stderr;
        return p.ExitCode;
    }

    private static string Esc(string s) => SecurityElement.Escape(s);

    private static string AgentXml(string exe, string id) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>UpdateNotify: restarts the PC on time and finishes the '{Esc(id)}' update after the restart.</Description></RegistrationInfo>
          <Triggers><BootTrigger><Enabled>true</Enabled></BootTrigger></Triggers>
          <Principals><Principal id="System"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <AllowHardTerminate>true</AllowHardTerminate>
            <StartWhenAvailable>true</StartWhenAvailable>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <Enabled>true</Enabled>
            <Hidden>false</Hidden>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>5</Priority>
          </Settings>
          <Actions Context="System"><Exec><Command>{Esc(exe)}</Command><Arguments>agent --id {Esc(id)}</Arguments></Exec></Actions>
        </Task>
        """;

    private static string ScreensXml(string exe, string id) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>UpdateNotify: shows the '{Esc(id)}' update screens to the signed-in user.</Description></RegistrationInfo>
          <Triggers><LogonTrigger><Enabled>true</Enabled></LogonTrigger></Triggers>
          <Principals><Principal id="Users"><GroupId>S-1-5-32-545</GroupId><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <AllowHardTerminate>true</AllowHardTerminate>
            <StartWhenAvailable>true</StartWhenAvailable>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <Enabled>true</Enabled>
            <Hidden>false</Hidden>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>5</Priority>
          </Settings>
          <Actions Context="Users"><Exec><Command>{Esc(exe)}</Command><Arguments>notify --id {Esc(id)}</Arguments></Exec></Actions>
        </Task>
        """;
}
